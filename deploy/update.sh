#!/usr/bin/env bash
# Cập nhật SaleFlow CRM lên phiên bản mới nhất từ GitHub, giữ nguyên dữ liệu, .env và HTTPS.
# Dùng (trong thư mục mã nguồn đã git clone):  sudo bash deploy/update.sh [ten-mien.vn]
set -euo pipefail
cd "$(dirname "$0")/.."
[ "$(id -u)" -eq 0 ] || { echo "Hãy chạy bằng sudo"; exit 1; }
git pull --ff-only
DOMAIN="${1:-}"
if [ -z "$DOMAIN" ] && [ -f /opt/saleflow-crm/.env ]; then
  DOMAIN="$(grep -E '^PUBLIC_URL=' /opt/saleflow-crm/.env | sed -E 's#^PUBLIC_URL=https?://##; s#/.*$##')"
fi
[ -n "$DOMAIN" ] || DOMAIN=_
command -v saleflow-backup >/dev/null && saleflow-backup || true   # sao lưu trước khi cập nhật
bash deploy/install.sh "$DOMAIN"
echo ">>> Đã cập nhật lên commit $(git rev-parse --short HEAD)"
