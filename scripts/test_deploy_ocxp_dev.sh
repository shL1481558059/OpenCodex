#!/usr/bin/env bash
set -Eeuo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DEPLOY_SCRIPT="$REPO_ROOT/scripts/deploy-ocxp-dev.sh"
TEST_ROOT="$(mktemp -d)"
trap 'find "$TEST_ROOT" -depth -delete' EXIT

fail() {
  echo "FAIL: $*" >&2
  exit 1
}

assert_contains() {
  local file="$1"
  local expected="$2"
  grep -Fq -- "$expected" "$file" || fail "Expected '$expected' in $file"
}

assert_not_contains() {
  local file="$1"
  local unexpected="$2"
  if grep -Fq -- "$unexpected" "$file"; then fail "Did not expect '$unexpected' in $file"; fi
}

make_mocks() {
  local root="$1"
  mkdir -p "$root/bin"

  cat > "$root/bin/docker" <<'EOF'
#!/usr/bin/env bash
set -eu
printf 'docker %s\n' "$*" >> "$MOCK_LOG"
command_name="$1"
shift

case "$command_name" in
  compose)
    if [ "${1:-}" = version ]; then exit 0; fi
    case " $* " in
      *" up "*)
        printf 'running\n' > "$MOCK_STATE_DIR/status.$MOCK_TARGET_NAME"
        printf 'healthy\n' > "$MOCK_STATE_DIR/health.$MOCK_TARGET_NAME"
        ;;
    esac
    ;;
  inspect)
    [ "$1" = --format ] && shift
    format="$1"
    container="$2"
    if [[ "$format" == *'.Config.Image'* ]]; then
      printf 'ghcr.io/test/old-image\n'
      exit 0
    fi
    status_file="$MOCK_STATE_DIR/status.$container"
    if [ ! -f "$status_file" ]; then exit 1; fi
    status="$(<"$status_file")"
    if [[ "$format" == *'.State.Health.Status'* ]]; then
      health_file="$MOCK_STATE_DIR/health.$container"
      [ -f "$health_file" ] || exit 1
      health="$(<"$health_file")"
      if [ "$container" = "$MOCK_TARGET_NAME" ]; then
        checks_file="$MOCK_STATE_DIR/health-checks.$container"
        checks="$(cat "$checks_file" 2>/dev/null || printf 0)"
        checks=$((checks + 1))
        printf '%s\n' "$checks" > "$checks_file"
        if [ "${MOCK_TARGET_UNHEALTHY_AFTER_SWITCH:-0}" = 1 ] && [ "$checks" -ge 2 ]; then health=unhealthy; fi
      fi
      printf '%s\n' "$health"
    elif [[ "$format" == *'.State.Status'* ]]; then
      printf '%s\n' "$status"
    elif [[ "$format" == *'.State.Health'* ]]; then
      health_file="$MOCK_STATE_DIR/health.$container"
      if [ -f "$health_file" ]; then printf '%s\n' "$(<"$health_file")"; else printf '%s\n' "$status"; fi
    else
      echo "Unexpected docker inspect format: $format" >&2
      exit 1
    fi
    ;;
  exec)
    container="$1"
    if [ "$container" = "$MOCK_LEGACY_NAME" ]; then
      printf 'sl local_address rem_address st\n'
      if [ "$MOCK_LEGACY_CONNECTIONS" -gt 0 ]; then
        printf '0: 0100007F:1F90 0100007F:0001 01 00000000:00000000 00:00000000 00000000 0 0 0 1\n'
      fi
    fi
    ;;
  network)
    case "${1:-}" in inspect) exit 0 ;; create) exit 0 ;; esac
    ;;
  pull|login|logs)
    ;;
  stop)
    container=""
    for argument in "$@"; do container="$argument"; done
    if [ "${MOCK_FAIL_STOP_FOR:-}" = "$container" ]; then exit 1; fi
    printf 'stopped\n' > "$MOCK_STATE_DIR/status.$container"
    ;;
  rm)
    container=""
    for argument in "$@"; do container="$argument"; done
    printf 'removed\n' >> "$MOCK_LOG"
    rm -f "$MOCK_STATE_DIR/status.$container" "$MOCK_STATE_DIR/health.$container"
    ;;
  *)
    echo "Unexpected docker command: $command_name $*" >&2
    exit 1
    ;;
esac
EOF

  cat > "$root/bin/curl" <<'EOF'
#!/usr/bin/env bash
set -eu
url=""
for argument in "$@"; do url="$argument"; done
case "$url" in
  */ops/connection-metrics)
    case "$url" in
      *:8003/*) websocket="$MOCK_BLUE_WEBSOCKETS" ;;
      *:8004/*) websocket="$MOCK_GREEN_WEBSOCKETS" ;;
      *) websocket=0 ;;
    esac
    printf '{"activeSseConnections":0,"activeWebSocketConnections":%s}' "$websocket"
    ;;
  *)
    ;;
esac
EOF

  cat > "$root/bin/sudo" <<'EOF'
#!/usr/bin/env bash
set -eu
[ "${1:-}" = -n ] && shift
command_name="$1"
shift
case "$command_name" in
  install) exec /usr/bin/install "$@" ;;
  mv) exec /bin/mv "$@" ;;
  nginx) exit 0 ;;
  *) echo "Unexpected sudo command: $command_name $*" >&2; exit 1 ;;
esac
EOF

  chmod +x "$root/bin/docker" "$root/bin/curl" "$root/bin/sudo"
}

make_deploy_root() {
  local name="$1"
  local active_slot="$2"
  local include_legacy="$3"
  local root="$TEST_ROOT/$name"
  local container

  mkdir -p "$root/deploy" "$root/state"
  cp "$DEPLOY_SCRIPT" "$root/deploy/deploy-ocxp-dev.sh"
  touch "$root/deploy/docker-compose.yml"
  cat > "$root/deploy/.env" <<'EOF'
ProtocolConversion__MaxRequestBodyBytes=1
ProtocolConversion__StringSegmentCharacters=1
ProtocolConversion__FlushBytes=1
ProtocolConversion__GeneratedFrameCacheBytes=1
ProtocolConversion__CaptureCopyCharacters=1
ProtocolConversion__SseReadBufferCharacters=1
ProtocolConversion__SseRetainedBufferCharacters=1
ProtocolConversion__SseMaxEventBytes=1
ProtocolConversion__SseMaxCaptureBytes=1
ProtocolConversion__SseMaxCaptureItems=1
ProtocolConversion__SseMaxCaptureFields=1
ProtocolConversion__SseMaxBufferedRoundBytes=1
ProtocolConversion__SseMaxBufferedRoundFrames=1
ProtocolConversion__SseMaxProbeBytes=1
ProtocolConversion__SseMaxProbeFrames=1
ProtocolConversion__SseMaxWebSocketMessageBytes=1
ProtocolConversion__SseMaxBatchBytes=1
ProtocolConversion__SseMaxFlushDelayMilliseconds=1
ProtocolConversion__SseMaxQueuedEvents=1
ProtocolConversion__SseMaxQueuedBytes=1
EOF
  cp "$root/deploy/.env" "$root/deploy/.env.example"
  if [ "$active_slot" = blue ]; then
    active_port=8003
  else
    active_port=8004
  fi
  printf 'upstream ocxp_backend {\n    server 127.0.0.1:%s;\n}\n' "$active_port" > "$root/nginx.conf"
  printf '%s\n' "$active_slot" > "$root/deploy/.active-slot"
  : > "$root/docker.log"

  for container in test-postgres test-redis; do
    printf 'running\n' > "$root/state/status.$container"
  done
  if [ "$active_slot" = blue ]; then
    printf 'running\n' > "$root/state/status.ocxp-test-blue"
    printf 'healthy\n' > "$root/state/health.ocxp-test-blue"
  else
    printf 'running\n' > "$root/state/status.ocxp-test-green"
    printf 'healthy\n' > "$root/state/health.ocxp-test-green"
  fi
  if [ "$include_legacy" = 1 ]; then
    printf 'running\n' > "$root/state/status.ocxp-test"
    printf 'healthy\n' > "$root/state/health.ocxp-test"
  fi

  printf '%s\n' "$root"
}

make_mocks "$TEST_ROOT"

run_deploy() {
  local root="$1"
  local target_slot
  if [ "$(<"$root/deploy/.active-slot")" = blue ]; then target_slot=green; else target_slot=blue; fi

  env \
    PATH="$TEST_ROOT/bin:$PATH" \
    MOCK_LOG="$root/docker.log" \
    MOCK_STATE_DIR="$root/state" \
    MOCK_TARGET_NAME="ocxp-test-$target_slot" \
    MOCK_LEGACY_NAME="ocxp-test" \
    MOCK_LEGACY_CONNECTIONS="${MOCK_LEGACY_CONNECTIONS:-0}" \
    MOCK_BLUE_WEBSOCKETS="${MOCK_BLUE_WEBSOCKETS:-0}" \
    MOCK_GREEN_WEBSOCKETS="${MOCK_GREEN_WEBSOCKETS:-0}" \
    MOCK_FAIL_STOP_FOR="${MOCK_FAIL_STOP_FOR:-}" \
    MOCK_TARGET_UNHEALTHY_AFTER_SWITCH="${MOCK_TARGET_UNHEALTHY_AFTER_SWITCH:-0}" \
    SERVICE_NAME=ocxp-test \
    IMAGE_NAME=ghcr.io/test/opencodex \
    IMAGE_TAG=regression \
    IMAGE_REF=ghcr.io/test/opencodex:regression \
    POSTGRES_CONTAINER_NAME=test-postgres \
    REDIS_CONTAINER_NAME=test-redis \
    APP_PORT_MAPPING=127.0.0.1:8003:8080 \
    SLOT_BLUE_NAME=ocxp-test-blue \
    SLOT_GREEN_NAME=ocxp-test-green \
    SLOT_BLUE_PORT_MAPPING=127.0.0.1:8003:8080 \
    SLOT_GREEN_PORT_MAPPING=127.0.0.1:8004:8080 \
    NETWORK_NAME=test-network \
    NGINX_SITE_CONFIG="$root/nginx.conf" \
    NGINX_UPSTREAM_FILE="$root/nginx.conf" \
    DRAIN_TIMEOUT_SECONDS=4 \
    MIN_DRAIN_SECONDS=1 \
    HEALTH_TIMEOUT_SECONDS=3 \
    HEALTH_POLL_INTERVAL_SECONDS=1 \
    OBSERVE_TIMEOUT_SECONDS=1 \
    STOP_GRACE_SECONDS=2 \
    bash "$root/deploy/deploy-ocxp-dev.sh"
}

echo "Test: stale legacy and active WebSocket slots are forcibly retired"
legacy_root="$(make_deploy_root legacy green 1)"
export MOCK_LEGACY_CONNECTIONS=1 MOCK_BLUE_WEBSOCKETS=0 MOCK_GREEN_WEBSOCKETS=1
run_deploy "$legacy_root" > "$legacy_root/output.log" 2>&1 \
  || { sed -n '1,220p' "$legacy_root/output.log" >&2; cat "$legacy_root/docker.log" >&2; fail "forced deployment should succeed"; }
assert_contains "$legacy_root/docker.log" 'docker stop --time 5 ocxp-test'
assert_contains "$legacy_root/docker.log" 'docker stop --time 5 ocxp-test-green'
assert_contains "$legacy_root/output.log" 'forcing retirement of legacy container ocxp-test'
assert_contains "$legacy_root/output.log" 'forcing retirement of old backend container ocxp-test-green'
assert_contains "$legacy_root/output.log" 'Deployment complete: ghcr.io/test/opencodex:regression'
assert_contains "$legacy_root/deploy/.active-slot" 'blue'
assert_contains "$legacy_root/deploy/.active-image" 'ghcr.io/test/opencodex:regression'
assert_contains "$legacy_root/nginx.conf" '127.0.0.1:8003'
assert_not_contains "$legacy_root/docker.log" 'docker stop --time 2 ocxp-test-green'

echo "Test: confirmed zero connections use the graceful stop path"
drained_root="$(make_deploy_root drained blue 0)"
export MOCK_LEGACY_CONNECTIONS=0 MOCK_BLUE_WEBSOCKETS=0 MOCK_GREEN_WEBSOCKETS=0
run_deploy "$drained_root" > "$drained_root/output.log" 2>&1 \
  || { sed -n '1,220p' "$drained_root/output.log" >&2; fail "drained deployment should succeed"; }
assert_contains "$drained_root/docker.log" 'docker stop --time 2 ocxp-test-blue'
assert_not_contains "$drained_root/docker.log" 'docker stop --time 5 ocxp-test-blue'
assert_contains "$drained_root/output.log" 'Deployment complete: ghcr.io/test/opencodex:regression'

echo "Test: failed forced stop leaves the new upstream active"
failed_stop_root="$(make_deploy_root failed-stop blue 0)"
export MOCK_LEGACY_CONNECTIONS=0 MOCK_BLUE_WEBSOCKETS=1 MOCK_GREEN_WEBSOCKETS=0 MOCK_FAIL_STOP_FOR=ocxp-test-blue
if run_deploy "$failed_stop_root" > "$failed_stop_root/output.log" 2>&1; then
  fail "deployment should fail when the old backend cannot be stopped"
fi
assert_contains "$failed_stop_root/output.log" 'Failed to stop old backend container ocxp-test-blue'
assert_contains "$failed_stop_root/output.log" 'keeping the active backend selected for recovery'
assert_contains "$failed_stop_root/deploy/.active-slot" 'green'
assert_contains "$failed_stop_root/deploy/.active-image" 'ghcr.io/test/opencodex:regression'
assert_contains "$failed_stop_root/nginx.conf" '127.0.0.1:8004'
assert_contains "$failed_stop_root/state/status.ocxp-test-blue" 'running'
assert_contains "$failed_stop_root/state/status.ocxp-test-green" 'running'

echo "Test: post-switch candidate failure restores slot and image state"
rollback_root="$(make_deploy_root rollback blue 0)"
export MOCK_LEGACY_CONNECTIONS=0 MOCK_BLUE_WEBSOCKETS=0 MOCK_GREEN_WEBSOCKETS=0 MOCK_FAIL_STOP_FOR= MOCK_TARGET_UNHEALTHY_AFTER_SWITCH=1
if run_deploy "$rollback_root" > "$rollback_root/output.log" 2>&1; then
  fail "deployment should fail after a candidate turns unhealthy"
fi
assert_contains "$rollback_root/output.log" 'Candidate failed after traffic switch; previous backend restored'
assert_contains "$rollback_root/deploy/.active-slot" 'blue'
assert_contains "$rollback_root/deploy/.active-image" 'ghcr.io/test/old-image'
assert_contains "$rollback_root/nginx.conf" '127.0.0.1:8003'
if [ -f "$rollback_root/state/status.ocxp-test-green" ]; then fail "rolled-back candidate container should be removed"; fi

if ! grep -Fq 'DRAIN_TIMEOUT_SECONDS: "30"' "$REPO_ROOT/.github/workflows/deploy-dev.yml"; then
  fail "GitHub Actions must use a fixed 30-second drain timeout"
fi
assert_contains "$DEPLOY_SCRIPT" 'DRAIN_TIMEOUT_SECONDS="${DRAIN_TIMEOUT_SECONDS:-30}"'

echo "Deployment lifecycle regression tests passed."
