#!/usr/bin/env bash
# Cài OMINI-CRM (.NET) lần đầu trên máy chủ Linux có Docker + Docker Compose v2.
#   cd /opt/omini-crm/dotnet && ./deploy/install.sh
# - Tạo .env từ .env.example nếu chưa có, tự sinh POSTGRES_PASSWORD / SECRET_KEY / ADMIN_PASSWORD còn trống
# - Tạo thư mục dữ liệu (quyền cho user trong container: uid 1654)
# - Build ảnh và chạy toàn bộ container
set -euo pipefail
cd "$(dirname "$0")/.."
APP_DIR=$(pwd)

command -v docker >/dev/null || { echo "Chưa cài Docker: https://docs.docker.com/engine/install/"; exit 1; }
docker compose version >/dev/null 2>&1 || { echo "Cần Docker Compose v2 (lệnh 'docker compose')"; exit 1; }

gen() { openssl rand -hex "$1" 2>/dev/null || head -c "$1" /dev/urandom | od -An -tx1 | tr -d ' \n'; }
setvar() { # setvar KEY VALUE — chỉ điền khi đang trống
  if grep -qE "^$1=$" .env; then sed -i "s|^$1=$|$1=$2|" .env; echo "  • đã sinh $1"; fi
}

if [ ! -f .env ]; then cp .env.example .env; chmod 600 .env; echo "Đã tạo .env từ .env.example"; fi
setvar POSTGRES_PASSWORD "$(gen 24)"
setvar SECRET_KEY "$(gen 32)"
if grep -qE "^ADMIN_PASSWORD=$" .env; then
  P=$(gen 8); setvar ADMIN_PASSWORD "$P"
  echo "  • mật khẩu admin đầu tiên: $P  (đổi sau khi đăng nhập)"
fi

# thư mục dữ liệu theo .env (mặc định ./data/...)
val() { grep -E "^$1=" .env 2>/dev/null | tail -1 | cut -d= -f2- || true; }
UP=$(val UPLOAD_PATH); UP=${UP:-./data/uploads}
LG=$(val LOG_PATH);    LG=${LG:-./data/logs}
IM=$(val IMPORT_DIR);  IM=${IM:-./data/import}
mkdir -p "$UP" "$LG"/chat "$LG"/connection "$LG"/service "$IM" backups
chown -R 1654:1654 "$UP" "$LG" 2>/dev/null || sudo chown -R 1654:1654 "$UP" "$LG"

if grep -q "ten-mien-cua-ban" .env; then
  echo "⚠  Nhớ sửa PUBLIC_URL trong .env thành tên miền thật (link webhook / khảo sát / tệp dùng địa chỉ này)."
fi

echo "Build ảnh và khởi động (lần đầu mất vài phút)..."
docker compose build
docker compose up -d
docker compose logs migrator --no-log-prefix | tail -20 || true

# logrotate cho log trên máy chủ (cần quyền root)
if [ -d /etc/logrotate.d ]; then
  sed "s|APP_LOG_DIR|$(cd "$LG" && pwd)|" deploy/logrotate.conf > /tmp/omini-crm.logrotate
  if cp /tmp/omini-crm.logrotate /etc/logrotate.d/omini-crm 2>/dev/null || sudo cp /tmp/omini-crm.logrotate /etc/logrotate.d/omini-crm; then
    echo "Đã cài /etc/logrotate.d/omini-crm"
  fi
fi

PORT=$(val HTTP_PORT); PORT=${PORT:-8080}
echo
docker compose ps
echo
echo "Xong. Kiểm tra:  curl -s http://127.0.0.1:${PORT}/api/health"
echo "Tiếp theo: cấu hình Nginx + HTTPS theo deploy/nginx-omini.conf, rồi mở PUBLIC_URL để đăng nhập."
