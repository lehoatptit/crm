#!/usr/bin/env bash
# Cập nhật OMINI-CRM (.NET) lên mã mới nhất: sao lưu → git pull → build → chạy lại (migrator tự nâng cấp schema).
#   ./deploy/update.sh            # bỏ qua sao lưu: SKIP_BACKUP=1 ./deploy/update.sh
set -euo pipefail
trap 'echo "✗ $(basename "$0") dừng do lỗi ở dòng $LINENO: $BASH_COMMAND" >&2' ERR
cd "$(dirname "$0")/.."
[ "${SKIP_BACKUP:-0}" = "1" ] || { echo "→ Sao lưu trước khi cập nhật..."; ./deploy/backup.sh; }
git pull --ff-only
docker compose build
docker compose up -d --remove-orphans
docker image prune -f >/dev/null || true
docker compose ps
