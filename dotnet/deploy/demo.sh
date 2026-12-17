#!/usr/bin/env bash
# Dữ liệu mẫu để xem thử dashboard / báo cáo (KHÔNG dùng trên hệ thống đang chạy thật nếu không muốn số liệu lẫn dữ liệu mẫu).
#   ./deploy/demo.sh load     # xóa bộ mẫu cũ (nếu có) rồi tạo mới — thời gian tính lùi từ hôm nay
#   ./deploy/demo.sh clear    # xóa toàn bộ dữ liệu mẫu, dữ liệu thật giữ nguyên
# Đăng nhập thử bằng nhân viên mẫu, vd tran.minh.duc@demo.omini.vn (danh sách in ra cuối lệnh load), mật khẩu chung Demo@123
set -euo pipefail
trap 'echo "✗ $(basename "$0") dừng do lỗi ở dòng $LINENO: $BASH_COMMAND" >&2' ERR
cd "$(dirname "$0")/.."
val() { grep -E "^$1=" .env 2>/dev/null | tail -1 | cut -d= -f2- || true; }
DB=$(val POSTGRES_DB); DB=${DB:-omini}
US=$(val POSTGRES_USER); US=${US:-omini}
psql_run() { docker compose exec -T postgres psql -q -v ON_ERROR_STOP=1 -U "$US" -d "$DB" "$@"; }

case "${1:-}" in
  load)
    [ "${SKIP_BACKUP:-0}" = "1" ] || { echo "→ Sao lưu trước khi nạp dữ liệu mẫu..."; ./deploy/backup.sh; }
    echo "→ Nạp dữ liệu mẫu..."
    cat deploy/demo/demo-clear.sql deploy/demo/demo-data.sql | psql_run
    echo "→ Tài khoản nhân viên mẫu (mật khẩu: Demo@123):"
    psql_run -At -F '  ' -c "SELECT email, name, role FROM identity.users WHERE email LIKE '%@demo.omini.vn' ORDER BY id"
    echo "✓ Xong. Tải lại trình duyệt (Ctrl+F5) để xem Bảng điều khiển, Tổng quan kinh doanh, Báo cáo CSKH, Cuộc gọi."
    echo "  Số liệu \"hôm nay\" chỉ đúng trong ngày nạp — muốn làm mới thì chạy lại: ./deploy/demo.sh load"
    ;;
  clear)
    cat deploy/demo/demo-clear.sql | psql_run
    echo "✓ Đã xóa toàn bộ dữ liệu mẫu."
    ;;
  *)
    echo "Cách dùng: $0 load | clear" >&2; exit 2 ;;
esac
