# SaleFlow CRM

Phần mềm CRM tiếng Việt, tự triển khai trên server Linux, có trợ lý AI.

## Tính năng
- **Lead**: thu lead (tay, nhập CSV, hoặc API từ website/landing page), trạng thái, tự chia lead đều cho nhân viên KD, **AI chấm điểm 0–100 và gợi ý bước tiếp theo**, chuyển lead thành khách hàng + cơ hội chỉ bằng 1 click.
- **Khách hàng**: cá nhân và doanh nghiệp, thẻ, nguồn, người phụ trách, lịch sử tương tác (ghi chú, cuộc gọi, email, cuộc họp), nhập/xuất CSV (mở được bằng Excel).
- **Cơ hội bán hàng**: bảng Kanban kéo-thả 5 giai đoạn, tổng giá trị từng cột, lịch sử thay đổi tự động.
- **Công việc**: hạn, ưu tiên, gắn với khách hàng, lead hoặc cơ hội; báo việc quá hạn.
- **Tổng quan**: KPI, doanh số 6 tháng, pipeline, lead theo nguồn/trạng thái, top nhân viên, hoạt động gần đây.
- **Hộp thư đa kênh Zalo OA + Facebook Messenger**: nhận và trả lời tin nhắn ngay trong CRM, tự tạo lead khi có khách mới nhắn tin, phân công người phụ trách, gắn hội thoại với lead/khách hàng, AI gợi ý câu trả lời, tự gia hạn access token Zalo.
- **Bài viết Fanpage**: bài đăng của Page tự hiện trong CRM; quản lý/trưởng nhóm phân bổ bài viết hoặc từng bình luận cho nhân viên (hoặc chia đều tự động); nhân viên trả lời bình luận công khai, nhắn riêng qua Messenger, ẩn bình luận, tạo lead; AI gợi ý câu trả lời.
- **Trợ lý AI** (Claude): tóm tắt khách hàng/cơ hội, soạn email, hỏi đáp về số liệu kinh doanh.
- **Phân quyền**: Quản trị / Quản lý / Trưởng nhóm (xem tất cả, phân bổ việc) / Nhân viên KD (chỉ xem dữ liệu mình phụ trách).
- CSDL SQLite (mặc định) hoặc PostgreSQL; sao lưu tự động hằng ngày.

## Cách 1 – Docker (khuyên dùng)
```bash
git clone <repo> saleflow-crm && cd saleflow-crm
cp .env.example .env
nano .env        # đặt ADMIN_PASSWORD, SECRET_KEY (openssl rand -hex 32), ANTHROPIC_API_KEY
echo "POSTGRES_PASSWORD=$(openssl rand -hex 16)" >> .env
docker compose --env-file .env up -d --build
```
Ứng dụng chạy ở `127.0.0.1:8000`. Đưa ra ngoài bằng Nginx (dùng `deploy/nginx.conf`) + Certbot cho HTTPS.

## Cách 2 – Cài trực tiếp (Ubuntu/Debian, systemd + Nginx)
```bash
git clone https://github.com/lehoatptit/crm.git && cd crm
sudo bash deploy/install.sh crm.congty.vn
sudo certbot --nginx -d crm.congty.vn     # HTTPS (tuỳ chọn)
```
Script sẽ: tạo user `crm`, cài vào `/opt/saleflow-crm`, tạo `.env` với khóa ngẫu nhiên và **in mật khẩu admin ban đầu**, chạy dịch vụ `saleflow-crm` bằng systemd, cấu hình Nginx và backup hằng ngày vào `/var/backups/saleflow-crm`.

Lệnh vận hành:
```bash
sudo systemctl status saleflow-crm
sudo journalctl -u saleflow-crm -f
sudo nano /opt/saleflow-crm/.env && sudo systemctl restart saleflow-crm
```
Cập nhật phiên bản mới: `cd crm && sudo bash deploy/update.sh` (tự `git pull`, sao lưu, cài lại; dữ liệu, `.env` và HTTPS được giữ nguyên).

## Bật AI
Đặt `ANTHROPIC_API_KEY` trong `.env` (lấy key tại console.anthropic.com), rồi khởi động lại. Mặc định dùng model `claude-opus-5-5`; có thể đổi qua `AI_MODEL`.

## Kết nối Zalo OA & Messenger
Yêu cầu: CRM chạy trên **HTTPS** với tên miền public (Zalo/Meta chỉ gọi webhook HTTPS). Đặt `PUBLIC_URL=https://crm.congty.vn` trong `.env`.

Vào menu **Kênh kết nối** (tài khoản admin), làm theo hướng dẫn hiển thị trên từng thẻ:
- **Zalo OA** – tại developers.zalo.me: tạo ứng dụng, liên kết OA, lấy *App ID*, *App Secret Key*, *OA Secret Key*; dán Webhook URL `https://<tên-miền>/api/webhooks/zalo`, bật sự kiện `user_send_text`, `user_send_image`, `follow`, `oa_send_text`; lấy *Access token* + *Refresh token* bằng API Explorer. CRM tự gia hạn token khi hết hạn.
- **Messenger** – tại developers.facebook.com: tạo App Business, thêm Messenger; đặt *Verify Token* trong CRM trước, sau đó cấu hình Callback URL `https://<tên-miền>/api/webhooks/messenger`, đăng ký `messages`, `message_echoes`, `feed`; dán *Page Access Token* và *App Secret*. Lưu ý Messenger chỉ cho trả lời trong 24 giờ kể từ tin nhắn cuối của khách.

Để quản lý bài viết & bình luận, Page Access Token cần thêm `pages_read_engagement`, `pages_read_user_content`, `pages_manage_engagement`, `pages_manage_metadata` (chi tiết trong HUONG_DAN_CAI_DAT.md, mục 10b).

Bấm **Kiểm tra kết nối** để xác nhận token hoạt động. Mọi webhook đều được xác thực chữ ký (Zalo: `X-ZEvent-Signature`, Meta: `X-Hub-Signature-256`).

## Thu lead từ website
Đặt `PUBLIC_LEAD_KEY` trong `.env`, rồi từ form website gửi:
```bash
curl -X POST https://crm.congty.vn/api/public/leads \
  -H "Content-Type: application/json" -H "X-API-Key: <PUBLIC_LEAD_KEY>" \
  -d '{"name":"Nguyễn Văn A","phone":"0900000000","need":"Cần tư vấn","source":"Website"}'
```
Gọi API này từ backend của website, đừng để lộ key trong JavaScript phía trình duyệt.

## Chạy khi phát triển
```bash
python3 -m venv .venv && . .venv/bin/activate
pip install -r requirements.txt
uvicorn app.main:app --reload
```
Tài liệu API: http://localhost:8000/docs. Tài khoản mặc định khi không có `.env`: `admin@example.com` / `admin123` — đổi ngay.

## Cấu trúc
```
app/        FastAPI backend (db.py models, main.py API, channels.py Zalo/Messenger, fbposts.py bài viết & bình luận Fanpage, ai.py Claude, auth.py JWT)
static/     Giao diện web (HTML/CSS/JS thuần, không cần build)
deploy/     install.sh, update.sh, systemd unit, nginx.conf, backup.sh
```
