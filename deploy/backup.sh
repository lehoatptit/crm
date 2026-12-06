#!/usr/bin/env bash
# Sao lưu CSDL SaleFlow CRM (giữ 14 bản gần nhất) và thư mục ảnh / tệp đính kèm.
set -euo pipefail
APP_DIR=${APP_DIR:-/opt/saleflow-crm}
OUT=${BACKUP_DIR:-/var/backups/saleflow-crm}
mkdir -p "$OUT"
TS=$(date +%Y%m%d-%H%M%S)
DB_URL=$(grep -E '^DATABASE_URL=' "$APP_DIR/.env" | cut -d= -f2-)
if [[ "$DB_URL" == sqlite* ]]; then
  DB_FILE="$APP_DIR/data/crm.db"
  python3 -c "import sqlite3,sys;s=sqlite3.connect(sys.argv[1]);d=sqlite3.connect(sys.argv[2]);s.backup(d);d.close()" "$DB_FILE" "$OUT/crm-$TS.db"
  gzip "$OUT/crm-$TS.db"
else
  pg_dump "${DB_URL/+psycopg/}" | gzip > "$OUT/crm-$TS.sql.gz"
fi
ls -1t "$OUT"/crm-* | tail -n +15 | xargs -r rm -f
# Ảnh / tệp đính kèm: bản sao đồng bộ (chỉ chép tệp mới)
UP_DIR=$(grep -E '^UPLOAD_DIR=' "$APP_DIR/.env" | cut -d= -f2- || true)
UP_DIR=${UP_DIR:-$APP_DIR/data/uploads}
[ -d "$UP_DIR" ] && rsync -a "$UP_DIR/" "$OUT/uploads/"
echo "Backup: $OUT (crm-$TS)"
