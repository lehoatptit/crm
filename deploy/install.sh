#!/usr/bin/env bash
# Cài OMINI-CRM trên Ubuntu/Debian (không dùng Docker): Python venv + systemd + Nginx.
# Dùng: sudo bash deploy/install.sh [ten-mien.vn]
set -euo pipefail
DOMAIN="${1:-_}"
APP_DIR=/opt/saleflow-crm
SRC_DIR="$(cd "$(dirname "$0")/.." && pwd)"

[ "$(id -u)" -eq 0 ] || { echo "Hãy chạy bằng sudo"; exit 1; }
python3 -c 'import sys; sys.exit(sys.version_info < (3, 10))' 2>/dev/null || {
  echo "Cần Python >= 3.10 (Ubuntu 22.04/24.04 hoặc Debian 12)."; exit 1; }

apt-get update
apt-get install -y git python3 python3-venv python3-pip nginx rsync openssl certbot python3-certbot-nginx

id crm >/dev/null 2>&1 || useradd -r -s /usr/sbin/nologin -d "$APP_DIR" crm
mkdir -p "$APP_DIR"
rsync -a --delete --exclude .git --exclude .venv --exclude data --exclude .env "$SRC_DIR/" "$APP_DIR/"
mkdir -p "$APP_DIR/data"

if [ ! -f "$APP_DIR/.env" ]; then
  cp "$APP_DIR/.env.example" "$APP_DIR/.env"
  sed -i "s/^SECRET_KEY=.*/SECRET_KEY=$(openssl rand -hex 32)/" "$APP_DIR/.env"
  PW="$(openssl rand -base64 12 | tr -d '/+=')"
  sed -i "s/^ADMIN_PASSWORD=.*/ADMIN_PASSWORD=$PW/" "$APP_DIR/.env"
  [ "$DOMAIN" != "_" ] && sed -i "s#^PUBLIC_URL=.*#PUBLIC_URL=https://$DOMAIN#" "$APP_DIR/.env"
  echo ">>> Mật khẩu admin ban đầu: $PW  (đăng nhập bằng admin@example.com, rồi đổi ngay)"
fi
chmod 600 "$APP_DIR/.env"

python3 -m venv "$APP_DIR/.venv"
"$APP_DIR/.venv/bin/pip" install --upgrade pip -q
"$APP_DIR/.venv/bin/pip" install -r "$APP_DIR/requirements.txt" -q
chown -R crm:crm "$APP_DIR"

# Nhật ký (xem: saleflow-logs --help): chat/ (hội thoại, nhân viên), connection/ (kết nối), service/ (dịch vụ)
mkdir -p /var/log/saleflow-crm/chat /var/log/saleflow-crm/connection /var/log/saleflow-crm/service
chown -R crm:crm /var/log/saleflow-crm
chmod 750 /var/log/saleflow-crm /var/log/saleflow-crm/chat /var/log/saleflow-crm/connection /var/log/saleflow-crm/service
cp "$APP_DIR/deploy/logrotate.conf" /etc/logrotate.d/saleflow-crm
cp "$APP_DIR/deploy/saleflow-logs" /usr/local/bin/saleflow-logs
chmod +x /usr/local/bin/saleflow-logs

cp "$APP_DIR/deploy/saleflow-crm.service" /etc/systemd/system/
systemctl daemon-reload
systemctl enable --now saleflow-crm
systemctl restart saleflow-crm

NGX=/etc/nginx/sites-available/saleflow-crm
if [ -f "$NGX" ] && grep -q ssl_certificate "$NGX"; then
  echo "Giữ nguyên cấu hình Nginx hiện có (đã có HTTPS)"
else
  sed "s/DOMAIN_HERE/$DOMAIN/" "$APP_DIR/deploy/nginx.conf" > "$NGX"
fi
sed -i 's/client_max_body_size [0-9]*m;/client_max_body_size 30m;/' "$NGX"   # gửi ảnh / tệp tới 25 MB
# Bổ sung khối /api/stream (thông báo thời gian thực) vào cấu hình đã có, kể cả cấu hình HTTPS do certbot sửa
cp "$NGX" "$NGX.bak"
python3 - "$NGX" "$APP_DIR/deploy/nginx.conf" <<'PY'
import re, sys
conf, tpl = sys.argv[1], open(sys.argv[2]).read()
s = open(conf).read()
if "location /api/stream" not in s:
    blk = tpl[tpl.index("    # >>> realtime"):tpl.index("    # <<< realtime")] + "    # <<< realtime" + chr(10) * 2
    s = re.sub(r"(?m)^[ \t]*location / \{", lambda m: blk + m.group(0), s)
    open(conf, "w").write(s)
    print("Đã thêm cấu hình Nginx cho thông báo thời gian thực")
PY
nginx -t || { echo "Cấu hình Nginx lỗi — khôi phục bản cũ"; cp "$NGX.bak" "$NGX"; }
ln -sf /etc/nginx/sites-available/saleflow-crm /etc/nginx/sites-enabled/saleflow-crm
rm -f /etc/nginx/sites-enabled/default
nginx -t && systemctl reload nginx

# Sao lưu hằng ngày lúc 2h sáng
cp "$APP_DIR/deploy/backup.sh" /usr/local/bin/saleflow-backup
chmod +x /usr/local/bin/saleflow-backup
echo "0 2 * * * root /usr/local/bin/saleflow-backup" > /etc/cron.d/saleflow-backup

echo "Hoàn tất. Truy cập: http://${DOMAIN/_/<IP-server>}"
echo "Bật HTTPS: sudo certbot --nginx -d $DOMAIN"
echo "Xem log phiên hội thoại: saleflow-logs --help   (thư mục /var/log/saleflow-crm)"
