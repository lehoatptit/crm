#!/usr/bin/env bash
# Quản lý nơi lưu dữ liệu của OMINI-CRM trên máy chủ.
#   ./deploy/storage.sh             (= info) đường dẫn đang dùng, dung lượng từng loại tệp, ổ đĩa còn trống
#   ./deploy/storage.sh usage       dung lượng theo nguồn / kênh / tháng
#   ./deploy/storage.sh check       đối chiếu CSDL ↔ ổ đĩa: tệp bị mất, tệp thừa (chỉ báo cáo, không xóa)
#   ./deploy/storage.sh move /srv/omini
#                                   chuyển toàn bộ dữ liệu (uploads, logs, import, backups) ra thư mục riêng ngoài mã nguồn,
#                                   cập nhật .env rồi chạy lại — dừng dịch vụ ~1 phút
set -euo pipefail
trap 'echo "✗ $(basename "$0") dừng do lỗi ở dòng $LINENO: $BASH_COMMAND" >&2' ERR
cd "$(dirname "$0")/.."
val() { grep -E "^$1=" .env 2>/dev/null | tail -1 | cut -d= -f2- || true; }
abs() { case "$1" in /*) echo "$1" ;; *) echo "$(pwd)/${1#./}" ;; esac; }
UP=$(val UPLOAD_PATH); UP=${UP:-./data/uploads}
LG=$(val LOG_PATH); LG=${LG:-./data/logs}
IM=$(val IMPORT_DIR); IM=${IM:-./data/import}
BK=$(val BACKUP_DIR); BK=${BK:-./backups}
DB=$(val POSTGRES_DB); DB=${DB:-omini}
US=$(val POSTGRES_USER); US=${US:-omini}
sz() { [ -e "$1" ] && du -sh "$1" 2>/dev/null | cut -f1 || echo "—"; }
cnt() { [ -d "$1" ] && find "$1" -type f | wc -l || echo 0; }

info() {
  echo "== Nơi lưu dữ liệu (cấu hình trong .env)"
  printf "  %-22s %-45s %8s\n" "UPLOAD_PATH (tệp)" "$(abs "$UP")" "$(sz "$UP")"
  printf "  %-22s %-45s %8s\n" "LOG_PATH (nhật ký)" "$(abs "$LG")" "$(sz "$LG")"
  printf "  %-22s %-45s %8s\n" "IMPORT_DIR" "$(abs "$IM")" "$(sz "$IM")"
  printf "  %-22s %-45s %8s\n" "BACKUP_DIR (sao lưu)" "$(abs "$BK")" "$(sz "$BK")"
  printf "  %-22s %-45s %8s\n" "CSDL PostgreSQL" "volume Docker pgdata" "$(docker compose exec -T postgres psql -U "$US" -d "$DB" -tAc "SELECT pg_size_pretty(pg_database_size('$DB'))" 2>/dev/null || echo '?')"
  echo
  echo "== Tệp đính kèm theo loại"
  for d in customer agent facebook/comments facebook/replies; do
    [ -d "$UP/$d" ] || continue
    printf "  %-22s %6s tệp  %8s\n" "$d" "$(cnt "$UP/$d")" "$(sz "$UP/$d")"
  done
  old=$(find "$UP" -mindepth 1 -maxdepth 1 -type d -regex '.*/[0-9][0-9][0-9][0-9]' 2>/dev/null | wc -l)
  [ "$old" -gt 0 ] && echo "  (còn $old thư mục kiểu cũ YYYY/ ở gốc: ./deploy/update.sh tự chuyển tệp có trong CSDL; tệp còn sót lại là tệp thừa — xem ./deploy/storage.sh check)"
  echo
  echo "== Ổ đĩa"
  df -h "$(abs "$UP")" | sed 's/^/  /'
}

usage() {
  [ -d "$UP" ] || { echo "Chưa có thư mục $UP"; exit 0; }
  echo "== Theo nguồn / kênh"
  for d in "$UP"/customer/* "$UP"/agent/* "$UP"/facebook/*; do
    [ -d "$d" ] || continue
    printf "  %-30s %6s tệp  %8s\n" "${d#$UP/}" "$(cnt "$d")" "$(sz "$d")"
  done
  echo
  echo "== Theo tháng (mọi nguồn)"
  find "$UP" -mindepth 4 -maxdepth 4 -type d -regex '.*/[0-9][0-9][0-9][0-9]/[0-9][0-9]' 2>/dev/null \
    | awk -F/ '{print $(NF-1)"-"$NF" "$0}' | sort | while read -r m d; do echo "$m $(du -sk "$d" | cut -f1)"; done \
    | awk '{s[$1]+=$2} END {for (m in s) printf "  %s  %8.1f MB\n", m, s[m]/1024}' | sort
}

check() {
  [ -d "$UP" ] || { echo "Chưa có thư mục $UP"; exit 0; }
  tmp=$(mktemp -d)
  docker compose exec -T postgres psql -U "$US" -d "$DB" -tAc "SELECT path FROM files.uploads" | sed '/^$/d' | sort > "$tmp/db"
  (cd "$UP" && find . -type f | sed 's|^\./||') | sort > "$tmp/disk"
  miss=$(comm -23 "$tmp/db" "$tmp/disk" | wc -l); extra=$(comm -13 "$tmp/db" "$tmp/disk" | wc -l)
  echo "CSDL có $(wc -l < "$tmp/db") tệp · ổ đĩa có $(wc -l < "$tmp/disk") tệp"
  echo "Tệp có trong CSDL nhưng MẤT trên đĩa: $miss"; comm -23 "$tmp/db" "$tmp/disk" | head -20 | sed 's/^/  /'
  echo "Tệp trên đĩa KHÔNG có trong CSDL (thừa): $extra"; comm -13 "$tmp/db" "$tmp/disk" | head -20 | sed 's/^/  /'
  [ "$extra" -gt 0 ] && echo "(Không tự xóa. Danh sách đầy đủ: $tmp/disk vs $tmp/db)"
  return 0
}

move() {
  local base=${1:-}
  [ -n "$base" ] || { echo "Cách dùng: ./deploy/storage.sh move /srv/omini"; exit 1; }
  case "$base" in /*) ;; *) echo "Cần đường dẫn tuyệt đối, vd /srv/omini"; exit 1 ;; esac
  echo "Chuyển dữ liệu tới $base: uploads/ logs/ import/ backups/ — dịch vụ sẽ dừng trong lúc chép."
  read -r -p "Tiếp tục? [y/N] " ok; [ "$ok" = "y" ] || [ "$ok" = "Y" ] || exit 0
  mkdir -p "$base"/{uploads,logs,import,backups}
  docker compose stop
  for pair in "$UP:uploads" "$LG:logs" "$IM:import" "$BK:backups"; do
    src=${pair%%:*}; dst="$base/${pair##*:}"
    [ "$(abs "$src")" = "$dst" ] && continue
    [ -d "$src" ] || continue
    if command -v rsync >/dev/null; then rsync -a "$src"/ "$dst"/; else cp -a "$src"/. "$dst"/; fi
    echo "  ✓ $src → $dst ($(sz "$dst"))"
  done
  cp .env ".env.bak-$(date +%Y%m%d-%H%M%S)"
  setv() { if grep -qE "^$1=" .env; then sed -i "s|^$1=.*|$1=$2|" .env; else echo "$1=$2" >> .env; fi; }
  setv UPLOAD_PATH "$base/uploads"; setv LOG_PATH "$base/logs"; setv IMPORT_DIR "$base/import"; setv BACKUP_DIR "$base/backups"
  # xoay vòng log theo thư mục mới
  if [ -f /etc/logrotate.d/omini-crm ]; then
    sed "s|APP_LOG_DIR|$base/logs|" deploy/logrotate.conf > /etc/logrotate.d/omini-crm 2>/dev/null && echo "  ✓ logrotate → $base/logs" || echo "  ! cập nhật /etc/logrotate.d/omini-crm cần quyền root"
  fi
  docker compose up -d
  if crontab -l 2>/dev/null | grep -q "backups/backup.log"; then
    echo "  ! Lịch sao lưu trong crontab còn ghi log vào ./backups — sửa bằng: crontab -e  →  ... >> $base/backups/backup.log 2>&1"
  fi
  echo "Xong. .env đã trỏ tới $base (bản cũ: .env.bak-*). Kiểm tra CRM chạy bình thường rồi mới xóa dữ liệu cũ trong ./data và ./backups."
}

case "${1:-info}" in
  info) info ;;
  usage) usage ;;
  check) check ;;
  move) move "${2:-}" ;;
  *) sed -n '2,9p' "$0" ;;
esac
