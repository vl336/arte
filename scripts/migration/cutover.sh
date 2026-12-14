#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
POSTGRES_URL="${1:-${POSTGRES_URL:-}}"
CONTAINER_NAME="${CONTAINER_NAME:-picture-of-the-day-bot}"
VOLUME_NAME="${VOLUME_NAME:-picture_of_the_day_data}"
BACKUP_DIR="${BACKUP_DIR:-/tmp/potd-cutover-$(date -u +%Y%m%dT%H%M%SZ)}"

if [ -z "$POSTGRES_URL" ]; then
  echo "Usage: $0 <postgresql://user:pass@host:port/db?sslmode=require>" >&2
  exit 1
fi

if [ ! -f "${SCRIPT_DIR}/schema.sql" ] || [ ! -f "${SCRIPT_DIR}/migrate_sqlite_to_postgres.py" ]; then
  echo "Missing schema.sql or migrate_sqlite_to_postgres.py in ${SCRIPT_DIR}" >&2
  exit 1
fi

mkdir -p "$BACKUP_DIR"

echo "=== 1. Stopping bot container (${CONTAINER_NAME}) ==="
docker stop "$CONTAINER_NAME" || true

echo "=== 2. Copying raw volume data and taking consistent SQLite online backup ==="
mkdir -p "${BACKUP_DIR}/raw"
docker run --rm \
  -v "${VOLUME_NAME}:/app/data:ro" \
  -v "${BACKUP_DIR}:/backup" \
  python:3.12-slim \
  python -c "
import shutil, sqlite3, os
shutil.copytree('/app/data', '/backup/raw/data', dirs_exist_ok=True)
src_path = '/backup/raw/data/bot.db'
if not os.path.isfile(src_path):
    raise FileNotFoundError(f'SQLite database not found at {src_path}')
src = sqlite3.connect(src_path)
dst = sqlite3.connect('/backup/bot.db.bak')
src.backup(dst)
dst.close()
src.close()
print('SQLite online backup created at /backup/bot.db.bak, size:', os.path.getsize('/backup/bot.db.bak'))
"

echo "=== 3. Applying schema.sql to PostgreSQL ==="
docker run --rm -i postgres:17-alpine \
  psql "$POSTGRES_URL" -v ON_ERROR_STOP=1 < "${SCRIPT_DIR}/schema.sql"

echo "=== 4. Migrating data from bot.db.bak to PostgreSQL ==="
docker run --rm \
  -v "${BACKUP_DIR}:/backup:ro" \
  -v "${SCRIPT_DIR}:/scripts:ro" \
  python:3.12-slim \
  sh -c "pip install --no-cache-dir -q 'psycopg[binary]>=3.2,<4' && python /scripts/migrate_sqlite_to_postgres.py --sqlite /backup/bot.db.bak --postgres \"\$1\"" -- "$POSTGRES_URL"

echo "=== Cutover data migration complete ==="
echo "Backup preserved in: ${BACKUP_DIR}"
echo "Next: ensure DATABASE_CONNECTION_STRING is set in GitHub Secrets and merge PR 2 to deploy."
