#!/usr/bin/env python3
"""Run real Codex against an isolated local OpenCodex stack and direct upstream."""
import argparse
from datetime import datetime, timezone
import http.cookiejar
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import secrets
import signal
import socket
import subprocess
import threading
import time
import urllib.parse
import urllib.error
import urllib.request
import uuid


ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "opencodex_proxy/src/Presentation/OpenCodex.Api/OpenCodex.Api.csproj"
DRIVER = ROOT / "scripts/verify_native_codex_lifecycle.py"
DEFAULT_PARAMETERS = ROOT / "real-codex-e2e.parameters.json"


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def run(command, *, capture=False, check=True, cwd=ROOT):
    result = subprocess.run(
        command,
        cwd=cwd,
        text=True,
        stdout=subprocess.PIPE if capture else None,
        stderr=subprocess.PIPE if capture else None,
        check=False,
    )
    if check and result.returncode:
        details = result.stderr.strip() if capture else ""
        raise RuntimeError(f"Command failed ({result.returncode}): {command[0]} {details}")
    return result


def load_parameters(path):
    parameters = json.loads(path.read_text())
    for key in ("codex", "local", "docker", "database_matrix", "model_catalog", "channel"):
        require(key in parameters, f"Missing root parameter: {key}")
    require(parameters["channel"]["name"] == "Command Code-goole", "Unexpected channel name")
    require(parameters["channel"]["type"] == "chat", "The selected channel must use Chat Completions")
    require(parameters["channel"]["apikey"], "The local channel configuration has no upstream key")
    require(parameters["codex"]["model"] in {
        item["model"] for item in parameters["channel"]["models"]
    }, "Codex model is not present in the channel mappings")
    require(parameters["local"]["host"] in ("127.0.0.1", "localhost", "::1"), "Local host must be loopback")
    require(parameters["local"]["port"] > 0, "Local API port must be configured")
    return parameters


def ensure_image(image):
    if subprocess.run(
        ["docker", "image", "inspect", image],
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
        check=False,
    ).returncode:
        print(f"Pulling local test image: {image}", flush=True)
        run(["docker", "pull", image])


def parse_redis_command_stats(info):
    stats = {}
    for line in info.splitlines():
        if not line.startswith("cmdstat_"):
            continue
        name, values = line.split(":", 1)
        calls = re.search(r"(?:^|,)calls=(\d+)(?:,|$)", values)
        if calls:
            stats[name.removeprefix("cmdstat_")] = int(calls.group(1))
    return stats


def postgres_bridge_hba_append_command(data_directory):
    return f"printf '%s\\n' 'host all all all trust' >> {data_directory}/pg_hba.conf"


class LocalServices:
    def __init__(self, parameters, run_id):
        self.parameters = parameters
        self.run_id = run_id
        self.containers = []
        self.postgres = None
        self.redis = None

    def start(self):
        matrix = self.parameters["database_matrix"]
        if any(item["database"] == "postgres" for item in matrix):
            self.postgres = self._start_postgres()
        if any(item["redis"] for item in matrix):
            self.redis = self._start_redis()

    def _start_postgres(self):
        image = self.parameters["docker"]["postgres_image"]
        ensure_image(image)
        name = f"ocxp-e2e-pg-{self.run_id}"
        self.containers.append(name)
        host_port = allocate_tcp_port("127.0.0.1")
        initialize = (
            "mkdir -p /tmp/opencodex-pgdata && "
            "chown postgres:postgres /tmp/opencodex-pgdata && "
            "gosu postgres initdb -D /tmp/opencodex-pgdata "
            "--auth-local=trust --auth-host=trust && "
            f"{postgres_bridge_hba_append_command('/tmp/opencodex-pgdata')} && "
            "exec gosu postgres postgres -D /tmp/opencodex-pgdata "
            "-c 'listen_addresses=*'"
        )
        run([
            "docker", "run", "--detach", "--name", name,
            "--publish", f"127.0.0.1:{host_port}:5432",
            "--tmpfs", f"/tmp/opencodex-pgdata:rw,size={self.parameters['docker']['postgres_tmpfs_size']}",
            "--entrypoint", "/bin/sh", image, "-c", initialize,
        ], capture=True)
        self._wait_for_postgres(name)
        return {"host": "127.0.0.1", "port": host_port, "container": name}

    def _wait_for_postgres(self, name):
        deadline = time.monotonic() + self.parameters["local"]["startup_timeout_seconds"]
        while time.monotonic() < deadline:
            result = subprocess.run(
                ["docker", "exec", name, "pg_isready", "-q", "-h", "127.0.0.1", "-U", "postgres"],
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                check=False,
            )
            if result.returncode == 0:
                return
            running = run(
                ["docker", "inspect", "--format", "{{.State.Running}}", name],
                capture=True,
            ).stdout.strip()
            if running != "true":
                logs = run(["docker", "logs", name], capture=True, check=False).stdout
                raise RuntimeError(f"Temporary PostgreSQL exited during startup: {logs[-2000:]}")
            time.sleep(0.5)
        raise RuntimeError("Temporary PostgreSQL startup deadline exceeded")

    def _start_redis(self):
        image = self.parameters["docker"]["redis_image"]
        ensure_image(image)
        name = f"ocxp-e2e-redis-{self.run_id}"
        self.containers.append(name)
        host_port = allocate_tcp_port("127.0.0.1")
        config = self.parameters["docker"]
        run([
            "docker", "run", "--detach", "--name", name,
            "--publish", f"127.0.0.1:{host_port}:6379",
            image, "redis-server", "--save", "", "--appendonly", "no",
            "--maxmemory", config["redis_max_memory"],
            "--maxmemory-policy", config["redis_maxmemory_policy"],
            "--loglevel", "warning",
        ], capture=True)
        deadline = time.monotonic() + self.parameters["local"]["startup_timeout_seconds"]
        while time.monotonic() < deadline:
            result = subprocess.run(
                ["docker", "exec", name, "redis-cli", "ping"],
                stdout=subprocess.PIPE,
                stderr=subprocess.DEVNULL,
                text=True,
                check=False,
            )
            if result.returncode == 0 and result.stdout.strip() == "PONG":
                return {"host": "127.0.0.1", "port": host_port, "container": name}
            time.sleep(0.5)
        raise RuntimeError("Temporary Redis did not become ready")

    def create_database(self, scenario):
        prefix = self.parameters["local"]["postgres_database_prefix"]
        database = f"{prefix}_{scenario}"
        require(re.fullmatch(r"[a-z][a-z0-9_]*", database) is not None, "Invalid PostgreSQL database name")
        run([
            "docker", "exec", self.postgres["container"], "psql",
            "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", "postgres",
            "-c", f'CREATE DATABASE "{database}"',
        ], capture=True)
        return database

    def redis_command_stats(self):
        result = run(
            ["docker", "exec", self.redis["container"], "redis-cli", "INFO", "commandstats"],
            capture=True,
        )
        return parse_redis_command_stats(result.stdout)

    def close(self):
        for name in reversed(self.containers):
            subprocess.run(["docker", "rm", "--force", name], stdout=subprocess.DEVNULL,
                           stderr=subprocess.DEVNULL, check=False)


class CatalogHandler(BaseHTTPRequestHandler):
    document = b""

    def do_GET(self):
        if self.path != "/model-catalog.json":
            self.send_error(404)
            return
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(self.document)))
        self.end_headers()
        self.wfile.write(self.document)

    def log_message(self, *_):
        return


def start_catalog_mock(parameters):
    model = parameters["codex"]["model"]
    catalog = parameters["model_catalog"]
    document = {
        "type": "model_catalog",
        "version": 1,
        "exported_at": datetime.now(timezone.utc).isoformat(),
        "providers": [{
            "code": catalog["provider_code"],
            "name": catalog["provider_name"],
            "enabled": True,
            "sort_order": 1,
        }],
        "models": [{
            "provider_code": catalog["provider_code"],
            "model_key": model,
            "display_name": model,
            "description": "Local real-Codex integration test model",
            "match_type": "exact",
            "match_pattern": model,
            "enabled": True,
            "capabilities": catalog["capabilities"],
        }],
    }
    CatalogHandler.document = json.dumps(document).encode()
    server = ThreadingHTTPServer((parameters["local"]["host"], 0), CatalogHandler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    return server, thread


class LocalApi:
    def __init__(self, base_url):
        self.base_url = base_url
        self.cookies = http.cookiejar.CookieJar()
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.cookies))

    def request(self, path, payload=None, *, form=False):
        body = None
        headers = {}
        if payload is not None:
            if form:
                body = urllib.parse.urlencode(payload).encode()
                headers["Content-Type"] = "application/x-www-form-urlencoded"
            else:
                body = json.dumps(payload).encode()
                headers["Content-Type"] = "application/json"
        request = urllib.request.Request(self.base_url + path, data=body, headers=headers)
        try:
            with self.opener.open(request, timeout=30) as response:
                data = response.read()
                return response.status, json.loads(data) if data else {}
        except urllib.error.HTTPError as error:
            raise RuntimeError(f"Local setup request failed: {path} returned HTTP {error.code}") from None


class RssSampler:
    def __init__(self, process, interval_ms):
        self.process = process
        self.interval = interval_ms / 1000
        self.samples = []
        self.stopped = threading.Event()
        self.thread = threading.Thread(target=self._sample, daemon=True)

    def start(self):
        self.thread.start()

    def _sample(self):
        while not self.stopped.is_set():
            result = subprocess.run(
                ["ps", "-o", "rss=", "-p", str(self.process.pid)],
                stdout=subprocess.PIPE,
                stderr=subprocess.DEVNULL,
                text=True,
                check=False,
            )
            value = result.stdout.strip()
            if result.returncode == 0 and value:
                self.samples.append(int(value) * 1024)
            self.stopped.wait(self.interval)

    def close(self):
        self.stopped.set()
        self.thread.join()
        return {
            "sample_count": len(self.samples),
            "start_rss_bytes": self.samples[0] if self.samples else None,
            "peak_rss_bytes": max(self.samples) if self.samples else None,
            "end_rss_bytes": self.samples[-1] if self.samples else None,
        }


def wait_for_api(process, base_url, timeout):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise RuntimeError(f"Local API exited during startup with code {process.returncode}")
        try:
            with urllib.request.urlopen(base_url + "/health", timeout=2) as response:
                if response.status == 200:
                    return
        except (urllib.error.URLError, TimeoutError):
            pass
        time.sleep(0.25)
    raise RuntimeError("Local API startup deadline exceeded")


def configure_local_instance(parameters, api_root, run_directory):
    api = LocalApi(api_root)
    setup_password = secrets.token_urlsafe(32)
    status, _ = api.request("/setup", {
        "username": parameters["local"]["admin_username"],
        "password": setup_password,
        "system_settings": {"access_mode": "localhost", "port": parameters["local"]["port"]},
    })
    require(status == 201, "Local application setup did not create the test administrator")

    channel = parameters["channel"]
    channel_request = {
        "owner_username": parameters["local"]["admin_username"],
        "name": channel["name"],
        "group_name": channel["group_name"],
        "type": channel["type"],
        "baseurl": channel["baseurl"],
        "apikey": channel["apikey"],
        "auth_mode": channel["auth_mode"],
        "headers": channel["headers"],
        "timeout_seconds": channel["timeout_seconds"],
        "circuit_break_duration_seconds": channel["circuit_break_duration_seconds"],
        "retry_count": channel["retry_count"],
        "priority": channel["priority"],
        "capacity": channel["capacity"],
        "compat": channel["compat"],
        "models": channel["models"],
        "enabled": channel["enabled"],
    }
    status, _ = api.request("/channels", channel_request)
    require(status in (200, 201), "Local application rejected the copied channel configuration")

    status, result = api.request("/api-keys", {
        "owner_username": parameters["local"]["admin_username"],
        "name": parameters["local"]["api_key_name"],
    })
    require(status == 201, "Local application did not create the Codex test key")
    token = result["Data"]["key"]["key"]
    token_path = run_directory / "codex-api-key"
    token_path.write_text(token)
    token_path.chmod(0o600)
    return token_path


def free_tcp_port(host, port):
    with socket.socket() as listener:
        listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        listener.bind((host, port))


def allocate_tcp_port(host):
    with socket.socket() as listener:
        listener.bind((host, 0))
        return listener.getsockname()[1]


def runtime_environment():
    environment = {"PATH": os.environ["PATH"], "HOME": os.environ["HOME"]}
    for key in ("DOTNET_ROOT", "TMPDIR"):
        if key in os.environ:
            environment[key] = os.environ[key]
    return environment


def run_scenario(parameters, services, catalog_url, matrix_entry, output_root, run_id):
    local = parameters["local"]
    name = matrix_entry["name"]
    run_directory = output_root / name
    run_directory.mkdir(mode=0o700, parents=True, exist_ok=False)
    api_port = local["port"]
    free_tcp_port(local["host"], api_port)
    api_base = f"http://{local['host']}:{api_port}/v1"
    api_root = f"http://{local['host']}:{api_port}"

    if matrix_entry["database"] == "sqlite":
        database_path = (run_directory / "opencodex.db").resolve()
        connection_string = f"Data Source={database_path}"
    else:
        database_name = services.create_database(f"{run_id}_{name.replace('-', '_')}")
        connection_string = (
            f"Host={services.postgres['host']};Port={services.postgres['port']};"
            f"Database={database_name};Username=postgres;Password="
        )

    redis_connection = ""
    if matrix_entry["redis"]:
        redis_connection = (
            f"{services.redis['host']}:{services.redis['port']},"
            f"{parameters['local']['redis_connection_options']}"
        )

    for path in ("data-protection", "multi-agent", "ocr-cache"):
        (run_directory / path).mkdir()
    settings_path = run_directory / "desktop-settings.json"
    state_path = run_directory / "multi-agent"
    config_arguments = [
        f"--urls=http://{local['host']}:{api_port}",
        "--OPENCODEX_DISABLE_DOTENV=true",
        f"--OpenCodex:DbProvider={matrix_entry['database']}",
        f"--OpenCodex:DbConnectionString={connection_string}",
        f"--OpenCodex:RedisConnection={redis_connection}",
        f"--OpenCodex:RedisPrefix={local['redis_prefix']}-{run_id}-{name}",
        f"--OpenCodex:CacheDefaultTtlSeconds={local['cache_default_ttl_seconds']}",
        f"--OpenCodex:DataProtectionKeysPath={run_directory / 'data-protection'}",
        f"--OpenCodex:OcrCacheDir={run_directory / 'ocr-cache'}",
        f"--OpenCodex:ModelCatalogSyncUrl={catalog_url}",
        f"--OPENCODEX_DESKTOP_SETTINGS_PATH={settings_path}",
        f"--MultiAgent:StateDirectory={state_path}",
        "--Logging:LogLevel:Default=Warning",
        "--Logging:LogLevel:OpenCodex.Api.Services.MultiAgentResponseService=Debug",
    ]
    log_path = run_directory / "api.log"
    with log_path.open("w") as api_log:
        process = subprocess.Popen(
            ["dotnet", "run", "--no-launch-profile", "--no-build", "--configuration", "Release",
             "--project", str(PROJECT), "--", *config_arguments],
            cwd=PROJECT.parent,
            env=runtime_environment(),
            stdout=api_log,
            stderr=subprocess.STDOUT,
            start_new_session=True,
        )
        try:
            wait_for_api(process, api_root, local["startup_timeout_seconds"])
            token_path = configure_local_instance(parameters, api_root, run_directory)
            redis_stats_before = services.redis_command_stats() if matrix_entry["redis"] else {}
            driver_output = run_directory / "codex-driver"
            driver_command = [
                "python3", str(DRIVER),
                "--codex-bin", parameters["codex"]["binary"],
                "--expected-version", parameters["codex"]["version"],
                "--model", parameters["codex"]["model"],
                "--base-url", api_base,
                "--api-key-file", str(token_path),
                "--timeout", str(parameters["codex"]["timeout_seconds"]),
                "--native-trace-log", str(log_path),
            ]
            actions = []
            if matrix_entry["smoke"]:
                actions.append(("smoke", ["--scenario", "smoke"]))
            if matrix_entry["full_native_lifecycle"]:
                actions.append(("native-lifecycle", ["--scenario", "native-lifecycle"]))

            results = []
            metrics = []
            for action_name, action_args in actions:
                action_output = driver_output / action_name
                sampler = RssSampler(process, local["memory_sample_interval_ms"])
                sampler.start()
                started = time.monotonic()
                action_log = run_directory / f"{action_name}.log"
                with action_log.open("w") as output:
                    result = subprocess.run(
                        [*driver_command, "--output-dir", str(action_output), *action_args],
                        cwd=ROOT,
                        env=runtime_environment(),
                        stdout=output,
                        stderr=subprocess.STDOUT,
                        check=False,
                    )
                duration = time.monotonic() - started
                metrics.append({"action": action_name, "duration_seconds": round(duration, 3),
                                "api_process_rss": sampler.close()})
                require(result.returncode == 0, f"Real Codex {action_name} failed; see {action_log}")
                results.append({"action": action_name, "passed": True})

            redis_commands = {}
            if matrix_entry["redis"]:
                redis_stats_after = services.redis_command_stats()
                redis_commands = {
                    command: calls - redis_stats_before.get(command, 0)
                    for command, calls in redis_stats_after.items()
                    if calls > redis_stats_before.get(command, 0)
                }
                require(
                    redis_commands.get("zadd", 0) > 0,
                    "Real Codex request did not exercise Redis channel-capacity writes",
                )

            log_text = log_path.read_text(errors="replace")
            require("Native client response: thread=" in log_text, "No native Codex route was observed")
            summary = {
                "scenario": name,
                "database": matrix_entry["database"],
                "redis_enabled": matrix_entry["redis"],
                "model": parameters["codex"]["model"],
                "channel_name": parameters["channel"]["name"],
                "actions": results,
                "metrics": metrics,
                "redis_command_delta": redis_commands,
                "passed": True,
            }
            (run_directory / "summary.json").write_text(json.dumps(summary, indent=2))
            print(json.dumps(summary, ensure_ascii=False), flush=True)
            return summary
        finally:
            if process.poll() is None:
                os.killpg(process.pid, signal.SIGTERM)
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    os.killpg(process.pid, signal.SIGKILL)
                    process.wait(timeout=10)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--parameters", type=Path, default=DEFAULT_PARAMETERS)
    args = parser.parse_args()
    parameters = load_parameters(args.parameters.resolve())
    run_root = (ROOT / parameters["local"]["directory"]).resolve()
    run_root.mkdir(mode=0o700, parents=True, exist_ok=True)
    run_id = uuid.uuid4().hex[:12]
    output_root = run_root / "runs" / run_id
    output_root.mkdir(mode=0o700, parents=True, exist_ok=False)

    ensure_image(parameters["docker"]["postgres_image"])
    ensure_image(parameters["docker"]["redis_image"])
    build = run([
        "dotnet", "build", "--no-restore", "--configuration", "Release", str(PROJECT),
    ], cwd=PROJECT.parent)
    require(build.returncode == 0, "OpenCodex API build failed")

    catalog_server, catalog_thread = start_catalog_mock(parameters)
    catalog_url = f"http://{parameters['local']['host']}:{catalog_server.server_port}/model-catalog.json"
    services = LocalServices(parameters, run_id)
    summaries = []
    try:
        services.start()
        for entry in parameters["database_matrix"]:
            print(f"Starting local scenario: {entry['name']}", flush=True)
            summaries.append(run_scenario(
                parameters, services, catalog_url, entry, output_root, run_id,
            ))
    finally:
        services.close()
        catalog_server.shutdown()
        catalog_server.server_close()
        catalog_thread.join()

    passed = all(item["passed"] for item in summaries)
    result = {
        "codex_version": parameters["codex"]["version"],
        "model": parameters["codex"]["model"],
        "channel_name": parameters["channel"]["name"],
        "scenarios": summaries,
        "passed": passed,
    }
    (output_root / "summary.json").write_text(json.dumps(result, indent=2, ensure_ascii=False))
    print(json.dumps({"passed": passed, "output_directory": str(output_root)}, ensure_ascii=False))
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
