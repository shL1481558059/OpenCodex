import json
from pathlib import Path
import tempfile
import unittest

from scripts.run_real_codex_e2e import (
    load_parameters,
    parse_redis_command_stats,
    postgres_bridge_hba_append_command,
)
from scripts.verify_native_codex_lifecycle import extract_yielded_cell_id, read_api_key


ROOT = Path(__file__).resolve().parents[1]
PARAMETERS = ROOT / "real-codex-e2e.parameters.json"


class RealCodexE2eParameterTests(unittest.TestCase):
    def test_local_channel_configuration_is_complete_and_direct(self):
        parameters = load_parameters(PARAMETERS)

        self.assertEqual("Command Code-goole", parameters["channel"]["name"])
        self.assertEqual("chat", parameters["channel"]["type"])
        self.assertEqual("https://api.commandcode.ai/provider", parameters["channel"]["baseurl"])
        self.assertIn("deepseek-v4.1-flash", {
            mapping["model"] for mapping in parameters["channel"]["models"]
        })
        self.assertEqual(
            {("sqlite", False), ("sqlite", True), ("postgres", False), ("postgres", True)},
            {(item["database"], item["redis"]) for item in parameters["database_matrix"]},
        )

    def test_parameter_loader_rejects_non_loopback_listener(self):
        parameters = json.loads(PARAMETERS.read_text())
        parameters["local"]["host"] = "0.0.0.0"
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "parameters.json"
            path.write_text(json.dumps(parameters))
            with self.assertRaisesRegex(RuntimeError, "loopback"):
                load_parameters(path)

    def test_parameter_loader_rejects_model_without_channel_mapping(self):
        parameters = json.loads(PARAMETERS.read_text())
        parameters["codex"]["model"] = "unmapped-model"
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "parameters.json"
            path.write_text(json.dumps(parameters))
            with self.assertRaisesRegex(RuntimeError, "not present"):
                load_parameters(path)

    def test_credential_file_reader_preserves_secret_without_environment(self):
        secret = "local-test-secret-value"
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "credential"
            path.write_text(secret)
            self.assertEqual(secret, read_api_key(path))

    def test_postgres_init_adds_a_host_rule_for_the_local_docker_bridge(self):
        command = postgres_bridge_hba_append_command("/tmp/isolated-postgres")

        self.assertIn("host all all all trust", command)
        self.assertIn("/tmp/isolated-postgres/pg_hba.conf", command)

    def test_redis_command_stats_parse_command_call_counts(self):
        stats = parse_redis_command_stats(
            "# Commandstats\r\n"
            "cmdstat_zadd:calls=3,usec=12,usec_per_call=4.00\r\n"
            "cmdstat_info:calls=1,usec=8,usec_per_call=8.00\r\n"
        )

        self.assertEqual({"zadd": 3, "info": 1}, stats)

    def test_yielded_cell_id_accepts_codex_namespaced_ids(self):
        self.assertEqual(
            "g3:1",
            extract_yielded_cell_id(
                '["Script running with cell ID g3:1\\nWall time: 0.0 seconds"]'
            ),
        )
        self.assertEqual(
            "1234",
            extract_yielded_cell_id('["Script running with cell ID 1234\\n"]'),
        )


if __name__ == "__main__":
    unittest.main()
