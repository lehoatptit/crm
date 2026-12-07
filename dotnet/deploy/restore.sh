#!/usr/bin/env bash
# Khôi phục từ bản sao lưu của backup.sh — GHI ĐÈ dữ liệu hiện tại.
#   ./deploy/restore.sh backups/db-20261206-020000.dump [backups/uploads-20261206-020000.tar.gz]
set -euo pipefail
cd "$(dirname "$0")/.."
DUMP=${1:?Cách dùng: restore.sh <db-*.dump> [uploads-*.tar.gz]}
UPTAR=${2:-}
val() { grep -E "^$1=" .env 2>/dev/null | tail -1 | cut -d= -f2- || true; }
DB=$(val POSTGRES_DB); DB=${DB:-omini}
US=$(val POSTGRES_USER); US=${US:-omini}

read -r -p "Khôi phục sẽ GHI ĐÈ CSDL '$DB' hiện tại. Gõ YES để tiếp tục: " ok
[ "$ok" = "YES" ] || { echo "Hủy."; exit 1; }

SVCS="gateway identity crm omnichannel channels files reporting realtime telephony"
docker compose stop $SVCS
docker compose exec -T postgres pg_restore -U "$US" -d "$DB" --clean --if-exists --no-owner < "$DUMP"
if [ -n "$UPTAR" ]; then
  UP=$(val UPLOAD_PATH); UP=${UP:-./data/uploads}
  mkdir -p "$UP" && tar -xzf "$UPTAR" -C "$UP" && chown -R 1654:1654 "$UP" 2>/dev/null || true
fi
docker compose up -d
echo "Đã khôi phục."
