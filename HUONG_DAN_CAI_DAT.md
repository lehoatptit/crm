# Hướng dẫn cài OMINI-CRM lên VPS Linux

## 0. Chuẩn bị
- VPS chạy **Ubuntu 22.04 / 24.04** hoặc **Debian 12**, tối thiểu 1 CPU, 1 GB RAM, 10 GB ổ đĩa.
- Quyền `root` (hoặc user có `sudo`) và địa chỉ IP của VPS.
- Một **tên miền** (vd `crm.congty.vn`). Vào trang quản lý DNS, tạo bản ghi **A**: `crm` → `IP-VPS`. Đợi 5–30 phút để có hiệu lực (kiểm tra: `ping crm.congty.vn` ra đúng IP).
- Nên dùng VPS mới, chưa chạy website khác (script sẽ thay cấu hình Nginx mặc định).

## 1. Đăng nhập VPS
```bash
ssh root@IP-VPS
```

## 2. Tải mã nguồn từ GitHub
```bash
apt-get update && apt-get install -y git
git clone https://github.com/lehoatptit/crm.git /root/crm && cd /root/crm
```
Nếu repo để **Private**, GitHub sẽ hỏi tài khoản: nhập username và một **Personal Access Token** (GitHub → Settings → Developer settings → Personal access tokens) thay cho mật khẩu.

## 3. (Bỏ qua nếu cài mới) Đã cài bản cũ từ file tar.gz?
Dữ liệu và cấu hình nằm ở `/opt/saleflow-crm` nên không mất khi chuyển sang dùng GitHub — chỉ cần clone như bước 2 rồi chạy bước 5.

## 4. Mở tường lửa
```bash
ufw allow OpenSSH && ufw allow 80 && ufw allow 443 && ufw --force enable
```
Nếu nhà cung cấp VPS có tường lửa riêng trên trang quản trị (Security Group), mở thêm cổng 80 và 443 ở đó.

## 5. Chạy script cài đặt
```bash
bash deploy/install.sh crm.congty.vn
```
Script tự cài Python, Nginx, Certbot, tạo dịch vụ `saleflow-crm`, sao lưu hằng ngày.
Cuối quá trình sẽ in dòng **`>>> Mật khẩu admin ban đầu: ...`** — hãy chép lại.

## 6. Bật HTTPS (bắt buộc cho Zalo/Messenger)
```bash
certbot --nginx -d crm.congty.vn
```
Nhập email, đồng ý điều khoản. Chứng chỉ tự gia hạn.

## 7. Cấu hình
```bash
nano /opt/saleflow-crm/.env
```
- `ANTHROPIC_API_KEY=` → có thể bỏ trống: API key Claude nhập trực tiếp trên giao diện ở **Kênh kết nối → Trí tuệ nhân tạo (Claude AI)**.
- `PUBLIC_URL=https://crm.congty.vn` (script đã điền sẵn, kiểm tra lại).
- `PUBLIC_LEAD_KEY=` → đặt một chuỗi bí mật nếu muốn đổ lead từ website.

Lưu (Ctrl+O, Enter, Ctrl+X) rồi khởi động lại:
```bash
systemctl restart saleflow-crm
```

## 8. Đăng nhập lần đầu
Mở `https://crm.congty.vn`, đăng nhập `admin@example.com` + mật khẩu ở bước 5.
1. **Cài đặt** → đổi mật khẩu.
2. **Người dùng** → tạo tài khoản cho nhân viên (vai trò *Nhân viên kinh doanh* để được chia lead tự động). Có thể sửa email admin tại đây.

## 9. Kết nối Zalo OA
Cần: Zalo Official Account đã xác thực, tài khoản Zalo là quản trị viên OA.
1. Vào **developers.zalo.me** → đăng nhập → **Tạo ứng dụng mới**.
2. Trong ứng dụng: **Official Account → Liên kết OA** với OA của bạn.
3. Mục **Thông tin ứng dụng**: chép **ID ứng dụng (App ID)** và **Khóa bí mật (App Secret Key)**.
4. Mục **Webhook**: dán URL `https://crm.congty.vn/api/webhooks/zalo`, chép **OA Secret Key**, bật các sự kiện: *người dùng gửi tin nhắn văn bản / hình ảnh / file / sticker*, *người dùng quan tâm OA*, *OA gửi tin nhắn văn bản*.
5. Vào **API Explorer** của Zalo, chọn loại **OA Access Token**, lấy **Access Token** và **Refresh Token**.
6. Trong CRM: **Kênh kết nối** → thẻ Zalo → điền 5 giá trị trên → **Lưu** → **Kiểm tra kết nối** (phải hiện tên OA).
7. Dùng một tài khoản Zalo khác nhắn tin cho OA → tin xuất hiện trong **Hộp thư**.

## 10. Kết nối Facebook Messenger
Cần: Fanpage, tài khoản Facebook là quản trị viên Page.
1. Trong CRM: **Kênh kết nối** → thẻ Messenger → điền **Verify Token** (tự đặt, vd `saleflow-abc123`) → **Lưu** *(làm bước này trước)*.
2. Vào **developers.facebook.com** → **My Apps → Create App** → loại **Business** → thêm sản phẩm **Messenger**.
3. **App settings → Basic**: chép **App Secret**, dán vào CRM.
4. **Messenger → Settings → Access Tokens**: thêm Page, bấm **Generate token**, dán **Page Access Token** vào CRM → **Lưu**.
5. **Messenger → Settings → Webhooks**: Callback URL `https://crm.congty.vn/api/webhooks/messenger`, Verify Token giống bước 1 → **Verify and save**. Đăng ký (Subscribe) Page với các trường `messages`, `message_echoes`.
6. CRM → **Kiểm tra kết nối** (phải hiện tên Fanpage). Nhắn tin vào Page → tin hiện trong **Hộp thư**.
7. Khi App còn ở chế độ *Development*, chỉ tài khoản có vai trò trong App mới nhắn thử được. Để nhận tin từ khách thật: hoàn tất **App Review** xin quyền `pages_messaging` rồi chuyển App sang *Live*.

## 10b. Bài viết & bình luận Fanpage
CRM hiển thị toàn bộ bài đăng của Page ở menu **Bài viết Fanpage**; mỗi bình luận của khách là một việc cần xử lý.
1. **Page Access Token** phải có thêm quyền `pages_read_engagement`, `pages_read_user_content`, `pages_manage_engagement`, `pages_manage_metadata` (Messenger → Settings → Access Tokens → *Generate token*, tick đủ quyền). Khi App ở chế độ *Live* cần Meta duyệt các quyền này.
2. Trong phần **Webhooks** của App, mục Page: bật thêm trường **`feed`**.
3. Đăng ký Page nhận đủ sự kiện (chạy trên VPS, thay `PAGE_TOKEN`):
   ```bash
   curl -X POST "https://graph.facebook.com/v21.0/me/subscribed_apps?subscribed_fields=messages,message_echoes,feed&access_token=PAGE_TOKEN"
   ```
4. Vào **Bài viết Fanpage** → **Đồng bộ từ Facebook** để lấy các bài đã đăng trước đó. Bài và bình luận mới sau này tự hiện.

Quy trình làm việc:
- **Quản trị / Quản lý / Trưởng nhóm**: giao cả bài viết cho một nhân viên (mọi bình luận mới của bài sẽ tự về người đó), giao từng bình luận, chọn nhiều bình luận để giao, hoặc bấm **Chia đều tự động** cho các nhân viên kinh doanh.
- **Nhân viên**: thấy các bình luận được giao (số đỏ trên menu), bấm **Trả lời** (đăng công khai dưới tên Trang), **Nhắn riêng** (gửi Messenger cho người bình luận, mở hội thoại trong Hộp thư), **Tạo lead**, **Ẩn**, **Đánh dấu xong**. Có nút **Gợi ý** AI khi đã bật AI.
- Tạo tài khoản Trưởng nhóm tại **Người dùng** → vai trò *Trưởng nhóm*.

## 10c. Các kênh khác (WhatsApp, Email, SMS, chat website, chat ứng dụng)
Tất cả cấu hình ở **Kênh kết nối**, mỗi thẻ có hướng dẫn chi tiết và nút **Kiểm tra kết nối**.
- **Chat website**: bật kênh → chép **mã nhúng** dán trước thẻ `</body>` của website. Bấm *Mở trang thử khung chat* để thử ngay.
- **Email**: Gmail/Google Workspace cần bật xác minh 2 bước và tạo *Mật khẩu ứng dụng*. Nên dùng hộp thư riêng cho CSKH (CRM đánh dấu đã đọc các thư nó nhận).
- **WhatsApp**: cần tài khoản WhatsApp Business Platform trên Meta; Callback URL hiển thị trong thẻ cấu hình.
- **SMS**: chọn Twilio, hoặc *Cổng SMS khác* nếu nhà cung cấp của bạn hỗ trợ gọi API qua HTTP.

## 10d. Điều phối tương tác (phân bổ tự động)
**Cách tiếp nhận** (Điều phối tương tác → Cấu hình phân bổ):
- **Nhân viên tự nhận (mặc định)**: tin nhắn mới báo cho *tất cả* nhân viên (chuông + âm thanh + thông báo trình duyệt), hiện nhãn **Chờ tiếp nhận**. Nhân viên phải bấm **Nhận xử lý** mới trả lời được; người khác thấy «*Tên* đang xử lý» và chỉ xem / ghi chú nội bộ. Khi đóng hội thoại, lần sau khách nhắn lại sẽ quay về **Chờ tiếp nhận** cho mọi người. Quản lý / trưởng nhóm có nút **Chuyển cho tôi** hoặc giao cho người khác.
- **Tự động phân bổ (Digital ACD)**: hệ thống tự giao theo các quy tắc bên dưới.

Menu **Điều phối tương tác** (Quản trị / Quản lý / Trưởng nhóm):
1. **Nhóm & nhân viên**: tạo nhóm (vd CSKH, Kinh doanh), gán nhân viên, kỹ năng, số tương tác tối đa cùng lúc; chọn nhóm dự phòng khi quá tải.
2. **Cấu hình phân bổ**: bật/tắt phân bổ tự động, chọn cách chia (Luân phiên / Ít tương tác nhất / Rảnh lâu nhất), SLA phản hồi, tự chuyển người khi quá … phút chưa trả lời.
3. **Giờ làm việc**: ngày, giờ, tin trả lời tự động ngoài giờ.
4. **Quy tắc phân bổ**: vd tin nhắn chứa “bảo hành, hỏng” → nhóm Kỹ thuật, ưu tiên Cao.
5. **Giám sát**: xem nhân viên đang sẵn sàng, tải từng người, hàng đợi, tương tác quá hạn SLA; giao thủ công.

Nhân viên chỉ nhận tương tác tự động khi trạng thái (góc trên bên phải) là **Sẵn sàng**. Mở CRM là tự Sẵn sàng; đóng CRM quá 3 phút sẽ tự Ngoại tuyến. Khi chọn **Bận** phải chọn lý do (nghỉ trưa, đang họp, đào tạo... hoặc tự nhập); lúc bận sẽ không bị chuông báo khách mới.

## 10e. Giám sát nhân viên & phiên hội thoại
Menu **Giám sát nhân viên** (Quản trị / Quản lý / Trưởng nhóm):
- **Trạng thái nhân viên**: số người Sẵn sàng / Bận / Ngoại tuyến, khách đang chờ tiếp nhận; từng nhân viên: trạng thái, lý do bận, bao lâu, đang xử lý khách nào, số phiên và tin gửi hôm nay, phản hồi đầu trung bình, thời gian sẵn sàng / bận trong ngày. Nút đồng hồ xem dòng thời gian trạng thái; **Đặt trạng thái** để đổi hộ (vd nhân viên quên chuyển Ngoại tuyến). Tự cập nhật mỗi 10 giây.
- **Nhật ký phiên hội thoại**: lọc theo nhân viên, kênh, ngày, tìm theo mã phiên / tên khách.

Mỗi lần khách nhắn mới (hoặc nhắn lại sau khi đã đóng) tạo một **phiên** có mã dạng `C12-S3` (hội thoại 12, phiên thứ 3), hiện ở đầu khung chat. Khi khách phàn nàn, lấy mã phiên rồi tra trên máy chủ:
```bash
saleflow-logs -s C12-S3 --summary
```
Log nằm ở `/var/log/saleflow-crm/`, chia theo loại:
```
/var/log/saleflow-crm/
├── chat/
│   ├── conversations.log      phiên hội thoại: mở, nhận, chuyển, tin vào/ra, lỗi gửi, phiếu hỗ trợ, khảo sát, đóng
│   └── agents.log             nhân viên: đăng nhập, đăng xuất, Sẵn sàng / Bận (lý do) / Ngoại tuyến
├── connection/                LOG KẾT NỐI
│   ├── webhook.log            kết nối VÀO: mọi webhook Zalo / Messenger / WhatsApp / SMS (chữ ký sai, mã trả về, thời gian xử lý)
│   └── channel-api.log        kết nối RA: mọi lệnh gọi API Zalo / Facebook / WhatsApp / SMS / SMTP / IMAP / Claude (mã lỗi, độ trễ)
└── service/                   LOG DỊCH VỤ
    ├── service.log            khởi động, tiến trình nền, cảnh báo của ứng dụng
    ├── error.log              chỉ lỗi (kèm traceback) từ mọi thành phần — xem đầu tiên khi có sự cố
    └── access.log             thao tác ghi qua API, lỗi HTTP 4xx/5xx, yêu cầu chậm > 1,5 giây
```
Xoay vòng hằng ngày (hoặc khi > 200 MB), giữ 90 bản, bản cũ nén `.gz` — `saleflow-logs` vẫn đọc được. Hội thoại cũ có từ trước khi cập nhật sẽ có mã phiên từ lần nhắn tiếp theo. File log kiểu cũ (`conversations.log`, `agents.log`, `app.log` ở thư mục gốc) vẫn được `saleflow-logs` đọc kèm.

## 10f. Gửi ảnh / tệp, đóng case & khảo sát hài lòng
- **Gửi ảnh / tệp**: trong ô soạn tin bấm **Đính kèm**, hoặc kéo-thả tệp vào khung chat, hoặc dán ảnh (Ctrl+V). Tối đa 10 tệp mỗi lần, mỗi tệp ≤ 25 MB (đổi bằng `UPLOAD_MAX_MB`); không cho gửi tệp chạy được (.exe, .bat...). Tệp lưu ở `/opt/saleflow-crm/data/uploads` và được sao lưu cùng CSDL.
  - Messenger / WhatsApp: gửi ảnh, video, âm thanh, tệp thật (nền tảng tải tệp từ CRM nên **bắt buộc có HTTPS và `PUBLIC_URL`** trong `.env`).
  - Zalo OA: ảnh JPG/PNG/GIF ≤ 1 MB và tệp PDF/DOC/DOCX ≤ 5 MB gửi trực tiếp; loại khác gửi dưới dạng liên kết tải về.
  - Email: đính kèm thật. SMS: gửi liên kết tải về. Chat website: khách thấy ảnh / tệp ngay và cũng gửi tệp được.
- **Đóng case**: nút **Đóng case** mở phiếu hỗ trợ: phân loại, kết quả (Đã giải quyết / Cần theo dõi / Chuyển bộ phận khác / Chưa giải quyết), ghi chú (bắt buộc). Mỗi case (phiên) có đúng một phiếu, mã `PH-yymmdd-xxxxx`. Xem / sửa phiếu ở khung bên phải (mục *Phiên hội thoại & phiếu hỗ trợ*). Case hệ thống tự đóng cũng có phiếu (kết quả *Tự đóng*).
- **Khảo sát hài lòng**: gửi ngay khi đóng (có thể tắt từng lần). Khách nhắn một số 1–5 (trong 48 giờ), bấm sao trên khung chat website, hoặc mở liên kết khảo sát. Cấu hình nội dung, danh sách phân loại... ở **Điều phối tương tác → Đóng case & khảo sát**.
- **Báo cáo CSKH** (menu bên trái): mọi case trên hệ thống, lọc theo thời gian (hôm nay, 7 ngày, tháng, một ngày, khoảng ngày-giờ cụ thể, một tháng), khung giờ trong ngày (vd 08:00–12:00 để đánh giá ca sáng), kênh, nhân viên, kết quả, phân loại, điểm hài lòng. Có KPI tổng, bảng hiệu suất từng nhân viên, theo kênh, phân bố theo giờ, phân bố điểm hài lòng, xuất Excel. Nhân viên chỉ thấy case của mình.

## 11. Vận hành hằng ngày
| Việc | Lệnh |
|---|---|
| Xem trạng thái | `systemctl status saleflow-crm` |
| Xem log trực tiếp | `journalctl -u saleflow-crm -f` |
| Tra một phiên hội thoại | `saleflow-logs -s C12-S3 --summary` |
| Log một nhân viên trong ngày | `saleflow-logs -a email@congty.vn --date 2026-12-07` |
| Lỗi gửi tin 24 giờ qua | `saleflow-logs --errors --days 1` |
| Lịch sử trạng thái nhân viên | `saleflow-logs --agents -a email@congty.vn` |
| Theo dõi tin nhắn trực tiếp | `saleflow-logs -f` (thêm `-e msg.out` để chỉ xem tin nhân viên gửi) |
| Tra theo mã phiếu hỗ trợ | `saleflow-logs -g PH-261207-00012` |
| Webhook bị từ chối / lỗi (kết nối vào) | `saleflow-logs --webhook --errors` |
| Lỗi gọi API kênh (kết nối ra) | `saleflow-logs --api --errors --days 1` (thêm `--channel zalo`...) |
| Lỗi dịch vụ gần nhất | `saleflow-logs --error-log -n 50` |
| Xem các file log & dung lượng | `saleflow-logs --list` |
| Khởi động lại | `systemctl restart saleflow-crm` |
| Sao lưu ngay | `saleflow-backup` (bản sao lưu ở `/var/backups/saleflow-crm`, giữ 14 bản) |
| Khôi phục SQLite | `systemctl stop saleflow-crm && gunzip -c /var/backups/saleflow-crm/crm-XXXX.db.gz > /opt/saleflow-crm/data/crm.db && chown crm:crm /opt/saleflow-crm/data/crm.db && systemctl start saleflow-crm` |
| Cập nhật phiên bản | `cd /root/crm && bash deploy/update.sh` — tự `git pull`, sao lưu, cài lại; giữ nguyên dữ liệu, `.env` và HTTPS |

Nên tải định kỳ thư mục `/var/backups/saleflow-crm` về máy khác để phòng hỏng VPS.

## 12. Xử lý sự cố
- **Không vào được web**: `systemctl status saleflow-crm nginx`; kiểm tra cổng 80/443 đã mở; tên miền trỏ đúng IP.
- **certbot báo lỗi**: DNS chưa trỏ đúng hoặc cổng 80 bị chặn.
- **Zalo/Messenger không nhận tin**: xem `journalctl -u saleflow-crm -f` khi nhắn thử. Thấy `403` trên `/api/webhooks/...` nghĩa là sai *OA Secret Key / App ID* (Zalo) hoặc *App Secret* (Messenger).
- **Tin nhắn mới không được giao cho ai**: không có nhân viên nào đang *Sẵn sàng*, đang ngoài giờ làm việc, hoặc mọi người đã đủ số tương tác tối đa — xem màn **Điều phối tương tác → Giám sát**. Tương tác vẫn nằm ở *Hàng đợi*, nhân viên có thể bấm *Nhận xử lý*.
- **Email không về CRM**: kiểm tra đã bật kênh Email, đúng máy chủ/cổng IMAP, dùng mật khẩu ứng dụng; xem `journalctl -u saleflow-crm -f`.
- **Bài viết/bình luận không tự hiện**: kiểm tra đã bật trường `feed` và chạy lệnh `subscribed_apps` ở mục 10b; bấm *Đồng bộ từ Facebook* — nếu báo thiếu quyền thì tạo lại Page Access Token với đủ quyền.
- **Gửi tin Messenger lỗi 24 giờ**: khách nhắn quá 24 giờ trước, chờ khách nhắn lại.
- **Giao diện không đổi sau khi cập nhật**: từ bản này CRM tự nạp lại JS/CSS mới; nếu vẫn thấy giao diện cũ, bấm Ctrl+F5 một lần.
- **Khách báo không được trả lời / nhân viên báo gửi lỗi**: lấy mã phiên ở đầu khung chat → `saleflow-logs -s <mã> --summary` để xem ai nhận lúc nào, tin nào gửi lỗi và lý do.
- **Messenger / WhatsApp báo lỗi khi gửi ảnh, tệp**: kiểm tra `PUBLIC_URL=https://ten-mien` trong `/opt/saleflow-crm/.env` và tên miền đã có HTTPS; xem `saleflow-logs --api --errors`.
- **Tải tệp lên báo lỗi 413**: Nginx giới hạn dung lượng — chạy lại `sudo bash deploy/update.sh` (tự nâng lên 30 MB).
- **Tin nhắn mới không hiện ngay, chấm cạnh chuông màu vàng** (thông báo thời gian thực không kết nối được): chạy lại `sudo bash deploy/update.sh` để Nginx có khối `location /api/stream` (tắt đệm). Kiểm tra: `curl -N "https://ten-mien/api/stream?token=..."` phải nhận dòng `event: hello` ngay. Nếu dùng Cloudflare / proxy khác, tắt đệm phản hồi cho đường dẫn `/api/stream`. Khi mất kết nối, CRM vẫn tự cập nhật định kỳ như cũ.
- **Quên mật khẩu admin**:
  ```bash
  cd /opt/saleflow-crm && sudo -u crm .venv/bin/python -c "from app.db import *; from app.auth import hash_password; s=SessionLocal(); u=s.query(User).filter_by(role='admin').first(); u.password_hash=hash_password('MatKhauMoi123'); s.commit(); print(u.email)"
  ```
