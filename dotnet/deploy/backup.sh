#!/usr/bin/env bash
# Sao lưu OMINI-CRM (.NET): CSDL PostgreSQL (pg_dump, nén) + ảnh/tệp đính kèm. Giữ KEEP bản gần nhất (mặc định 14).
#   ./deploy/backup.sh
#   cron hằng ngày 2h:  0 2 * * * cd /opt/omini-crm/dotnet && ./deploy/backup.sh >> backups/backup.log 2>&1
set -euo pipefail
trap 'echo "✗ $(basename "$0") dừng do lỗi ở dòng $LINENO: $BASH_COMMAND" >&2' ERR
cd "$(dirname "$0")/.."
val() { grep -E "^$1=" .env 2>/dev/null | tail -1 | cut -d= -f2- || true; }
OUT=${BACKUP_DIR:-$(val BACKUP_DIR)}; OUT=${OUT:-./backups}
KEEP=${KEEP:-14}
mkdir -p "$OUT"
TS=$(date +%Y%m%d-%H%M%S)
DB=$(val POSTGRES_DB); DB=${DB:-omini}
US=$(val POSTGRES_USER); US=${US:-omini}

docker compose exec -T postgres pg_dump -U "$US" -d "$DB" -Fc > "$OUT/db-$TS.dump"
UP=$(val UPLOAD_PATH); UP=${UP:-./data/uploads}
[ -d "$UP" ] && tar -czf "$OUT/uploads-$TS.tar.gz" -C "$UP" .

ls -1t "$OUT"/db-*.dump 2>/dev/null | tail -n +$((KEEP + 1)) | xargs -r rm -f
ls -1t "$OUT"/uploads-*.tar.gz 2>/dev/null | tail -n +$((KEEP + 1)) | xargs -r rm -f
echo "Backup xong: $OUT/db-$TS.dump $( [ -d "$UP" ] && echo "+ uploads-$TS.tar.gz")"
