#!/usr/bin/env bash
set -euo pipefail

PG_URL="${1:-${POSTGRES_URL:-}}"
if [ -z "$PG_URL" ]; then
  echo "Usage: $0 <postgresql://user:pass@host:port/db?sslmode=require>" >&2
  exit 1
fi

# Extract host and port from PostgreSQL URI
HOST_PORT="$(python3 -c '
import sys
from urllib.parse import urlparse
u = urlparse(sys.argv[1])
if not u.hostname:
    sys.exit("Invalid PostgreSQL URL: missing hostname")
print(f"{u.hostname} {u.port or 5432}")
' "$PG_URL")"

PG_HOST="${HOST_PORT%% *}"
PG_PORT="${HOST_PORT##* }"

echo "=== 1. DNS resolution for ${PG_HOST} ==="
getent ahosts "$PG_HOST" || { echo "DNS resolution failed for $PG_HOST" >&2; exit 1; }

echo "=== 2. TCP connectivity to ${PG_HOST}:${PG_PORT} ==="
if command -v nc >/dev/null 2>&1; then
  nc -zv -w 5 "$PG_HOST" "$PG_PORT"
else
  timeout 5 bash -c "cat < /dev/null > /dev/tcp/${PG_HOST}/${PG_PORT}"
  echo "TCP connection to ${PG_HOST}:${PG_PORT} succeeded"
fi

echo "=== 3. Host psql check (if installed) ==="
if command -v psql >/dev/null 2>&1; then
  psql "$PG_URL" -v ON_ERROR_STOP=1 -c "SELECT version(), current_database(), (SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid()) AS ssl_used;"
else
  echo "psql not installed on host, skipping host psql check."
fi

echo "=== 4. Docker container psql + SSL check ==="
docker run --rm postgres:17-alpine \
  psql "$PG_URL" -v ON_ERROR_STOP=1 -c "SELECT version(), current_database(), (SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid()) AS ssl_used;"

echo "Connectivity check passed."
