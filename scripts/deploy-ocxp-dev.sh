#!/usr/bin/env bash
set -Eeuo pipefail

fail() {
  echo "Error: $*" >&2
  exit 1
}

require_value() {
  local name="$1"
  [ -n "${!name:-}" ] || fail "$name is required"
}

cleanup() {
  local exit_status=$?
  if [ "$exit_status" -ne 0 ] && [ "${NGINX_SWITCH_STAGE:-0}" -ge 1 ] && [ "${PRESERVE_SWITCH_ON_FAILURE:-0}" -ne 1 ]; then
    if [ "$NGINX_SWITCH_STAGE" -eq 1 ]; then
      if restore_nginx_backup; then
        cleanup_candidate || true
      else
        KEEP_NGINX_BACKUP=1
        echo "Interrupted before Nginx reload; restore failed, backup kept at $NGINX_BACKUP_FILE" >&2
      fi
    elif [ "$NGINX_SWITCH_STAGE" -ge 2 ] && rollback_backend; then
      restore_previous_slot_state
      echo "Interrupted after traffic switch; previous backend restored, candidate retained for connection drain" >&2
    else
      KEEP_NGINX_BACKUP=1
      echo "Interrupted after traffic switch and rollback failed; both containers retained for recovery" >&2
    fi
  fi
  if [ "$exit_status" -ne 0 ] && [ "${PRESERVE_SWITCH_ON_FAILURE:-0}" -eq 1 ]; then
    echo "Deployment failed while retiring an old backend; keeping the active backend selected for recovery" >&2
  fi
  if [ -n "${DOCKER_CONFIG_DIR:-}" ]; then
    rm -rf "$DOCKER_CONFIG_DIR"
  fi
  if [ -n "${NGINX_STAGED_FILE:-}" ] && [ -e "$NGINX_STAGED_FILE" ]; then
    sudo -n rm -f "$NGINX_STAGED_FILE" >/dev/null 2>&1 || true
  fi
  if [ -n "${NGINX_CONFIG_TEMP:-}" ] && [ -f "$NGINX_CONFIG_TEMP" ]; then
    rm -f "$NGINX_CONFIG_TEMP"
  fi
  if [ "$exit_status" -eq 0 ]; then
    NGINX_SWITCH_STAGE=0
  fi
  if [ "${KEEP_NGINX_BACKUP:-0}" != 1 ] && [ -n "${NGINX_BACKUP_FILE:-}" ] && [ -f "$NGINX_BACKUP_FILE" ]; then
    rm -f "$NGINX_BACKUP_FILE"
  fi
}

for name in IMAGE_NAME IMAGE_TAG SERVICE_NAME POSTGRES_CONTAINER_NAME REDIS_CONTAINER_NAME APP_PORT_MAPPING NETWORK_NAME; do
  require_value "$name"
done

DEPLOY_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
COMPOSE_FILE="$DEPLOY_DIR/docker-compose.yml"
COMPOSE_SERVICE="${COMPOSE_SERVICE:-ocxp}"
REGISTRY_HOST="${REGISTRY_HOST:-ghcr.io}"
REGISTRY_AUTH_ENABLED="${REGISTRY_AUTH_ENABLED:-0}"
REGISTRY_USERNAME="${REGISTRY_USERNAME:-}"
HEALTH_TIMEOUT_SECONDS="${HEALTH_TIMEOUT_SECONDS:-180}"
HEALTH_POLL_INTERVAL_SECONDS="${HEALTH_POLL_INTERVAL_SECONDS:-5}"
OBSERVE_TIMEOUT_SECONDS="${OBSERVE_TIMEOUT_SECONDS:-30}"
DRAIN_TIMEOUT_SECONDS="${DRAIN_TIMEOUT_SECONDS:-30}"
MIN_DRAIN_SECONDS="${MIN_DRAIN_SECONDS:-10}"
CONNECTION_METRICS_PATH="${CONNECTION_METRICS_PATH:-/ops/connection-metrics}"
CONNECTION_METRICS_TIMEOUT_SECONDS="${CONNECTION_METRICS_TIMEOUT_SECONDS:-5}"
PUBLIC_HEALTH_TIMEOUT_SECONDS="${PUBLIC_HEALTH_TIMEOUT_SECONDS:-30}"
STOP_GRACE_SECONDS="${STOP_GRACE_SECONDS:-60}"
DOCKER_LOG_MAX_SIZE="${DOCKER_LOG_MAX_SIZE:-50m}"
DOCKER_LOG_MAX_FILE="${DOCKER_LOG_MAX_FILE:-5}"
SLOT_BLUE_NAME="${SLOT_BLUE_NAME:-${SERVICE_NAME}-blue}"
SLOT_GREEN_NAME="${SLOT_GREEN_NAME:-${SERVICE_NAME}-green}"
SLOT_BLUE_PORT_MAPPING="${SLOT_BLUE_PORT_MAPPING:-$APP_PORT_MAPPING}"
STATE_FILE="${STATE_FILE:-$DEPLOY_DIR/.active-slot}"
NGINX_SITE_CONFIG="${NGINX_SITE_CONFIG:-/etc/nginx/conf.d/ocxp.shldev.me.conf}"
NGINX_UPSTREAM_FILE="${NGINX_UPSTREAM_FILE:-$NGINX_SITE_CONFIG}"
SMOKE_TEST_PATH="${SMOKE_TEST_PATH:-/health}"
PUBLIC_HEALTH_URL="${PUBLIC_HEALTH_URL:-}"
IMAGE_REF="${IMAGE_REF:-${IMAGE_NAME}:${IMAGE_TAG}}"
KEEP_NGINX_BACKUP=0
PRESERVE_SWITCH_ON_FAILURE=0

case "$REGISTRY_AUTH_ENABLED" in
  0|1) ;;
  *) fail "REGISTRY_AUTH_ENABLED must be 0 or 1" ;;
esac

for name in HEALTH_TIMEOUT_SECONDS HEALTH_POLL_INTERVAL_SECONDS OBSERVE_TIMEOUT_SECONDS DRAIN_TIMEOUT_SECONDS STOP_GRACE_SECONDS; do
  value="${!name}"
  case "$value" in
    ''|*[!0-9]*) fail "$name must be numeric" ;;
  esac
  [ "$value" -gt 0 ] || fail "$name must be greater than zero"
done

for name in MIN_DRAIN_SECONDS CONNECTION_METRICS_TIMEOUT_SECONDS PUBLIC_HEALTH_TIMEOUT_SECONDS; do
  value="${!name}"
  case "$value" in
    ''|*[!0-9]*) fail "$name must be numeric" ;;
  esac
  if [ "$name" != MIN_DRAIN_SECONDS ] && [ "$value" -eq 0 ]; then fail "$name must be greater than zero"; fi
done

case "$IMAGE_REF" in
  *[!A-Za-z0-9_./:@-]*) fail "IMAGE_REF contains invalid characters" ;;
esac
case "$SMOKE_TEST_PATH" in
  /*) ;;
  *) fail "SMOKE_TEST_PATH must start with /" ;;
esac
case "$SMOKE_TEST_PATH" in
  *[!A-Za-z0-9_./?=%:@+-]*) fail "SMOKE_TEST_PATH contains invalid characters" ;;
esac
case "$CONNECTION_METRICS_PATH" in
  /*) ;;
  *) fail "CONNECTION_METRICS_PATH must start with /" ;;
esac
case "$CONNECTION_METRICS_PATH" in
  *[!A-Za-z0-9_./?=%:@+-]*) fail "CONNECTION_METRICS_PATH contains invalid characters" ;;
esac
if [ -n "$PUBLIC_HEALTH_URL" ]; then
  case "$PUBLIC_HEALTH_URL" in http://*|https://*) ;; *) fail "PUBLIC_HEALTH_URL must use http:// or https://" ;; esac
  case "$PUBLIC_HEALTH_URL" in *' '*|*$'\t'*|*$'\n'*|*$'\r'*) fail "PUBLIC_HEALTH_URL must not contain whitespace" ;; esac
fi

[ -f "$COMPOSE_FILE" ] || fail "Compose file not found: $COMPOSE_FILE"
[ -f "$DEPLOY_DIR/.env" ] || fail "Remote .env not found: $DEPLOY_DIR/.env"
[ -f "$DEPLOY_DIR/.env.example" ] || fail "Remote .env.example not found: $DEPLOY_DIR/.env.example"

# Protocol-conversion budgets are mandatory and have no code default. Append only missing keys.
missing_keys=()
while IFS= read -r line; do
  key="${line%%=*}"
  value="${line#*=}"
  case "$key" in ProtocolConversion__*) ;; *) continue ;; esac
  if ! grep -qE "^[[:space:]]*(export[[:space:]]+)?${key}=" "$DEPLOY_DIR/.env"; then
    printf '%s=%s\n' "$key" "$value" >> "$DEPLOY_DIR/.env"
  fi
done < "$DEPLOY_DIR/.env.example"

while IFS= read -r key; do
  [ -n "$key" ] || continue
  grep -qE "^[[:space:]]*(export[[:space:]]+)?${key}=" "$DEPLOY_DIR/.env" || { missing_keys+=("$key"); continue; }
  value="$(sed -nE "s/^[[:space:]]*(export[[:space:]]+)?${key}=//p" "$DEPLOY_DIR/.env" | tail -n 1 | tr -d '\r' | sed -E 's/^[[:space:]]+//; s/[[:space:]]+$//')"
  case "$value" in
    '') missing_keys+=("$key") ;;
    *[!0-9]*) fail "Remote .env key $key must be a whole number" ;;
  esac
done <<'REQUIRED_KEYS'
ProtocolConversion__MaxRequestBodyBytes
ProtocolConversion__StringSegmentCharacters
ProtocolConversion__FlushBytes
ProtocolConversion__GeneratedFrameCacheBytes
ProtocolConversion__CaptureCopyCharacters
ProtocolConversion__SseReadBufferCharacters
ProtocolConversion__SseRetainedBufferCharacters
ProtocolConversion__SseMaxEventBytes
ProtocolConversion__SseMaxCaptureBytes
ProtocolConversion__SseMaxCaptureItems
ProtocolConversion__SseMaxCaptureFields
ProtocolConversion__SseMaxBufferedRoundBytes
ProtocolConversion__SseMaxBufferedRoundFrames
ProtocolConversion__SseMaxProbeBytes
ProtocolConversion__SseMaxProbeFrames
ProtocolConversion__SseMaxWebSocketMessageBytes
ProtocolConversion__SseMaxBatchBytes
ProtocolConversion__SseMaxFlushDelayMilliseconds
ProtocolConversion__SseMaxQueuedEvents
ProtocolConversion__SseMaxQueuedBytes
REQUIRED_KEYS
[ "${#missing_keys[@]}" -eq 0 ] || fail "Remote .env has invalid or empty values for: ${missing_keys[*]}"

command -v docker >/dev/null 2>&1 || fail "docker is not installed"
command -v curl >/dev/null 2>&1 || fail "curl is not installed"
command -v perl >/dev/null 2>&1 || fail "perl is not installed"
if docker compose version >/dev/null 2>&1; then COMPOSE=(docker compose)
elif command -v docker-compose >/dev/null 2>&1; then COMPOSE=(docker-compose)
else fail "docker compose is not available"
fi

for dependency in "$POSTGRES_CONTAINER_NAME" "$REDIS_CONTAINER_NAME"; do
  [ "$(docker inspect --format '{{.State.Status}}' "$dependency" 2>/dev/null || true)" = running ] || fail "Dependency container is not running: $dependency"
done
if ! docker network inspect "$NETWORK_NAME" >/dev/null 2>&1; then
  docker network create "$NETWORK_NAME" >/dev/null || fail "Failed to create shared Docker network: $NETWORK_NAME"
fi

exec 9>"$DEPLOY_DIR/.deploy.lock"
if command -v flock >/dev/null 2>&1; then flock -n 9 || fail "Another deployment is already running"; fi
trap cleanup EXIT
trap 'exit 129' HUP
trap 'exit 130' INT
trap 'exit 143' TERM

if [ "$REGISTRY_AUTH_ENABLED" = 1 ]; then
  [ -n "$REGISTRY_USERNAME" ] || fail "REGISTRY_USERNAME is required"
  IFS= read -r REGISTRY_TOKEN
  [ -n "$REGISTRY_TOKEN" ] || fail "Registry token was not provided"
  DOCKER_CONFIG_DIR="$(mktemp -d)"
  chmod 700 "$DOCKER_CONFIG_DIR"
  export DOCKER_CONFIG="$DOCKER_CONFIG_DIR"
  printf '%s' "$REGISTRY_TOKEN" | docker login "$REGISTRY_HOST" --username "$REGISTRY_USERNAME" --password-stdin
  unset REGISTRY_TOKEN
fi

mapping_port() {
  local mapping="$1"
  local -a fields
  IFS=: read -r -a fields <<< "$mapping"
  case "${#fields[@]}" in
    2) printf '%s' "${fields[0]}" ;;
    3) printf '%s' "${fields[1]}" ;;
    *) fail "Port mapping must be host:container or bind:host:container: $mapping" ;;
  esac
}

validate_port_mapping() {
  local mapping="$1"
  local bind host container
  local -a fields
  IFS=: read -r -a fields <<< "$mapping"
  case "${#fields[@]}" in
    2) bind=""; host="${fields[0]}"; container="${fields[1]}" ;;
    3) bind="${fields[0]}"; host="${fields[1]}"; container="${fields[2]}" ;;
    *) fail "Port mapping must be host:container or bind:host:container: $mapping" ;;
  esac
  case "$host:$container" in *[!0-9:]*|:*) fail "Port mapping contains invalid ports: $mapping" ;; esac
  if [ -n "$bind" ]; then
    case "$bind" in *[!A-Za-z0-9._-]*) fail "Port mapping contains an invalid bind address: $mapping" ;; esac
  fi
  [ "$host" -ge 1 ] && [ "$host" -le 65535 ] || fail "Host port is outside 1-65535: $host"
  [ "$container" -ge 1 ] && [ "$container" -le 65535 ] || fail "Container port is outside 1-65535: $container"
}

mapping_container_port() {
  local mapping="$1"
  local -a fields
  IFS=: read -r -a fields <<< "$mapping"
  case "${#fields[@]}" in
    2) printf '%s' "${fields[1]}" ;;
    3) printf '%s' "${fields[2]}" ;;
    *) fail "Invalid port mapping: $mapping" ;;
  esac
}

next_mapping() {
  local mapping="$1"
  validate_port_mapping "$mapping"
  local -a fields
  IFS=: read -r -a fields <<< "$mapping"
  local bind="" host container
  case "${#fields[@]}" in
    2) host="${fields[0]}"; container="${fields[1]}" ;;
    3) bind="${fields[0]}"; host="${fields[1]}"; container="${fields[2]}" ;;
    *) fail "Invalid port mapping: $mapping" ;;
  esac
  case "$host:$container" in *[!0-9:]*|:*) fail "Invalid port mapping: $mapping" ;; esac
  if [ -n "$bind" ]; then printf '%s:%s:%s' "$bind" "$((10#$host + 1))" "$container"
  else printf '%s:%s' "$((10#$host + 1))" "$container"
  fi
}

SLOT_GREEN_PORT_MAPPING="${SLOT_GREEN_PORT_MAPPING:-$(next_mapping "$SLOT_BLUE_PORT_MAPPING")}"
validate_port_mapping "$SLOT_BLUE_PORT_MAPPING"
validate_port_mapping "$SLOT_GREEN_PORT_MAPPING"
BLUE_PORT="$(mapping_port "$SLOT_BLUE_PORT_MAPPING")"
GREEN_PORT="$(mapping_port "$SLOT_GREEN_PORT_MAPPING")"
[ "$BLUE_PORT" != "$GREEN_PORT" ] || fail "Blue and green ports must differ"

slot_name() {
  case "$1" in
    blue) printf '%s' "$SLOT_BLUE_NAME" ;;
    green) printf '%s' "$SLOT_GREEN_NAME" ;;
    legacy) printf '%s' "$SERVICE_NAME" ;;
    *) fail "Invalid slot: $1" ;;
  esac
}
slot_port() {
  case "$1" in
    blue) mapping_port "$SLOT_BLUE_PORT_MAPPING" ;;
    green) mapping_port "$SLOT_GREEN_PORT_MAPPING" ;;
    legacy) mapping_port "$APP_PORT_MAPPING" ;;
    *) fail "Invalid slot: $1" ;;
  esac
}
slot_container_port() {
  case "$1" in
    blue) mapping_container_port "$SLOT_BLUE_PORT_MAPPING" ;;
    green) mapping_container_port "$SLOT_GREEN_PORT_MAPPING" ;;
    legacy) mapping_container_port "$APP_PORT_MAPPING" ;;
    *) fail "Invalid slot: $1" ;;
  esac
}
slot_mapping() {
  case "$1" in
    blue) printf '%s' "$SLOT_BLUE_PORT_MAPPING" ;;
    green) printf '%s' "$SLOT_GREEN_PORT_MAPPING" ;;
    *) fail "Invalid slot: $1" ;;
  esac
}
slot_project() { printf '%s-%s' "$SERVICE_NAME" "$1"; }
container_running() {
  [ "$(docker inspect --format '{{.State.Status}}' "$1" 2>/dev/null || true)" = running ]
}

nginx_active_port() {
  [ -r "$NGINX_UPSTREAM_FILE" ] || return 1
  awk '
    /upstream[[:space:]]+ocxp_backend[[:space:]]*\{/ { in_upstream = 1; next }
    in_upstream && /}/ { in_upstream = 0 }
    in_upstream && /server[[:space:]]+127\.0\.0\.1:[0-9]+/ {
      line = $0
      sub(/^.*server[[:space:]]+127\.0\.0\.1:/, "", line)
      sub(/[^0-9].*$/, "", line)
      print line
      exit
    }
  ' "$NGINX_UPSTREAM_FILE"
}

read_active_connection_metrics() {
  local port="$1"
  local timeout="${2:-$CONNECTION_METRICS_TIMEOUT_SECONDS}"
  local payload sse websocket
  payload="$(curl --fail --silent --show-error --max-time "$timeout" \
    "http://127.0.0.1:$port$CONNECTION_METRICS_PATH" 2>/dev/null | tr -d '\r\n')" || return 1
  sse="$(printf '%s' "$payload" | sed -nE 's/.*"activeSseConnections"[[:space:]]*:[[:space:]]*([0-9]+).*/\1/p' | head -n 1)"
  websocket="$(printf '%s' "$payload" | sed -nE 's/.*"activeWebSocketConnections"[[:space:]]*:[[:space:]]*([0-9]+).*/\1/p' | head -n 1)"
  if [ -z "$sse" ] || [ -z "$websocket" ]; then return 1; fi
  case "$sse$websocket" in *[!0-9]*) return 1 ;; esac
  printf '%s %s' "$sse" "$websocket"
}

# Count every established socket accepted by the app, including HTTP keep-alive.
# This deliberately over-counts rather than risk interrupting an unclassified stream.
count_tcp_connections() {
  local container="$1"
  local port="$2"
  local port_hex raw count
  printf -v port_hex '%04X' "$port"
  raw="$(docker exec "$container" sh -c 'cat /proc/net/tcp /proc/net/tcp6' 2>/dev/null)" \
    || return 1
  count="$(printf '%s\n' "$raw" | awk -v port="$port_hex" 'NR > 1 && $4 == "01" { split($2, endpoint, ":"); if (toupper(endpoint[2]) == port) count++ } END { print count + 0 }')"
  case "$count" in *[!0-9]*|'') return 1 ;; esac
  printf '%s' "$count"
}

slot_connections_are_zero() {
  local container="$1"
  local container_port="$2"
  local host_port="$3"
  local metrics sse websocket tcp_connections
  if metrics="$(read_active_connection_metrics "$host_port")"; then
    read -r sse websocket <<< "$metrics"
    [ "$sse" -eq 0 ] && [ "$websocket" -eq 0 ]
    return
  fi
  tcp_connections="$(count_tcp_connections "$container" "$container_port")" || return 1
  [ "$tcp_connections" -eq 0 ]
}

wait_for_legacy_drain() {
  local container="$1"
  local container_port="$2"
  local started_at="$SECONDS"
  local deadline=$((SECONDS + DRAIN_TIMEOUT_SECONDS))
  local connections remaining sleep_seconds

  while [ "$SECONDS" -lt "$deadline" ]; do
    connections="$(count_tcp_connections "$container" "$container_port")" || connections=-1
    echo "Inactive legacy backend established connections=$connections (elapsed $((SECONDS - started_at))s)"
    [ "$connections" = 0 ] && return 0
    remaining=$((deadline - SECONDS))
    sleep_seconds="$HEALTH_POLL_INTERVAL_SECONDS"
    if [ "$sleep_seconds" -gt "$remaining" ]; then sleep_seconds="$remaining"; fi
    sleep "$sleep_seconds"
  done

  connections="$(count_tcp_connections "$container" "$container_port")" || connections=-1
  echo "Inactive legacy backend connections at deadline=$connections"
  [ "$connections" = 0 ]
}

retire_container() {
  local name="$1"
  local grace_seconds="$2"
  local context="$3"

  if ! docker stop --time "$grace_seconds" "$name" >/dev/null; then
    fail "Failed to stop $context container $name"
  fi
  if ! docker rm "$name" >/dev/null; then
    fail "Failed to remove $context container $name after it stopped"
  fi
}

force_retire_container() {
  local name="$1"
  local context="$2"

  echo "Drain deadline expired; forcing retirement of $context container $name (5-second stop grace)" >&2
  retire_container "$name" 5 "$context"
}

if [ -f "$STATE_FILE" ]; then
  active_slot="$(tr -d '\r\n[:space:]' < "$STATE_FILE")"
  case "$active_slot" in blue|green) ;; *) fail "Invalid slot state in $STATE_FILE" ;; esac
else
  configured_port="$(nginx_active_port || true)"
  if [ "$configured_port" = "$GREEN_PORT" ]; then
    active_slot=green
  elif [ "$configured_port" = "$BLUE_PORT" ]; then
    if container_running "$SERVICE_NAME" && ! container_running "$SLOT_BLUE_NAME"; then active_slot=legacy
    else active_slot=blue
    fi
  elif [ "$configured_port" = "$(mapping_port "$APP_PORT_MAPPING")" ] && container_running "$SERVICE_NAME"; then
    active_slot=legacy
  elif container_running "$SERVICE_NAME"; then
    active_slot=legacy
  elif container_running "$SLOT_BLUE_NAME"; then
    active_slot=blue
  elif container_running "$SLOT_GREEN_NAME"; then
    active_slot=green
  else
    fail "Cannot identify a running active slot; refusing to deploy"
  fi
fi

# The upstream is the source of truth if a prior runner was interrupted between
# reloading Nginx and persisting the slot state.
configured_port="$(nginx_active_port || true)"
case "$configured_port" in
  "$BLUE_PORT")
    if container_running "$SERVICE_NAME" && ! container_running "$SLOT_BLUE_NAME"; then active_slot=legacy
    else active_slot=blue
    fi
    ;;
  "$GREEN_PORT") active_slot=green ;;
  '') ;;
  *) fail "Nginx points to unrecognized backend port $configured_port" ;;
esac

case "$active_slot" in
  blue) target_slot=green ;;
  green|legacy) target_slot=blue ;;
  *) fail "Unsupported active slot: $active_slot" ;;
esac
if [ "$active_slot" = legacy ] && [ "$BLUE_PORT" = "$(mapping_port "$APP_PORT_MAPPING")" ]; then target_slot=green; fi
target_name="$(slot_name "$target_slot")"
target_port="$(slot_port "$target_slot")"
target_mapping="$(slot_mapping "$target_slot")"
target_container_port="$(mapping_container_port "$target_mapping")"
target_project="$(slot_project "$target_slot")"
active_name="$(slot_name "$active_slot")"
active_port="$(slot_port "$active_slot")"
active_container_port="$(slot_container_port "$active_slot")"

echo "Active slot: $active_slot ($active_name:$active_port)"
echo "Candidate slot: $target_slot ($target_name:$target_port)"
echo "Pulling image: $IMAGE_REF"
docker pull "$IMAGE_REF"

previous_image="$(docker inspect --format '{{.Config.Image}}' "$active_name" 2>/dev/null || true)"
if [ -n "$previous_image" ]; then
  printf '%s\n' "$previous_image" > "$DEPLOY_DIR/.previous-image"
else
  rm -f "$DEPLOY_DIR/.previous-image"
fi

if container_running "$target_name"; then
  slot_connections_are_zero "$target_name" "$target_container_port" "$target_port" \
    || fail "Inactive slot $target_name still has active or unclassified connections; refusing to interrupt it"
  docker stop --time "$STOP_GRACE_SECONDS" "$target_name" >/dev/null
fi
docker rm "$target_name" >/dev/null 2>&1 || true

if [ "$target_name" != "$SERVICE_NAME" ] && container_running "$SERVICE_NAME"; then
  if [ "$active_slot" = legacy ]; then
    legacy_port="$(mapping_port "$APP_PORT_MAPPING")"
    [ "$legacy_port" != "$target_port" ] \
      || fail "Legacy container already owns candidate port $target_port; fix slot port mappings before deploying"
  else
    legacy_container_port="$(mapping_container_port "$APP_PORT_MAPPING")"
    if wait_for_legacy_drain "$SERVICE_NAME" "$legacy_container_port"; then
      echo "Removing drained legacy container $SERVICE_NAME"
      retire_container "$SERVICE_NAME" "$STOP_GRACE_SECONDS" "legacy"
    else
      force_retire_container "$SERVICE_NAME" "legacy"
    fi
  fi
fi
mkdir -p "$DEPLOY_DIR/logs/$target_slot"
mkdir -p "$DEPLOY_DIR/logs/keys"
mkdir -p "$DEPLOY_DIR/logs/opencodex.keys"

export IMAGE_NAME="$IMAGE_REF"
export SERVICE_NAME="$target_name"
export APP_PORT_MAPPING="$target_mapping"
export APP_LOG_DIR="./logs/$target_slot"
export DEPLOY_SLOT="$target_slot"
export POSTGRES_CONTAINER_NAME REDIS_CONTAINER_NAME NETWORK_NAME
export DOCKER_LOG_MAX_SIZE DOCKER_LOG_MAX_FILE
export STOP_GRACE_PERIOD="${STOP_GRACE_SECONDS}s"
cd "$DEPLOY_DIR"

echo "Starting candidate container $target_name"
"${COMPOSE[@]}" -p "$target_project" up -d --no-build --no-deps --force-recreate "$COMPOSE_SERVICE"

wait_for_health() {
  local deadline=$((SECONDS + HEALTH_TIMEOUT_SECONDS)) status
  while [ "$SECONDS" -lt "$deadline" ]; do
    status="$(docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' "$target_name" 2>/dev/null || printf missing)"
    case "$status" in
      healthy)
        curl --fail --silent --show-error --max-time 10 "http://127.0.0.1:$target_port/health" >/dev/null && return 0
        ;;
      unhealthy|exited|dead|missing)
        docker logs --tail 120 "$target_name" >&2 || true
        return 1
        ;;
      *) echo "Waiting for $target_name health: $status" ;;
    esac
    sleep "$HEALTH_POLL_INTERVAL_SECONDS"
  done
  return 1
}

cleanup_candidate() {
  docker stop --time "$STOP_GRACE_SECONDS" "$target_name" >/dev/null 2>&1 || true
  docker rm "$target_name" >/dev/null 2>&1 || true
}

if ! wait_for_health || ! curl --fail --silent --show-error --max-time 15 "http://127.0.0.1:$target_port$SMOKE_TEST_PATH" >/dev/null; then
  cleanup_candidate
  fail "Candidate failed health/smoke checks; old slot remains active"
fi

[ -r "$NGINX_UPSTREAM_FILE" ] || { cleanup_candidate; fail "Nginx config not readable: $NGINX_UPSTREAM_FILE"; }
restore_nginx_backup() {
  local restore_staged="${NGINX_UPSTREAM_FILE}.ocxp-restore.$$"
  sudo -n install -m 0644 "$NGINX_BACKUP_FILE" "$restore_staged" \
    && sudo -n mv -f "$restore_staged" "$NGINX_UPSTREAM_FILE"
}

rollback_backend() {
  restore_nginx_backup
  sudo -n nginx -t && sudo -n nginx -s reload && NGINX_SWITCH_STAGE=0
}

write_active_slot() {
  local tmp="$STATE_FILE.tmp.$$"
  printf '%s\n' "$target_slot" > "$tmp"
  mv -f "$tmp" "$STATE_FILE"
}

write_active_image() {
  local image="$1"
  local tmp="$DEPLOY_DIR/.active-image.tmp.$$"
  printf '%s\n' "$image" > "$tmp"
  mv -f "$tmp" "$DEPLOY_DIR/.active-image"
}

restore_previous_slot_state() {
  if [ "$active_slot" = legacy ]; then
    rm -f "$STATE_FILE"
  else
    printf '%s\n' "$active_slot" > "$STATE_FILE"
  fi
  if [ -n "${previous_image:-}" ]; then
    write_active_image "$previous_image"
  else
    rm -f "$DEPLOY_DIR/.active-image"
  fi
}

NGINX_BACKUP_FILE="$(mktemp "$DEPLOY_DIR/.nginx-backup.XXXXXX")"
cat "$NGINX_UPSTREAM_FILE" > "$NGINX_BACKUP_FILE"
NGINX_CONFIG_TEMP="$(mktemp "$DEPLOY_DIR/.nginx-candidate.XXXXXX")"
NGINX_PORT="$target_port" perl -0pe 's{(upstream\s+ocxp_backend\s*\{\s*server\s+127\.0\.0\.1:)[0-9]+(;)}{$1.$ENV{NGINX_PORT}.$2}se' \
  "$NGINX_BACKUP_FILE" > "$NGINX_CONFIG_TEMP"
if cmp -s "$NGINX_BACKUP_FILE" "$NGINX_CONFIG_TEMP"; then
  cleanup_candidate
  fail "Nginx upstream block was not found in $NGINX_UPSTREAM_FILE"
fi
NGINX_STAGED_FILE="${NGINX_UPSTREAM_FILE}.ocxp-staged.$$"
NGINX_SWITCH_STAGE=1
sudo -n install -m 0644 "$NGINX_CONFIG_TEMP" "$NGINX_STAGED_FILE"
sudo -n mv -f "$NGINX_STAGED_FILE" "$NGINX_UPSTREAM_FILE"

if ! sudo -n nginx -t; then
  if restore_nginx_backup; then
    NGINX_SWITCH_STAGE=0
    cleanup_candidate
  else
    KEEP_NGINX_BACKUP=1
    echo "Unable to restore Nginx config; backup kept at $NGINX_BACKUP_FILE" >&2
  fi
  fail "Nginx config test failed; old slot remains active"
fi
if ! sudo -n nginx -s reload; then
  if restore_nginx_backup && sudo -n nginx -t && sudo -n nginx -s reload; then
    NGINX_SWITCH_STAGE=0
    cleanup_candidate
    fail "Nginx reload failed; previous backend restored"
  fi
  KEEP_NGINX_BACKUP=1
  echo "Nginx reload and restoration both failed; candidate left running and backup kept at $NGINX_BACKUP_FILE" >&2
  fail "Nginx state is uncertain; both containers were left running for recovery"
fi
NGINX_SWITCH_STAGE=2
switch_at=$SECONDS
switch_deadline=$((switch_at + DRAIN_TIMEOUT_SECONDS))
write_active_slot
write_active_image "$IMAGE_REF"

wait_for_public_health() {
  [ -n "$PUBLIC_HEALTH_URL" ] || return 0
  local deadline=$((SECONDS + PUBLIC_HEALTH_TIMEOUT_SECONDS))
  local remaining request_timeout sleep_seconds
  if [ "$deadline" -gt "$switch_deadline" ]; then deadline="$switch_deadline"; fi
  while [ "$SECONDS" -lt "$deadline" ]; do
    remaining=$((deadline - SECONDS))
    [ "$remaining" -gt 0 ] || break
    request_timeout=10
    if [ "$request_timeout" -gt "$remaining" ]; then request_timeout="$remaining"; fi
    curl --fail --silent --show-error --max-time "$request_timeout" "$PUBLIC_HEALTH_URL" >/dev/null 2>&1 && return 0
    sleep_seconds="$HEALTH_POLL_INTERVAL_SECONDS"
    remaining=$((deadline - SECONDS))
    if [ "$sleep_seconds" -gt "$remaining" ]; then sleep_seconds="$remaining"; fi
    [ "$sleep_seconds" -gt 0 ] && sleep "$sleep_seconds"
  done
  return 1
}

rollback_after_failed_switch() {
  local reason="$1"
  if rollback_backend; then
    restore_previous_slot_state
    cleanup_candidate
    fail "$reason; previous backend restored"
  fi
  KEEP_NGINX_BACKUP=1
  echo "$reason and Nginx rollback failed; backup kept at $NGINX_BACKUP_FILE" >&2
  fail "$reason; both containers were left running for recovery"
}

wait_for_public_health || rollback_after_failed_switch "Public health check failed after switch"

observe_deadline=$((SECONDS + OBSERVE_TIMEOUT_SECONDS))
if [ "$observe_deadline" -gt "$switch_deadline" ]; then observe_deadline="$switch_deadline"; fi
while [ "$SECONDS" -lt "$observe_deadline" ]; do
  remaining=$((observe_deadline - SECONDS))
  [ "$remaining" -gt 0 ] || break
  status="$(docker inspect --format '{{.State.Health.Status}}' "$target_name" 2>/dev/null || true)"
  if [ "$status" = unhealthy ] || [ "$status" = exited ] || [ "$status" = dead ]; then
    rollback_after_failed_switch "Candidate failed after traffic switch"
  fi
  if [ -n "$PUBLIC_HEALTH_URL" ]; then
    request_timeout=10
    if [ "$request_timeout" -gt "$remaining" ]; then request_timeout="$remaining"; fi
    if ! curl --fail --silent --show-error --max-time "$request_timeout" "$PUBLIC_HEALTH_URL" >/dev/null 2>&1; then
      rollback_after_failed_switch "Public health check failed during observation"
    fi
  fi
  remaining=$((observe_deadline - SECONDS))
  sleep_seconds="$HEALTH_POLL_INTERVAL_SECONDS"
  if [ "$sleep_seconds" -gt "$remaining" ]; then sleep_seconds="$remaining"; fi
  [ "$sleep_seconds" -gt 0 ] && sleep "$sleep_seconds"
done

drain_deadline="$switch_deadline"
drain_verified=0
drain_zero_samples=0
while [ "$SECONDS" -lt "$drain_deadline" ]; do
  remaining=$((drain_deadline - SECONDS))
  [ "$remaining" -gt 0 ] || break
  metrics_timeout="$CONNECTION_METRICS_TIMEOUT_SECONDS"
  if [ "$metrics_timeout" -gt "$remaining" ]; then metrics_timeout="$remaining"; fi
  if old_metrics="$(read_active_connection_metrics "$active_port" "$metrics_timeout")"; then
    read -r old_sse old_websocket <<< "$old_metrics"
    echo "Old backend active SSE=$old_sse WebSocket=$old_websocket (elapsed $((SECONDS - switch_at))s)"
    if [ "$old_sse" -eq 0 ] && [ "$old_websocket" -eq 0 ]; then
      drain_zero_samples=$((drain_zero_samples + 1))
    else
      drain_zero_samples=0
    fi
  else
    old_tcp_connections="$(count_tcp_connections "$active_name" "$active_container_port")" || old_tcp_connections=-1
    echo "Old backend established connections=$old_tcp_connections (elapsed $((SECONDS - switch_at))s)"
    if [ "$old_tcp_connections" = 0 ]; then
      drain_zero_samples=$((drain_zero_samples + 1))
    else
      drain_zero_samples=0
    fi
  fi

  elapsed_after_switch=$((SECONDS - switch_at))
  if [ "$elapsed_after_switch" -ge "$MIN_DRAIN_SECONDS" ] && [ "$drain_zero_samples" -ge 2 ]; then
    drain_verified=1
    break
  fi
  remaining=$((drain_deadline - SECONDS))
  sleep_seconds="$HEALTH_POLL_INTERVAL_SECONDS"
  if [ "$sleep_seconds" -gt "$remaining" ]; then sleep_seconds="$remaining"; fi
  [ "$sleep_seconds" -gt 0 ] && sleep "$sleep_seconds"
done

PRESERVE_SWITCH_ON_FAILURE=1
if [ "$drain_verified" -eq 1 ]; then
  echo "Old backend drained; stopping $active_name gracefully"
  retire_container "$active_name" "$STOP_GRACE_SECONDS" "old backend"
else
  if old_metrics="$(read_active_connection_metrics "$active_port" 1)"; then
    read -r old_sse old_websocket <<< "$old_metrics"
    echo "Drain grace expired with old backend active SSE=$old_sse WebSocket=$old_websocket" >&2
  else
    old_tcp_connections="$(count_tcp_connections "$active_name" "$active_container_port")" || old_tcp_connections=-1
    echo "Drain grace expired with old backend established connections=$old_tcp_connections" >&2
  fi
  force_retire_container "$active_name" "old backend"
fi

echo "Deployment complete: $IMAGE_REF"
echo "Active slot: $target_slot ($target_name)"
