# OMINI-CRM

Phần mềm CRM tiếng Việt, tự triển khai trên server Linux, có trợ lý AI.

<p><img src="static/brand/logo-full.svg" alt="OMINI-CRM" width="320"></p>

Bộ nhận diện nằm trong `static/brand/`: `logo.svg` (biểu tượng), `logo-full.svg` (biểu tượng + chữ), `favicon.svg`. Tên dịch vụ / thư mục trên máy chủ (`saleflow-crm`, `/opt/saleflow-crm`, lệnh `saleflow-logs`) giữ nguyên để không ảnh hưởng bản đã cài.

> Kế hoạch chuyển sang .NET (microservice, CSDL, Docker): xem [docs/KIEN_TRUC_DOTNET.md](docs/KIEN_TRUC_DOTNET.md).

## Tính năng
- **Thông báo thời gian thực**: tin nhắn / khách mới, khách vào hàng chờ, nhân viên đổi trạng thái, bình luận Facebook, chat nội bộ... hiện ngay (dưới 1–2 giây) trên menu, chuông, âm báo, Hộp thư, Bảng điều khiển, Giám sát, Điều phối — không cần F5 (Server-Sent Events; chấm xanh cạnh chuông = đang kết nối trực tiếp).
- **Bảng điều khiển** (màn hình đầu tiên sau khi đăng nhập, tự cập nhật 30 giây):
  - *Nhân viên*: trạng thái làm việc & thời gian Sẵn sàng/Bận hôm nay, xếp hạng trong ngày, KPI của tôi (case, đã đóng, phản hồi đầu, đạt SLA, tỷ lệ giải quyết, CSAT — so với hôm qua cùng giờ), khách của tôi kèm đồng hồ chờ & hạn SLA, hàng chờ để nhận xử lý, lưu lượng theo giờ, đánh giá của khách, xu hướng 7 ngày, việc cần làm.
  - *Quản lý*: số nhân viên Sẵn sàng / Bận / Ngoại tuyến, hàng chờ, quá SLA, tải so với năng lực; cảnh báo vận hành (khách quá SLA, không ai trực, nhân viên Bận quá 30 phút, đánh giá 1–2 sao, tin gửi lỗi); bảng hiệu suất từng nhân viên; KPI cả đội; lưu lượng theo giờ & theo kênh; xu hướng 7 ngày; doanh số.
- **Khách tiềm năng**: thu từ mọi kênh (tay, nhập CSV, API từ website, tự tạo khi có người mới liên hệ), trạng thái, **AI chấm điểm 0–100 và gợi ý bước tiếp theo**, chuyển thành khách hàng + cơ hội chỉ bằng 1 click.
- **Khách hàng**: cá nhân và doanh nghiệp, khách VIP, thẻ, nguồn, người phụ trách, **lịch sử tương tác đa kênh** (tin nhắn mọi kênh, bình luận, ghi chú, cuộc gọi, email, cuộc họp), nhập/xuất CSV.
- **Cơ hội bán hàng**: bảng Kanban kéo-thả 5 giai đoạn, tổng giá trị từng cột, lịch sử thay đổi tự động.
- **Công việc**: hạn, ưu tiên, gắn với khách hàng, lead hoặc cơ hội; báo việc quá hạn.
- **Tổng quan**: chỉ số chính, doanh số 6 tháng, cơ hội theo giai đoạn, khách tiềm năng theo nguồn/trạng thái, top nhân viên, hoạt động gần đây.
- **Hộp thư đa kênh (Agent Workspace)** — một màn hình cho mọi kênh:
  - Facebook Messenger, bình luận Facebook, Zalo OA, WhatsApp Business (Cloud API), Email (SMTP + IMAP), SMS (Twilio hoặc cổng SMS bất kỳ qua HTTP), chat trực tiếp trên website (khung chat nhúng), chat trong ứng dụng di động (REST API).
  - Lọc theo Của tôi / Hàng đợi / Chờ phản hồi / Quá hạn SLA / Đã đóng; nhận xử lý, chuyển người, chuyển nhóm, đóng / mở lại; mức ưu tiên, khách VIP, thẻ.
  - Ghi chú nội bộ trong hội thoại, mẫu trả lời nhanh (gõ `/`), AI gợi ý trả lời, lịch sử tương tác đa kênh của khách ngay bên cạnh.
  - Tự nhận diện khách cũ qua số điện thoại / email để gộp lịch sử.
- **Tiếp nhận tương tác kiểu «ai nhận trước xử lý»** (mặc định): mọi nhân viên cùng thấy và được báo tin mới, phải bấm *Nhận xử lý* mới trả lời được, người khác thấy *đang xử lý*; đóng xong khách nhắn lại thì quay về chờ tiếp nhận.
- **Điều phối tương tác (Digital ACD)** — phân bổ tự động không cần tổng đài:
  - Chiến lược: Luân phiên (Round Robin), Ít tương tác nhất (Least Active), Rảnh lâu nhất (Longest Idle).
  - Phân bổ theo kỹ năng, theo nhóm, ưu tiên nhân viên đã hỗ trợ trước đó, ưu tiên khách VIP, theo mức ưu tiên, ưu tiên tương tác sắp quá hạn SLA.
  - Hàng đợi có thứ tự, giới hạn số tương tác đồng thời mỗi nhân viên, chuyển sang nhóm dự phòng khi quá tải, tự phân bổ lại khi nhân viên chậm trả lời hoặc ngoại tuyến.
  - Giờ làm việc (giữ hàng đợi + tin trả lời tự động ngoài giờ), quy tắc phân bổ theo kênh / từ khóa / khách VIP, phân công thủ công, màn hình giám sát trực tiếp.
  - Trạng thái nhân viên: Sẵn sàng / **Bận + lý do** (nghỉ trưa, đang họp, đào tạo...) / Ngoại tuyến (tự ngoại tuyến khi đóng CRM).
- **Bình luận Fanpage trong báo cáo / giám sát / tổng quan**: mọi lượt nhân viên trả lời hoặc đánh dấu xong bình luận Facebook được ghi nhận (`social.fb_comments.replied_by/replied_at`) và tính bằng **một bộ đếm chung** (`CommentStats`) cho: Bảng điều khiển (thẻ "Bình luận Fanpage", cột Bình luận trong hiệu suất nhân viên, cảnh báo quá hạn), Giám sát (số đã xử lý / đang chờ / quá hạn từng nhân viên) và Báo cáo CSKH → tab **Bình luận Facebook** (theo nhân viên, ngày, giờ, bài viết, chi tiết từng bình luận, xuất CSV). Trả lời riêng qua Messenger tính vào tin nhân viên đã gửi.
- **Nhiều Page Facebook**: Cài đặt Fanpage → *Thêm Page*: dán một mã người dùng dài hạn để thêm cùng lúc mọi Page bạn quản lý (hoặc mã Trang cho từng Page). Mỗi Page có mã riêng (bảng `social.fb_pages`, mã không bao giờ trả ra API); bài viết, bình luận, hội thoại Messenger, bài đăng và chiến dịch đều gắn `page_id`. Webhook / đồng bộ / trả lời / đăng bài luôn dùng đúng mã của Page đó. Thanh chọn Page ở Tổng quan, Bài viết, Chiến dịch, Bình luận; Page mặc định dùng khi không chọn. Cấu hình một Page cũ ở Kênh kết nối được tự chuyển vào danh sách.
- **Đăng một nội dung lên nhiều Page**: ở Tạo bài viết tick nhiều Page → hệ thống tạo mỗi Page một bài riêng (chung `group_id`) và đăng / hẹn giờ / gửi duyệt cho từng Page; Page nào lỗi chỉ báo lỗi và thử lại riêng, các Page khác không bị ảnh hưởng. **Lọc theo Page** ở Bảng điều khiển (thẻ bình luận), Giám sát, Báo cáo CSKH (tab Bình luận Facebook và tab Case — lọc theo hội thoại Messenger của Page), dùng chung một lựa chọn Page trên toàn Fanpage.
- **Đồng bộ Facebook mỗi 10 giây**: dịch vụ nền hỏi Facebook mỗi 10 giây cho từng Page đang bật: bài viết mới / sửa nội dung, bình luận mới, **cảm xúc (thích, tim...) của bình luận gần đây** và **tin nhắn Messenger mới** (bù khi webhook chưa bật / bị lỡ; trùng với webhook được loại bằng mã tin). Dịch vụ thời gian thực đẩy thay đổi tới trình duyệt trong ~1 giây, các màn Bình luận tự làm mới mỗi 10 giây. Cảm xúc khách thả vào **tin nhắn Messenger** Meta chỉ gửi qua webhook (không có API hỏi lại) → cần bật trường `message_reactions` của webhook; hệ thống tự đăng ký khi thêm Page.
- **Màn xử lý bình luận Fanpage (Bình luận cần xử lý)**: bố cục 3 phần — danh sách bình luận (tìm kiếm, sắp xếp, gom theo bài, đếm chờ / quá 15 phút / chưa giao, giao việc hàng loạt), khung xử lý với cả chuỗi trả lời và ô trả lời mở sẵn (chọn xong tự sang bình luận kế tiếp), cột bài viết (ảnh, nội dung, số bình luận chờ, mở trên Facebook) và hồ sơ khách (số bình luận, đã xử lý, lịch sử bình luận trước đó, khách tiềm năng). Phím ↑ ↓ để chuyển nhanh; tự làm mới mỗi 10 giây mà không làm mất nội dung đang soạn.
- **Bối cảnh để tư vấn (màn Bình luận cần xử lý)**: thẻ *Bối cảnh để tư vấn* có 4 bộ lọc — *Khách này* (mọi hội thoại trước đây của khách, kèm trả lời của Trang và người khác), *Mới nhất*, *Nhiều tương tác* (nhiều cảm xúc và trả lời nhất) và *Cả bài* (toàn bộ bình luận của bài) — cùng ô lọc nhanh theo nội dung; bấm một chuỗi để mở và trả lời ngay. Tên bài viết được làm nổi bật ở thẻ bài và trên từng chuỗi.
- **Giao diện co giãn theo zoom / độ rộng cửa sổ**: đã kiểm tra tự động 32 màn hình ở độ rộng 360–2560 px (tương đương zoom 50%–500% trên màn Full HD) và chiều cao thấp: không có thành phần nào chồng lấn hay làm trang tràn ngang. Thanh công cụ, hàng chip, tab tự xuống dòng khi hẹp; màn Bình luận hiện trạng thái *Đã trả lời / Chờ trả lời* cho từng tin và bộ lọc theo trạng thái.
- **Chat nội bộ như Messenger**: gửi ảnh, video, tệp (nút đính kèm, kéo thả hoặc Ctrl+V), sticker (cùng bộ sticker với trả lời bình luận), emoji; **thả cảm xúc** 👍 ❤️ 😆 😮 😢 😡 vào từng tin (mỗi người một cảm xúc cho mỗi tin, thả lại đúng loại để gỡ; rê chuột vào tin để thấy ai đã thả) và cập nhật tức thời cho mọi người trong phòng.
- **Bảng điều khiển bản trình bày mới**: thẻ KPI tô màu theo từng chỉ số kèm đường xu hướng 7 ngày, tiêu đề thẻ có vạch màu, biểu đồ cột dùng gradient (lưu lượng theo giờ có đánh dấu giờ cao điểm, bình luận mới = cam, đã xử lý = xanh lá), bảng nhân viên có nhãn trạng thái, thanh tải gradient; đẹp ở cả giao diện sáng và tối.
- **Tải lên bằng kéo thả / Ctrl+V**: kéo ảnh, GIF, video từ máy tính thả thẳng vào khung soạn bài Fanpage, từng bài trong chiến dịch, ô trả lời bình luận, khung chat (nhân viên và khách), trang nhập CSV / Telesale; ảnh vừa Ctrl+C ở ngoài (hoặc ảnh chụp màn hình) bấm Ctrl+V là tải lên luôn. Có khung báo "Thả vào đây" và ô chờ khi đang tải.
- **Một nguồn số liệu cho mọi kênh**: Giám sát và Bảng điều khiển dùng chung `SessionStats` (case), `ChannelStats` (tin nhắn chat/email tách khỏi cuộc gọi; cuộc gọi, kết nối, thời gian đàm thoại) và `CommentStats` (bình luận Fanpage). Trả lời bình luận / nhắn riêng từ bình luận được ghi vào dòng thời gian khách tiềm năng.
- **Giám sát nhân viên** (quản lý / trưởng nhóm): ai đang sẵn sàng, ai bận và vì sao, bận bao lâu, đang xử lý khách nào, số phiên & tin đã gửi hôm nay, thời gian phản hồi đầu, dòng thời gian trạng thái; đặt trạng thái hộ nhân viên.
- **Phiên hội thoại & nhật ký hệ thống**: mỗi lần khách nhắn mới / nhắn lại là một phiên (case) có mã (vd `C12-S3`) hiện trong CRM; mọi sự kiện ghi ra file log trên máy chủ, chia thư mục hội thoại / kết nối / dịch vụ, tra bằng lệnh `saleflow-logs`.
- **Gửi ảnh / tệp** (văn bản: txt, csv, json, log... và nhị phân: ảnh, PDF, Word, Excel, zip, âm thanh, video — tối đa 25 MB): nút *Đính kèm*, kéo-thả hoặc dán ảnh vào ô soạn tin; tệp khách gửi đến được lưu lại trên máy chủ (không mất khi link của Facebook/Zalo hết hạn); xem nhanh tệp văn bản ngay trong CRM. Khách trên website cũng gửi được tệp.
- **Phiếu hỗ trợ khi đóng case**: nhân viên chọn phân loại, kết quả xử lý và ghi chú; mỗi case có đúng **một** phiếu với mã riêng (vd `PH-261206-00012`, ràng buộc duy nhất trong CSDL); xem / sửa phiếu từ hội thoại.
- **Khảo sát mức độ hài lòng (CSAT 1–5 sao)**: gửi tự động khi đóng case; khách trả lời bằng một con số, bấm sao trên khung chat website hoặc mở liên kết khảo sát; điểm và góp ý lưu vào CSDL.
- **Báo cáo CSKH**: danh sách mọi case trên hệ thống, lọc theo kênh, nhân viên, một ngày / khoảng ngày-giờ cụ thể / tháng, khung giờ trong ngày, kết quả, phân loại, điểm hài lòng; chỉ số KPI (thời gian chờ nhận, phản hồi đầu, tỷ lệ đạt SLA, thời gian xử lý, tỷ lệ giải quyết, CSAT...) theo từng nhân viên và kênh; xuất Excel (CSV).
- **Chat nội bộ**: kênh chung, kênh nhóm, nhắn riêng giữa nhân viên.
- **Bình luận Facebook**: bài đăng của Page tự hiện trong CRM; bình luận mới tự giao cho nhân viên đang sẵn sàng, hoặc quản lý/trưởng nhóm phân bổ theo bài / từng bình luận / chia đều; trả lời công khai, nhắn riêng qua Messenger, ẩn, tạo khách tiềm năng.
- **Trợ lý AI** (Claude): tóm tắt khách hàng/cơ hội, soạn email, hỏi đáp về số liệu kinh doanh.
- **Giao diện sáng / tối / theo hệ thống** (Cài đặt → Giao diện, hoặc nút mặt trăng trên thanh trên cùng), nền hiệu ứng hiện đại.
- **Phân quyền**: Quản trị / Quản lý / Trưởng nhóm (xem tất cả, điều phối) / Nhân viên (xem dữ liệu mình phụ trách và hàng đợi chung).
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
Quản trị viên vào **Kênh kết nối → Trí tuệ nhân tạo (Claude AI)**, dán API key (tạo tại platform.claude.com), chọn mô hình (Opus 5.5 / Sonnet 5.5 / Haiku 5.5), bấm **Lưu** và **Kiểm tra kết nối** — áp dụng ngay, không cần khởi động lại. Vẫn hỗ trợ đặt `ANTHROPIC_API_KEY` / `AI_MODEL` trong `.env` (khóa nhập trên giao diện được ưu tiên).

## Kết nối các kênh
Yêu cầu: CRM chạy trên **HTTPS** với tên miền public (Zalo/Meta chỉ gọi webhook HTTPS). Đặt `PUBLIC_URL=https://crm.congty.vn` trong `.env`.

Vào menu **Kênh kết nối** (tài khoản admin), làm theo hướng dẫn hiển thị trên từng thẻ:
- **Zalo OA** – tại developers.zalo.me: tạo ứng dụng, liên kết OA, lấy *App ID*, *App Secret Key*, *OA Secret Key*; dán Webhook URL `https://<tên-miền>/api/webhooks/zalo`, bật sự kiện `user_send_text`, `user_send_image`, `follow`, `oa_send_text`; lấy *Access token* + *Refresh token* bằng API Explorer. CRM tự gia hạn token khi hết hạn.
- **Messenger** – tại developers.facebook.com: tạo App Business, thêm Messenger; đặt *Verify Token* trong CRM trước, sau đó cấu hình Callback URL `https://<tên-miền>/api/webhooks/messenger`, đăng ký `messages`, `message_echoes`, `feed`; dán *Page Access Token* và *App Secret*. Lưu ý Messenger chỉ cho trả lời trong 24 giờ kể từ tin nhắn cuối của khách.

Để quản lý bài viết & bình luận, Page Access Token cần thêm `pages_read_engagement`, `pages_read_user_content`, `pages_manage_engagement`, `pages_manage_metadata` (chi tiết trong HUONG_DAN_CAI_DAT.md, mục 10b).

- **WhatsApp Business** – trong cùng ứng dụng Meta, thêm sản phẩm WhatsApp; dán *Phone number ID*, *Access token* (nên dùng System User token); Callback URL `https://<tên-miền>/api/webhooks/whatsapp`, đăng ký trường `messages`.
- **Email** – nhập máy chủ SMTP (gửi) và IMAP (nhận; CRM kiểm tra thư mới mỗi phút). Gmail: dùng *Mật khẩu ứng dụng*.
- **SMS** – Twilio (Messaging webhook `https://<tên-miền>/api/webhooks/sms`) hoặc cổng SMS bất kỳ: CRM gửi `POST {to, text, from}` tới API của nhà cung cấp, nhà cung cấp chuyển tin đến vào địa chỉ có khóa hiển thị trong CRM.
- **Chat website** – bật và dán mã nhúng `<script src="https://<tên-miền>/widget.js" data-key="..." async></script>` vào website.
- **Chat ứng dụng** – bật, tạo khóa ứng dụng; tài liệu API hiển thị ngay trong thẻ cấu hình.

Bấm **Kiểm tra kết nối** để xác nhận token hoạt động. Mọi webhook đều được xác thực chữ ký (Zalo: `X-ZEvent-Signature`, Meta: `X-Hub-Signature-256`).

## Thu lead từ website
Đặt `PUBLIC_LEAD_KEY` trong `.env`, rồi từ form website gửi:
```bash
curl -X POST https://crm.congty.vn/api/public/leads \
  -H "Content-Type: application/json" -H "X-API-Key: <PUBLIC_LEAD_KEY>" \
  -d '{"name":"Nguyễn Văn A","phone":"0900000000","need":"Cần tư vấn","source":"Website"}'
```
Gọi API này từ backend của website, đừng để lộ key trong JavaScript phía trình duyệt.

## Nhật ký (log) trên máy chủ
Thư mục `/var/log/saleflow-crm` (đổi bằng `LOG_DIR` trong `.env`), xoay vòng hằng ngày (hoặc khi > 200 MB), giữ 90 bản, nén gzip:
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

```bash
saleflow-logs -s C12-S3 --summary        # toàn bộ diễn biến + tóm tắt một phiên
saleflow-logs -a sale01@congty.vn --date 2026-12-07
saleflow-logs --errors --days 1          # lỗi gửi tin, bị chặn... 24 giờ qua
saleflow-logs --agents -a sale01         # lịch sử trạng thái nhân viên
saleflow-logs --webhook --errors         # webhook bị từ chối / xử lý lỗi
saleflow-logs --api --channel zalo --days 1   # các lệnh gọi API Zalo trong 24 giờ
saleflow-logs --error-log -n 50          # 50 lỗi dịch vụ gần nhất
saleflow-logs --list                     # các file log và dung lượng
saleflow-logs -f                         # theo dõi trực tiếp
```
`LOG_MESSAGE_TEXT=short|full|off` quyết định có ghi nội dung tin nhắn vào log (mặc định 200 ký tự đầu).

## Chạy khi phát triển
```bash
python3 -m venv .venv && . .venv/bin/activate
pip install -r requirements.txt
uvicorn app.main:app --reload
```
Tài liệu API: http://localhost:8000/docs. Tài khoản mặc định khi không có `.env`: `admin@example.com` / `admin123` — đổi ngay.

## Cấu trúc
```
app/        FastAPI backend (db.py models, main.py API, channels.py các kênh, routing.py điều phối, omni.py API đa kênh, fbposts.py bình luận Facebook, ai.py Claude, auth.py JWT)
static/     Giao diện web (HTML/CSS/JS thuần, không cần build); widget.js = khung chat nhúng website
deploy/     install.sh, update.sh, systemd unit, nginx.conf, backup.sh
```
