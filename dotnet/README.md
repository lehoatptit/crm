# OMINI-CRM — bản .NET (Docker)

CRM + chăm sóc khách hàng đa kênh (Zalo OA, Facebook Messenger & Fanpage, WhatsApp, SMS, Email, khung chat website) viết lại bằng **.NET 10**, chia **microservice**, chạy bằng **Docker Compose**. Giao diện và API giống hệt bản Python: người dùng không thấy khác biệt, có thể nhập nguyên dữ liệu bản cũ.

- Kiến trúc, danh sách service, **bảng CSDL theo từng tính năng**: [docs/KIEN_TRUC.md](docs/KIEN_TRUC.md)
- Thư mục này độc lập với bản Python ở thư mục gốc; chỉ cần thư mục `dotnet/` để triển khai.

## 1. Yêu cầu máy chủ

- Linux 64-bit (Ubuntu 22.04/24.04, Debian 12…), tối thiểu 2 vCPU / 4 GB RAM / 40 GB SSD.
- Docker Engine 24+ và Docker Compose v2 (`docker compose version`):
  ```bash
  curl -fsSL https://get.docker.com | sh
  ```
- Nginx + certbot (HTTPS) — bắt buộc nếu dùng webhook Zalo / Facebook / WhatsApp (các nền tảng chỉ gọi HTTPS).

## 2. Cài đặt

```bash
git clone https://github.com/lehoatptit/crm.git /opt/omini-crm
cd /opt/omini-crm/dotnet
cp .env.example .env
nano .env          # sửa PUBLIC_URL, ADMIN_EMAIL; các ô mật khẩu để trống sẽ được tự sinh
./deploy/install.sh
```

`install.sh` sẽ: sinh `POSTGRES_PASSWORD`, `SECRET_KEY`, `ADMIN_PASSWORD` còn trống (in mật khẩu admin ra màn hình) → tạo `data/uploads`, `data/logs`, `data/import` → build 9 ảnh Docker → chạy toàn bộ → cài logrotate. Lần đầu build mất khoảng 5–10 phút.

Kiểm tra:

```bash
docker compose ps
```

```bash
curl -s http://127.0.0.1:8080/api/health
```

### Nginx + HTTPS

```bash
sudo cp deploy/nginx-omini.conf /etc/nginx/sites-available/omini-crm
sudo sed -i 's/DOMAIN_HERE/crm.ten-mien.vn/' /etc/nginx/sites-available/omini-crm
sudo ln -s /etc/nginx/sites-available/omini-crm /etc/nginx/sites-enabled/
sudo nginx -t && sudo systemctl reload nginx
sudo certbot --nginx -d crm.ten-mien.vn
```

Mở `https://crm.ten-mien.vn`, đăng nhập bằng `ADMIN_EMAIL` / mật khẩu admin, rồi vào **Kênh kết nối** để nối Zalo, Facebook, WhatsApp, SMS, Email (giao diện hiển thị sẵn URL webhook để dán vào trang quản trị của từng nền tảng).

Không dùng Nginx (chỉ thử nghiệm): đặt `HTTP_BIND=0.0.0.0` trong `.env` rồi `docker compose up -d`.

## 3. Chuyển từ bản Python đang chạy

1. Sao lưu bản cũ (`deploy/backup.sh` của bản Python).
2. Trong `dotnet/.env`:
   - `SECRET_KEY=` **giá trị cũ** trong `.env` bản Python → người dùng không phải đăng nhập lại, khung chat website và link tệp cũ vẫn chạy.
   - Nguồn dữ liệu:
     - SQLite: `cp /opt/saleflow-crm/data/crm.db data/import/` và `IMPORT_FROM=sqlite:////import/crm.db`
     - PostgreSQL: `IMPORT_FROM=postgresql://user:matkhau@172.17.0.1:5432/crm` (CSDL cũ phải cho phép kết nối từ mạng Docker)
3. Chép ảnh / tệp: `cp -a /opt/saleflow-crm/data/uploads/. data/uploads/ && chown -R 1654:1654 data/uploads`
4. Dừng bản Python (`systemctl stop saleflow-crm`), chạy `./deploy/install.sh` (hoặc `docker compose up -d --build`).
5. Xem kết quả nhập: `docker compose logs migrator` — in số dòng đã chép cho từng bảng.
6. Đổi Nginx sang `deploy/nginx-omini.conf` (cổng 8080 thay 8000). URL webhook giữ nguyên nên không phải cấu hình lại Zalo / Facebook / WhatsApp.
7. Sau khi nhập xong, xóa `IMPORT_FROM` khỏi `.env` (để trống). Migrator không bao giờ nhập đè lên CSDL đã có dữ liệu trừ khi `IMPORT_FORCE=1`.

## 4. Vận hành hằng ngày

| Việc | Lệnh (chạy trong `/opt/omini-crm/dotnet`) |
|---|---|
| Trạng thái | `docker compose ps` |
| Cập nhật mã mới | `./deploy/update.sh` (sao lưu → `git pull` → build → chạy lại; schema tự nâng cấp) |
| Sao lưu | `./deploy/backup.sh` → `backups/db-*.dump` + `backups/uploads-*.tar.gz`, giữ 14 bản |
| Sao lưu tự động 2h sáng | `crontab -e` → `0 2 * * * cd /opt/omini-crm/dotnet && ./deploy/backup.sh >> backups/backup.log 2>&1` |
| Khôi phục | `./deploy/restore.sh backups/db-....dump backups/uploads-....tar.gz` |
| Khởi động lại 1 service | `docker compose restart omnichannel` |
| Dừng / chạy toàn bộ | `docker compose down` / `docker compose up -d` (dữ liệu giữ trong volume `pgdata` và `data/`) |
| Vào CSDL | `docker compose exec postgres psql -U omini omini` |
| Mở rộng | `docker compose up -d --scale omnichannel=2 --scale channels=2` rồi `docker compose restart gateway` |

Nên đưa cả thư mục `backups/` ra máy khác (rsync / object storage) — sao lưu nằm cùng máy chủ không chống được hỏng ổ đĩa.

## 5. Log & tra lỗi

Log file trên máy chủ (giống bản Python, mỗi sự kiện một dòng, giờ Việt Nam), trong `data/logs/`:

| File | Nội dung |
|---|---|
| `chat/conversations.log` | Tin vào / ra, mở / nhận / chuyển / đóng case (mã `C12-S3`), phiếu (`PH-…`), khảo sát |
| `chat/agents.log` | Đăng nhập, Sẵn sàng / Bận / Ngoại tuyến, nhận chat |
| `connection/webhook.log` | Webhook nhận từ Zalo, Facebook, WhatsApp, SMS (chữ ký, xử lý xong / lỗi) |
| `connection/channel-api.log` | Gọi API ra ngoài (gửi tin, làm mới token Zalo, IMAP/SMTP, Claude) và thời gian phản hồi |
| `service/service.log`, `service/error.log`, `service/access.log` | Khởi động, lỗi, truy cập API |

```bash
grep 'session=C12-S3' data/logs/chat/conversations.log
```

```bash
tail -f data/logs/service/error.log
```

```bash
docker compose logs -f --tail 100 channels
```

Mỗi dòng có `svc=` cho biết service ghi. Nội dung tin nhắn trong log: `LOG_MESSAGE_TEXT=short|full|off`.

## 5b. Nơi lưu dữ liệu trên máy chủ

| Dữ liệu | Biến `.env` | Mặc định | Ghi chú |
|---|---|---|---|
| Ảnh / tệp đính kèm | `UPLOAD_PATH` | `./data/uploads` | cấu trúc bên dưới |
| Nhật ký (log) | `LOG_PATH` | `./data/logs` | xem mục 5 |
| Tệp nhập dữ liệu cũ | `IMPORT_DIR` | `./data/import` | |
| Sao lưu | `BACKUP_DIR` | `./backups` | `./deploy/backup.sh` |
| CSDL PostgreSQL | — | volume Docker `pgdata` | sao lưu bằng `./deploy/backup.sh` |

Cấu trúc `UPLOAD_PATH` (tự tạo, ngày theo giờ Việt Nam):

```
uploads/
├── customer/<kênh>/YYYY/MM/DD/   tệp KHÁCH gửi: zalo, messenger, whatsapp, email, web (khung chat), app...
├── agent/<kênh>/YYYY/MM/DD/      tệp NHÂN VIÊN gửi trong hội thoại kênh đó
├── agent/other/YYYY/MM/DD/       tệp nhân viên tải lên ở chỗ khác
├── facebook/comments/YYYY/MM/DD/ bản sao ảnh / sticker / GIF khách bình luận Fanpage (link ảnh Facebook hết hạn sau vài ngày)
└── facebook/replies/YYYY/MM/DD/  ảnh / GIF / video Trang trả lời bình luận
```

Tên tệp là mã ngẫu nhiên (không đoán được đường dẫn); tên gốc, người gửi, hội thoại lưu ở bảng `files.uploads`. Bản cập nhật tự chuyển tệp kiểu cũ (`uploads/YYYY/MM/`) sang cấu trúc này.

**Khuyến nghị**: để dữ liệu ngoài thư mục mã nguồn (vd `/srv/omini`, có thể là một ổ đĩa riêng) — `git pull` không bao giờ đụng tới, sao lưu / mở rộng ổ đĩa độc lập:

```bash
./deploy/storage.sh move /srv/omini    # dừng ~1 phút, chép uploads/logs/import/backups, sửa .env, chạy lại
./deploy/storage.sh                    # đường dẫn đang dùng, dung lượng từng loại, ổ đĩa còn trống
./deploy/storage.sh usage              # dung lượng theo nguồn / kênh / tháng
./deploy/storage.sh check              # đối chiếu CSDL ↔ ổ đĩa: tệp mất, tệp thừa (chỉ báo cáo)
```

## 6. Cấu hình `.env` chính

| Biến | Ý nghĩa |
|---|---|
| `POSTGRES_PASSWORD`, `SECRET_KEY` | Bắt buộc. `SECRET_KEY` ký token đăng nhập, token chat web, link tệp — đổi là mọi người phải đăng nhập lại |
| `PUBLIC_URL` | Địa chỉ HTTPS công khai (link webhook, khảo sát, tệp gửi qua Zalo / Messenger) |
| `ADMIN_EMAIL`, `ADMIN_PASSWORD` | Tài khoản admin tạo khi CSDL chưa có người dùng |
| `HTTP_BIND`, `HTTP_PORT` | Nơi gateway lắng nghe (mặc định `127.0.0.1:8080`) |
| `UPLOAD_PATH`, `LOG_PATH`, `IMPORT_DIR`, `UPLOAD_MAX_MB` | Thư mục dữ liệu, giới hạn tệp tải lên |
| `IMPORT_FROM`, `IMPORT_FORCE` | Nhập dữ liệu bản Python |
| `TOKEN_HOURS` | Thời hạn phiên đăng nhập |
| `PUBLIC_LEAD_KEY` | Khóa cho form website gửi khách tiềm năng (`POST /api/public/leads`, header `X-Api-Key`) |
| `ANTHROPIC_API_KEY`, `AI_MODEL` | Trợ lý AI (cũng nhập được trong giao diện) |
| `DB_POOL_SIZE`, `PG_MAX_CONNECTIONS` | Số kết nối CSDL |
| `RECORDING_PATH` | Thư mục ghi âm của Asterisk gắn vào service telephony (chỉ đọc), vd `/var/spool/asterisk/monitor` |
| `AMI_LOG_EVENTS` | `1` = ghi toàn bộ sự kiện AMI vào `logs/connection/ami.log` để dò lỗi |
| `ORG_NAME`, `ORG_EMAIL`, `ORG_PHONE`, `ORG_ADDRESS` | Thông tin doanh nghiệp hiện trên trang công khai `/privacy` (chính sách quyền riêng tư) và `/data-deletion` (hướng dẫn xóa dữ liệu) — dán 2 link này vào Meta / Zalo khi đăng ký ứng dụng |
| `TAG` | Nhãn phiên bản ảnh Docker (`omini-crm/<service>:TAG`) |

## 6b. Bình luận Fanpage: cảm xúc, Thích, sticker, ảnh / GIF / video

- **Cảm xúc** (👍 ❤️ 🥰 😆 😮 😢 😡) của khách trên từng bình luận hiện góc bong bóng, rê chuột xem số theo loại. Lấy từ Facebook khi mở bài viết (tối đa 45 giây/lần), khi đồng bộ, và khi webhook `feed` báo có cảm xúc mới.
- **Thích dưới tên Trang**: nút *Thích / Đã thích* trên bình luận của khách và trả lời của Trang. Graph API của Meta **chỉ cho Trang thả Thích**, không thả được tim hay cảm xúc khác qua API.
- **Trả lời** có thêm: biểu tượng cảm xúc, **sticker** (bấm là gửi ngay), **ảnh / ảnh động GIF** (tải lên từ máy). Ảnh được Facebook tải từ `PUBLIC_URL`, nên `PUBLIC_URL` phải là địa chỉ HTTPS truy cập được từ Internet.
- **Video**: Graph API không cho Trang đính kèm video vào bình luận, nên video được gửi dạng **liên kết xem video** (Facebook hiện thẻ xem trước); trong CRM vẫn phát trực tiếp.
- Sticker Facebook gốc không gửi được qua API — CRM dùng bộ sticker ảnh riêng (`wwwroot/stickers`, đồ họa [Twemoji](https://github.com/jdecked/twemoji), giấy phép CC-BY 4.0).
- **Tự cập nhật**: khi màn *Bình luận Facebook* đang mở, CRM lấy bài & bình luận mới mỗi **10 giây** (chỉ gọi lại bài có bình luận mới — dựa vào `updated_time` — để không vượt giới hạn gọi API của Facebook; bị Facebook báo giới hạn thì tự nghỉ 5 phút); chạy nền mỗi 1 phút kể cả khi không ai mở. Webhook `feed` vẫn là đường nhanh nhất (tức thì).
- **Bài đăng video / reels** hiện nút ▶ và phát ngay trong CRM; link phát lấy mới từ Facebook mỗi lần xem (link video của Facebook có hạn).
- Quyền Page Access Token cần: `pages_read_engagement`, `pages_read_user_content`, `pages_manage_engagement`.

## 6c. Quản lý Fanpage (nhóm menu «Fanpage Facebook»)

| Mục | Chức năng |
|---|---|
| **Tổng quan Fanpage** | người theo dõi, lượt tiếp cận, tương tác, bình luận chờ, thời gian trả lời TB, bài nổi bật, giờ đăng hiệu quả (số liệu Facebook, lưu đệm 5 phút) |
| **Bài viết & lịch đăng** | bài soạn trong CRM theo trạng thái (đã đăng · đã lên lịch · chờ duyệt · nháp · lỗi), lịch tháng, kéo thả đổi ngày hẹn, Đăng ngay / Hủy hẹn / Duyệt / Từ chối / Thử lại |
| **Tạo bài viết** | soạn + xem trước kiểu Facebook (máy tính / điện thoại): ảnh & album (≤ 10), video, liên kết, chỉ chữ; emoji, hashtag, mẫu, **AI viết / viết lại**; đăng ngay · hẹn giờ (2 phút – 75 ngày, gợi ý giờ vàng) · gửi duyệt; bình luận đầu tiên của Trang; nhân viên phụ trách bình luận; tự lưu nháp 20 giây |
| **Bình luận cần xử lý** | trả lời, Thích, sticker, ảnh / GIF / video, cảm xúc (mục 6b) |
| **Mẫu bài viết** | lưu bài hay dùng theo nhóm, có 4 mẫu dựng sẵn |
| **Cài đặt Fanpage** | trạng thái kết nối & quyền của mã Trang, nhân viên / bình luận đầu mặc định, giờ vàng, bắt buộc duyệt bài, **tự trả lời bình luận theo từ khóa** |

**Chiến dịch đăng bài** (menu *Chiến dịch đăng bài*): gom cả chuỗi bài cho một mục tiêu (nhận diện · bán hàng · tương tác · tuyển dụng · sự kiện).
1. *Tạo chiến dịch* 3 bước: **Thông tin** (tên, mục tiêu, mô tả, thời gian, hashtag, nhân viên phụ trách bình luận, bình luận đầu tiên) → **Lịch đăng** (chọn thứ trong tuần, tối đa 3 khung giờ mỗi ngày, chủ đề xoay vòng — hệ thống xếp sẵn tối đa 100 bài) → **Soạn nội dung & xem lại** (sửa ngày giờ từng bài, bỏ bài, nhập nội dung hoặc bấm **✨ AI soạn nội dung** cho các bài còn trống).
2. Bài được tạo dạng **nháp đã có giờ hẹn**; ảnh / video thêm ở từng bài (*Soạn / Sửa*). Bấm **Lên lịch các bài đã soạn** (hoặc tick ngay lúc tạo) để các bài đủ nội dung chuyển sang *Đã lên lịch* — CRM tự đăng đúng giờ. Nhân viên cần duyệt thì bài vào *Chờ duyệt*.
3. Hashtag chiến dịch **tự gắn cuối mỗi bài** khi đăng (nếu bài chưa có). Trang chi tiết có tiến độ, tổng cảm xúc / bình luận / chia sẻ của cả chiến dịch (lấy từ Facebook), dòng thời gian các bài và nút *Thêm bài*, *Kết thúc* (có thể hủy hẹn các bài chưa đăng), *Xóa* (chỉ khi chưa đăng bài nào).

Cách hoạt động: bài hẹn giờ do **CRM tự đăng** (service `channels` kiểm tra mỗi 20 giây), không phụ thuộc lịch của Facebook; ảnh / video được Facebook tải từ `PUBLIC_URL` nên phải là HTTPS truy cập được từ Internet. Tệp tải lên nằm ở `uploads/facebook/posts/`. Video giới hạn theo `UPLOAD_MAX_MB` (mặc định 25 MB — tăng trong `.env` nếu đăng video dài; Nginx cũng cần `client_max_body_size` tương ứng). Bài đã đăng lên Facebook không xóa / sửa từ CRM.

Quyền mã Trang: **`pages_manage_posts`** (đăng bài), `pages_manage_engagement`, `pages_read_engagement`, `pages_read_user_content`, **`read_insights`** (Tổng quan đầy đủ). Thiếu quyền nào, mục *Cài đặt Fanpage* báo rõ.

## 7. Kênh gọi điện (Asterisk / FreePBX)

Tính năng: popup thông tin khách khi máy lẻ đổ chuông, click-to-call (bấm số ở mọi nơi), softphone trên trình duyệt (WebRTC), lịch sử + nghe/tải ghi âm, báo cáo cuộc gọi. Mỗi cuộc gọi kết thúc thành một tin trong **Hộp thư đa kênh** (kênh «Cuộc gọi») — gọi nhỡ vào hàng chờ để gọi lại như các kênh chat.

**Bước 1 — tài khoản AMI trên tổng đài** (FreePBX: *Settings → Asterisk Manager Users*, hoặc `/etc/asterisk/manager_custom.conf`):

```ini
[omini]
secret = MatKhauManh
deny = 0.0.0.0/0.0.0.0
permit = <IP máy chủ CRM>/255.255.255.255
read = system,call,agent,user,dialplan,cdr,reporting
write = system,call,originate,reporting
```

```bash
asterisk -rx "manager reload"
```

Mở cổng TCP 5038 của tổng đài **chỉ cho IP máy chủ CRM**. Tổng đài cài cùng máy chủ với CRM: điền địa chỉ `host.docker.internal` và thêm `permit` cho dải mạng Docker (vd `172.16.0.0/255.240.0.0`).

**Bước 2 — trong CRM**: *Cuộc gọi → Cấu hình tổng đài*: nhập địa chỉ/tài khoản AMI, bật kênh, bấm *Kiểm tra kết nối*; gán máy lẻ cho từng nhân viên.

**Bước 3 — ghi âm**: bật *Call Recording* trên FreePBX. Cùng máy chủ: đặt `RECORDING_PATH=/var/spool/asterisk/monitor` trong `.env` rồi `docker compose up -d telephony`. Khác máy: gắn thư mục qua NFS/sshfs, hoặc khai báo *Địa chỉ tải ghi âm (HTTP)*.

**Bước 4 — softphone trình duyệt (tùy chọn)**: trên FreePBX bật WebRTC cho máy lẻ (PJSIP transport `wss`, DTLS-SRTP, ICE, AVPF), cổng 8089 phải có chứng chỉ HTTPS hợp lệ; trong CRM nhập *Địa chỉ WebSocket* (vd `wss://pbx.congty.vn:8089/ws`) và mật khẩu SIP của máy lẻ. Website CRM phải chạy HTTPS để trình duyệt cho dùng micro. Không bật softphone thì click-to-call gọi qua điện thoại bàn: máy lẻ đổ chuông trước, nhấc máy mới nối với khách.

Tra lỗi: `tail -f data/logs/connection/ami.log` (kết nối / từng cuộc gọi), `docker compose logs -f telephony`.

## 8. Telesale (gọi ra theo chiến dịch)

Menu **Telesale** hiện với quản lý / trưởng nhóm và nhân viên thuộc chiến dịch đang chạy. Cần kênh gọi điện (mục 7) để bấm gọi từ CRM.

1. **Chiến dịch gọi** → *Tạo chiến dịch* mở trình tạo 5 bước:
   - **Thông tin**: tên, mục tiêu, ngày bắt đầu/kết thúc, giờ được gọi, có gọi Chủ nhật không. Mã chiến dịch (vd. `CD2612-0001`) tự sinh.
   - **Danh sách khách hàng**: kéo thả tệp **Excel (.xlsx)** hoặc **CSV** (hoặc dán từ Excel), có nút *Tải tệp mẫu CSV*. Hệ thống tự ghép cột (Mã KH/CIF, Họ tên, SĐT chính, SĐT phụ, Email, Nhân viên phụ trách, Ghi chú, Nguồn); mọi cột khác (sản phẩm, hạn mức, ngày đáo hạn...) giữ nguyên tên và hiện cho nhân viên khi gọi. Kiểm tra ngay: số sai/thiếu, trùng trong tệp, danh sách không gọi, đã có hồ sơ CRM, đang ở chiến dịch khác — tải được danh sách dòng lỗi.
   - **Phân bổ**: *Chia đều* · *Theo số lượng từng người* · *Theo cột «Nhân viên phụ trách» trong tệp* (email hoặc tên) · *Kho chung* (nhân viên tự nhận). Xem trước số data mỗi người.
   - **Quy tắc & kịch bản**: gọi lại khi không nghe máy (sau N phút, tối đa N lần), tự thu hồi data chưa gọi sau N ngày, giới hạn data mới/người/ngày, kịch bản (mỗi bước cách nhau một dòng trống).
   - **Xem lại & kích hoạt**: *Kích hoạt chiến dịch* (nhân viên gọi được ngay) hoặc *Lưu bản nháp*.
2. **Kho data & phân bổ**: nhập thêm danh sách vào chiến dịch có sẵn (cùng bước ghép cột / kiểm tra / phân bổ), *Lấy từ CRM*, *Chia đều*, *Thu hồi*, thao tác hàng loạt, **Danh sách không gọi**.
3. **Gọi tiếp** (nhân viên): hệ thống chọn số theo thứ tự *hẹn đã đến giờ → gọi lại tự động → data của tôi → kho chung*. Bấm **Gọi** (máy lẻ đổ chuông / softphone), đọc kịch bản, chọn **kết quả** (phím 1–8), hẹn giờ gọi lại, ghi chú, **Lưu & sang số kế tiếp** (Ctrl + Enter). Có thể bật *Tự gọi số kế tiếp* (đếm ngược 5 giây).
4. Kết quả *Quan tâm / Hẹn gọi lại / Chốt đơn* tự tạo **khách tiềm năng** (nếu chưa có) và ghi hoạt động vào hồ sơ CRM; *Không gọi lại nữa* đưa số vào danh sách không gọi cho mọi chiến dịch.
5. **Lịch gọi lại**: các cuộc hẹn quá giờ / hôm nay / sắp tới (quản lý xem được cả đội), *Gọi ngay* hoặc *Đổi giờ*. Số trên menu *Gọi tiếp* = cuộc gọi lại đã đến giờ của bạn.

6. **Báo cáo telesale** (quản lý xem cả đội, nhân viên xem của mình), lọc theo kỳ (hôm nay / 7 ngày / 30 ngày / tháng / tùy chọn), chiến dịch, nhóm, nhân viên; mọi chỉ số so với kỳ trước:
   - **Tổng quan**: cuộc gọi, khách đã liên hệ, tỷ lệ nghe máy (contact rate), tỷ lệ chốt (conversion), chốt đơn, doanh số, thời lượng TB (AHT), cuộc gọi/nhân viên/ngày; xu hướng theo ngày, phễu chuyển đổi, cơ cấu kết quả, bản đồ tỷ lệ nghe máy theo giờ × thứ.
   - **Theo chiến dịch**: độ phủ data (penetration), tỷ lệ hoàn tất (list exhaustion), hiệu quả, doanh số, hẹn quá giờ.
   - **Theo nhân viên**: bảng xếp hạng, thời gian làm việc, tỷ lệ sử dụng (thời gian đàm thoại / thời gian làm việc), cuộc/giờ, data đang giữ.
   - **Nguồn data & sản phẩm**: chất lượng từng nguồn (sai số, không gọi lại, chốt/khách), doanh số theo sản phẩm.
   - **Chất lượng gọi & lịch hẹn**: hiệu quả theo lần gọi (gợi ý số lần gọi tối đa), tỷ lệ gọi lại đúng giờ hẹn (±15 phút), trễ, bỏ lỡ.
   - **Chi tiết cuộc gọi** (call detail record): lọc theo kết quả, tìm khách, nghe ghi âm, **xuất CSV** (mở bằng Excel).
   Khi chọn kết quả *Chốt đơn*, nhân viên nhập **sản phẩm** và **doanh số** để tính báo cáo.

Dữ liệu nằm ở schema `sales`: `campaigns`, `contacts`, `attempts` (mỗi lần gọi một dòng — có sẵn `day_vn`, `hour_vn`, `attempt_no`, `connected`, `amount` để lọc nhanh), `daily_stats` (tổng hợp ngày × chiến dịch × nhân viên, cập nhật cùng giao dịch khi lưu kết quả — báo cáo tổng hợp đọc bảng này, không quét lịch sử gọi), `dnc`. API `/api/telesale/*` thuộc service `telephony`.

## 9. Dữ liệu mẫu (xem thử dashboard)

```bash
./deploy/demo.sh load     # sao lưu, xóa bộ mẫu cũ rồi tạo mới — thời gian tính lùi từ hôm nay
./deploy/demo.sh clear    # xóa toàn bộ dữ liệu mẫu, dữ liệu thật giữ nguyên
```

Tạo 6 nhân viên mẫu (mật khẩu `Demo@123`), 45 khách hàng, 70 khách tiềm năng, 55 cơ hội trong 6 tháng, công việc, hoạt động, khoảng 130 hội thoại đa kênh 14 ngày (case, phiếu hỗ trợ, khảo sát CSAT, vài khách đang chờ) và khoảng 250 cuộc gọi 30 ngày. Dữ liệu mẫu được nhận diện bằng email `@demo.omini.vn`, mã hội thoại / cuộc gọi bắt đầu bằng `demo-` và nhóm có chữ `(mẫu)` — lệnh `clear` chỉ xóa đúng những dữ liệu này. Số liệu "hôm nay" chỉ đúng trong ngày nạp; chạy lại `load` để làm mới.

## 10. Phát triển

```bash
dotnet build OminiCrm.sln
```

Thêm migration khi đổi thực thể (cần `dotnet tool install -g dotnet-ef`):

```bash
dotnet ef migrations add TenMigration -p src/Tools/Omini.Migrator -s src/Tools/Omini.Migrator
```

Cấu trúc:

```
dotnet/
├── Dockerfile                 # một Dockerfile cho mọi service (build-arg PROJECT)
├── docker-compose.yml         # postgres, redis, migrator, 7 service, gateway
├── .env.example
├── deploy/                    # install / update / backup / restore, nginx, logrotate
├── docs/KIEN_TRUC.md
└── src/
    ├── Gateway/Omini.Gateway          # YARP + giao diện web (wwwroot)
    ├── Services/Identity|Crm|Omnichannel|Channels|Files|Reporting|Realtime
    ├── Shared/Omini.Shared            # dữ liệu, xác thực, JSON, log, tệp, AI
    ├── Shared/Omini.Conversations     # lõi đa kênh: nhận/gửi tin, case, điều phối, khảo sát
    └── Tools/Omini.Migrator           # migration EF Core, nhập dữ liệu bản Python, tạo admin
```
