# OMINI-CRM (.NET) — Kiến trúc thực tế, cơ sở dữ liệu & vận hành

> Bản .NET 10 đã viết xong, chạy được bằng `docker compose`. Tài liệu này mô tả **đúng mã nguồn trong thư mục `dotnet/`**.
> Bản thiết kế ban đầu (`docs/KIEN_TRUC_DOTNET.md` ở thư mục gốc) có thêm RabbitMQ, MinIO, Loki…; mục 5 bên dưới giải thích phần nào được giữ, phần nào để giai đoạn sau và vì sao.

## 1. Tổng quan

- **.NET 10 LTS**, ASP.NET Core Minimal API, EF Core 10 + Npgsql, PostgreSQL 17, Redis 7 (tùy chọn, chỉ để báo realtime nhanh hơn), YARP làm API Gateway.
- **Giao diện web giữ nguyên** (`index.html`, `app.js`, `omni.js`, `home.js`, `style.css`, `widget.js`…) — đặt trong `src/Gateway/Omini.Gateway/wwwroot`.
- **Hợp đồng API giữ nguyên** với bản Python: cùng đường dẫn `/api/...`, JSON `snake_case`, lỗi dạng `{"detail": "..."}`. Đã đối chiếu tự động: mọi API đọc cho 3 vai trò (admin / quản lý / nhân viên) trả kết quả giống hệt; 65 bước ghi dữ liệu (tạo, sửa, nhận, chuyển, đóng case, phiếu, khảo sát…) cho kết quả tương đương.
- **Dùng chung `SECRET_KEY`** với bản Python → token đăng nhập, token khung chat web, chữ ký link tệp vẫn hợp lệ khi chuyển.

```
               Internet (HTTPS)
                     │
             Nginx (TLS, 30 MB, /api/stream không đệm)
                     │ 127.0.0.1:8080
          ┌──────────▼───────────┐
          │  gateway (YARP)      │  giao diện web, /survey/{token}, /api/health, định tuyến /api/*
          └─┬──┬──┬──┬──┬──┬──┬──┬──┘
            │  │  │  │  │  │  │  └─ telephony /api/calls  ──AMI 5038──► Asterisk / FreePBX
            │  │  │  │  │  │  └─ realtime     /api/stream (SSE)
            │  │  │  │  │  └──── reporting    /api/reports, /api/home
            │  │  │  │  └─────── files        /api/uploads, /files/{token}/{tên}
            │  │  │  └────────── channels     /api/webhooks/*, /api/livechat/*, /api/survey/*  + worker nền
            │  │  └───────────── omnichannel  hội thoại, case, phiếu, hàng chờ, Fanpage, giám sát, cấu hình kênh
            │  └──────────────── crm          khách hàng, khách tiềm năng, cơ hội, công việc, dashboard, AI CRM
            └─────────────────── identity     đăng nhập, người dùng, nhóm
                     │
      PostgreSQL 17 (1 CSDL, 7 schema)   ·   Redis (kênh omini:poke)   ·   ./data/uploads   ·   ./data/logs
      migrator: chạy 1 lần mỗi lần khởi động — tạo/nâng cấp schema, nhập dữ liệu bản Python, tạo admin đầu tiên
```

## 2. Danh sách service

| Container | Project | Đường dẫn phụ trách | Ghi chú vận hành |
|---|---|---|---|
| **gateway** | `src/Gateway/Omini.Gateway` | `/`, `/index.html`, tệp tĩnh, `/survey/{token}`, `/api/health`, chuyển tiếp mọi `/api/*`, `/files/*` | Cổng duy nhất mở ra ngoài (mặc định `127.0.0.1:8080`). Tự gắn `?v=<hash>` cho JS/CSS để trình duyệt luôn lấy bản mới. |
| **identity** | `src/Services/Identity/Omini.Identity` | `/api/auth/*`, `/api/users`, `/api/teams` | Đăng nhập (JWT HS256, `TOKEN_HOURS`), đổi mật khẩu, người dùng, nhóm. |
| **crm** | `src/Services/Crm/Omini.Crm` | `/api/customers`, `/api/leads`, `/api/deals`, `/api/tasks`, `/api/activities`, `/api/dashboard`, `/api/export/*`, `/api/import/*`, `/api/public/leads`, `/api/ai/score-lead`, `/api/ai/email`, `/api/ai/summary`, `/api/ai/ask` | CRUD có phân quyền theo người phụ trách, xuất/nhập CSV, form web gửi khách tiềm năng (`PUBLIC_LEAD_KEY`). |
| **omnichannel** | `src/Services/Omnichannel/Omini.Omnichannel` | `/api/conversations`, `/api/tickets`, `/api/channels`, `/api/fb`, `/api/me`, `/api/monitor`, `/api/routing`, `/api/quick-replies`, `/api/internal`, `/api/history`, `/api/email`, `/api/ai/reply` | Hội thoại, nhận/chuyển/đóng case, phiếu, khảo sát, điều phối (ACD), trạng thái nhân viên, giám sát, Fanpage, chat nội bộ, cấu hình kênh. |
| **channels** | `src/Services/Channels/Omini.Channels` | `/api/webhooks/*` (Messenger, Zalo, WhatsApp, SMS), `/api/livechat/*`, `/api/survey/{token}` | Nhận webhook (kiểm chữ ký), khung chat website, khảo sát công khai. **Worker nền** (mỗi 20 giây): SLA, tự chuyển khi nhân viên ngoại tuyến, tự đóng case, làm mới token Zalo, đọc email IMAP (mỗi 60 giây). |
| **files** | `src/Services/Files/Omini.Files` | `/api/uploads`, `/files/{token}/{tên}` | Lưu tệp vào `./data/uploads`; tải có hỗ trợ Range, chặn chạy mã (CSP sandbox, nosniff). |
| **reporting** | `src/Services/Reporting/Omini.Reporting` | `/api/reports/cases`, `/api/reports/cases.csv`, `/api/home` | Báo cáo CSKH theo case (KPI, SLA, CSAT, theo kênh / nhân viên / giờ), bảng điều khiển trang chủ. Chỉ đọc. |
| **realtime** | `src/Services/Realtime/Omini.Realtime` | `/api/stream` | Server-Sent Events: tin mới, hàng chờ, phân công, trạng thái nhân viên, chat nội bộ, bình luận Fanpage, khảo sát. |
| **telephony** | `src/Services/Telephony/Omini.Telephony` | `/api/calls/*`, `/api/telesale/*` | Kênh gọi điện (Asterisk / FreePBX). **Worker nền** giữ 1 kết nối AMI (chỉ 1 bản chạy nhờ khóa PostgreSQL `pg_advisory_lock`), dựng trạng thái từng cuộc gọi theo `Linkedid` từ sự kiện Newchannel / DialBegin / DialEnd / BridgeEnter / Hangup / VarSet(MIXMONITOR_FILENAME); kết thúc cuộc gọi → ghi tin vào hội thoại kênh `call` (đi qua hàng chờ / case / SLA như các kênh khác), hoạt động của khách. API: popup (`/live`), click-to-call (`Originate`), lịch sử, ghi âm (đọc thư mục `/recordings` hoặc tải HTTP, hỗ trợ Range), báo cáo, cấu hình tổng đài & máy lẻ. Trạng thái kết nối: khóa `pbx_status`; log `connection/ami.log`. |
| **migrator** | `src/Tools/Omini.Migrator` | — | Chạy xong thì dừng; các service khác chỉ khởi động khi migrator thành công. |
| postgres | `postgres:17-alpine` | — | Volume `pgdata`. |
| redis | `redis:7-alpine` | — | Không lưu dữ liệu; nếu Redis dừng, realtime vẫn chạy (tự kiểm tra thay đổi mỗi giây). |

Thư viện dùng chung:

- `src/Shared/Omini.Shared` — thực thể & `AppDb` (EF Core), xác thực JWT, JSON snake_case, kiểm tra dữ liệu, log file, lưu tệp, gọi Claude, các tiện ích chung (`AddOmini()` / `UseOmini()`).
- `src/Shared/Omini.Conversations` — lõi đa kênh dùng chung cho `omnichannel` và `channels`: nhận tin vào, mở/đóng phiên (case), điều phối, gửi tin ra từng nền tảng (Zalo, Messenger, WhatsApp, SMS, Email), khảo sát.

## 3. Cơ sở dữ liệu theo từng tính năng

Một CSDL PostgreSQL, **mỗi nhóm nghiệp vụ một schema** (sau này tách CSDL riêng cho từng service chỉ cần đổi chuỗi kết nối). Tên bảng/cột `snake_case`, giống bản Python để chuyển dữ liệu 1-1. Thời gian lưu UTC; giao diện, log và báo cáo hiển thị giờ Việt Nam. Lịch sử migration: `system.__ef_migrations`.

### 3.1 `identity` — Người dùng, nhóm & trạng thái nhân viên (service: identity; omnichannel ghi trạng thái)

| Bảng | Dùng cho tính năng | Cột chính | Chỉ mục |
|---|---|---|---|
| `teams` | Nhóm / bộ phận CSKH, chuyển tràn sang nhóm khác | `id`, `name`, `description`, `overflow_team_id`, `overflow_minutes`, `created_at` | |
| `users` | Tài khoản, vai trò (admin/manager/sales), nhận chat, kỹ năng, số chat tối đa, **trạng thái Sẵn sàng / Bận / Ngoại tuyến** | `id`, `email`, `name`, `password_hash`, `role`, `active`, `team_id`, `accept_chats`, `skills`, `max_chats`, `presence`, `presence_reason`, `presence_since`, `presence_at`, `last_assigned_at`, `last_reply_at` | UNIQUE(`email`) |
| `presence_logs` | Giám sát nhân viên: dòng thời gian Sẵn sàng / Bận (lý do) / Ngoại tuyến | `id`, `user_id`, `status`, `reason`, `source`, `started_at`, `ended_at` | `user_id`, `started_at`, `ended_at` |

### 3.2 `crm` — Khách hàng & bán hàng (service: crm)

| Bảng | Dùng cho tính năng | Cột chính | Chỉ mục |
|---|---|---|---|
| `customers` | Khách hàng (cá nhân / công ty), VIP, thẻ | `id`, `name`, `kind`, `phone`, `email`, `company`, `address`, `source`, `tags`, `note`, `vip`, `owner_id`, `created_at` | `name`, `phone`, `owner_id` |
| `leads` | Khách tiềm năng, điểm AI, chuyển thành khách hàng | `id`, `name`, `phone`, `email`, `company`, `source`, `need`, `status`, `score`, `ai_reason`, `owner_id`, `created_at` | `name`, `phone`, `owner_id` |
| `deals` | Cơ hội bán hàng theo giai đoạn | `id`, `title`, `customer_id`, `value`, `stage`, `close_date`, `note`, `owner_id`, `created_at`, `updated_at` | `customer_id`, `owner_id` |
| `tasks` | Công việc, hạn xử lý | `id`, `title`, `due_date`, `priority`, `done`, `related_type`, `related_id`, `owner_id`, `created_at` | |
| `activities` | Dòng thời gian: ghi chú, cuộc gọi, email, thay đổi trạng thái/giai đoạn | `id`, `kind`, `content`, `related_type`, `related_id`, `user_id`, `created_at` | `related_type`, `related_id` |

### 3.3 `omni` — Đa kênh: hội thoại, case, phiếu, khảo sát, điều phối (service: omnichannel, channels; reporting chỉ đọc)

| Bảng | Dùng cho tính năng | Cột chính | Chỉ mục |
|---|---|---|---|
| `conversations` | Hộp thư đa kênh: một khách trên một kênh; hàng chờ, SLA, VIP, người xử lý | `id`, `channel`, `external_user_id`, `name`, `avatar`, `contact`, `subject`, `customer_id`, `lead_id`, `owner_id`, `last_owner_id`, `skip_agent_id`, `status`, `priority`, `vip`, `team_id`, `skill`, `tags`, `assigned_at`, `waiting_since`, `sla_due_at`, `first_response_at`, `after_hours_replied_at`, `last_text`, `last_message_at`, `unread`, `session_id`, `created_at` | UNIQUE(`channel`,`external_user_id`), `status`, `owner_id`, `last_message_at`, `waiting_since`, `customer_id`, `lead_id`, `session_id` |
| `messages` | Tin nhắn vào / ra / ghi chú nội bộ, tệp đính kèm, trạng thái gửi | `id`, `conversation_id`, `session_id`, `direction`, `text`, `attachments` (JSON), `external_id`, `sender_user_id`, `status`, `error`, `created_at` | `conversation_id`, `session_id`, `external_id`, `created_at` |
| `conversation_sessions` | **Case / phiên hỗ trợ** (mã `C12-S3`): từ lúc khách nhắn đến khi đóng — nguồn của báo cáo CSKH | `id`, `conversation_id`, `seq`, `code`, `channel`, `opened_at`, `opened_by`, `agent_id`, `claimed_at`, `first_response_at`, `closed_at`, `closed_by_id`, `close_reason`, `msgs_in`, `msgs_out`, `transfers` | `code`, `conversation_id`, `agent_id`, `opened_at`, `closed_at` |
| `case_tickets` | **Phiếu hỗ trợ** khi đóng case (mã `PH-yymmdd-xxxxx`), 1 phiếu / case | `id`, `code`, `session_id`, `conversation_id`, `channel`, `agent_id`, `category`, `result`, `note`, `created_by`, `created_at`, `updated_by`, `updated_at` | UNIQUE(`code`), UNIQUE(`session_id`), `agent_id`, `channel`, `created_at` |
| `surveys` | **Khảo sát hài lòng (CSAT)**, 1 khảo sát / case | `id`, `token`, `session_id`, `conversation_id`, `channel`, `agent_id`, `sent_at`, `send_status`, `send_error`, `score`, `comment`, `answered_at`, `answered_via` | UNIQUE(`token`), UNIQUE(`session_id`), `agent_id`, `sent_at`, `answered_at` |
| `routing_rules` | Quy tắc điều phối theo kênh / từ khóa / VIP → nhóm, kỹ năng, ưu tiên | `id`, `name`, `position`, `active`, `channel`, `keywords`, `vip_only`, `team_id`, `skill`, `priority` | |
| `quick_replies` | Mẫu trả lời nhanh (`/chao`), riêng hoặc dùng chung | `id`, `shortcut`, `title`, `content`, `owner_id`, `created_at` | `shortcut` |
| `internal_messages` | Chat nội bộ (phòng chung / nhóm / 1-1), có thể gắn hội thoại khách | `id`, `room`, `user_id`, `text`, `conversation_id`, `created_at` | `room` |
| `internal_reads` | Vị trí đã đọc chat nội bộ của từng người | `user_id`, `room`, `last_id` | PK(`user_id`,`room`) |

### 3.4 `social` — Fanpage Facebook (service: omnichannel)

| Bảng | Dùng cho tính năng | Cột chính | Chỉ mục |
|---|---|---|---|
| `fb_posts` | Bài viết Fanpage, người phụ trách bài | `id`, `fb_id`, `message`, `picture`, `permalink`, `created_time`, `owner_id`, `created_at` | UNIQUE(`fb_id`), `created_time` |
| `fb_comments` | Bình luận, phân công, trả lời, ẩn, tạo khách tiềm năng | `id`, `fb_id`, `post_id`, `parent_fb_id`, `from_id`, `from_name`, `message`, `attachment`, `created_time`, `is_page`, `status`, `assignee_id`, `replied_by`, `replied_at`, `lead_id`, `created_at` | UNIQUE(`fb_id`), `post_id`, `parent_fb_id`, `status`, `assignee_id`, `created_time` |

### 3.5 `files` — Ảnh & tệp (service: files; omnichannel, channels ghi khi nhận/gửi tệp)

| Bảng | Dùng cho tính năng | Cột chính | Chỉ mục |
|---|---|---|---|
| `uploads` | Tệp nhân viên gửi / khách gửi / tải từ nền tảng về; nội dung nằm ở `./data/uploads` | `id`, `token`, `name`, `mime`, `kind`, `size`, `path`, `source`, `uploaded_by`, `conversation_id`, `created_at` | UNIQUE(`token`) |

### 3.6 `system` — Cấu hình (mọi service đọc; admin sửa qua giao diện)

| Bảng | Dùng cho tính năng | Nhóm khóa |
|---|---|---|
| `settings` (`key`, `value`) | Cấu hình hệ thống dạng khóa–giá trị | **Kênh**: token / secret Zalo, Messenger, WhatsApp, SMS, SMTP/IMAP, khóa khung chat web · **Điều phối**: `routing_enabled`, `routing_mode` (claim/auto), `routing_strategy` (round_robin/least_active/longest_idle), `routing_require_online`, `routing_vip`, `routing_skills`, `sla_minutes`, `sla_vip_minutes`, `reassign_minutes`, `reassign_offline`, `presence_timeout`, `auto_close_hours` · **Giờ làm việc**: `bh_enabled`, `bh_days`, `bh_start`, `bh_end`, `bh_message`, `bh_offhours_route` · **Khảo sát & phiếu**: `survey_enabled`, `survey_hours`, `survey_on_auto_close`, `survey_text`, `survey_thanks`, `ticket_categories`, `ticket_note_required` · **AI**: khóa API, mô hình |
| `__ef_migrations` | Lịch sử nâng cấp schema (EF Core) | — |

**Tổng: 28 bảng nghiệp vụ** trong 8 schema (identity 3 · crm 5 · omni 9 · social 2 · files 1 · voice 2 · sales 5 · system 1).

### 3.6c `sales` — Telesale (service: telephony)

| Bảng | Nội dung |
|---|---|
| `campaigns` | Chiến dịch gọi ra: trạng thái, thời gian, nhân viên (`members`), khung giờ gọi, quy tắc gọi lại (`max_attempts`, `retry_minutes`), tự thu hồi (`reclaim_days`), giới hạn nhận/ngày, kịch bản |
| `contacts` | Data gọi của chiến dịch (duy nhất theo `campaign_id + phone_tail`): người giữ, trạng thái `new/retry/callback/done/dnc`, lần gọi, giờ gọi lại, khóa đang mở trên màn Gọi tiếp, nối `lead_id`/`customer_id` |
| `attempts` | Kết quả từng lần gọi: nối `voice.calls` qua `call_id`, thời lượng, `attempt_no`, `connected`, `amount`/`product` (khi chốt), `day_vn`/`hour_vn` (giờ Việt Nam, tính sẵn để lọc). Chỉ mục: `(day_vn, campaign_id)`, `(campaign_id, day_vn)`, `(agent_id, day_vn)`, `contact_id`, `callback_at` (lọc phần NOT NULL) |
| `daily_stats` | Tổng hợp **ngày × chiến dịch × nhân viên** (khóa chính 3 cột): số cuộc, nghe máy, lần gọi đầu, đếm từng kết quả, thời gian đàm thoại, doanh số. Cập nhật bằng một lệnh `INSERT … ON CONFLICT DO UPDATE` trong cùng giao dịch lưu kết quả → báo cáo tổng hợp đọc vài trăm dòng thay vì quét `attempts` |
| `dnc` | Danh sách không gọi (theo 9 số cuối) |

### 3.6b `voice` — Kênh gọi điện (service: telephony)

| Bảng | Dùng cho tính năng | Cột chính | Ràng buộc / chỉ mục |
|---|---|---|---|
| `calls` | Mỗi cuộc gọi qua tổng đài: popup, lịch sử, ghi âm, báo cáo | `id`, `linkedid`, `direction` (in/out/internal), `state` (dialing/ringing/talking/ended), `result` (answered/missed/noanswer/busy/failed), `phone`, `caller_name`, `did`, `extension`, `agent_id`, `ringing_exts`, `queue`, `started_at`, `answered_at`, `ended_at`, `ring_sec`, `talk_sec`, `recording`, `hangup_cause`, `conversation_id`, `customer_id`, `lead_id`, `created_by`, `note`, `updated_at` | UNIQUE(`linkedid`); chỉ mục `started_at`, `phone`, `agent_id`, `state`, `conversation_id`, `updated_at` |
| `extensions` | Máy lẻ của nhân viên + mật khẩu SIP cho softphone trình duyệt | `user_id` (khóa chính), `extension`, `sip_password`, `webrtc`, `created_at` | UNIQUE(`extension`) |

Cấu hình tổng đài nằm trong `system.settings`, khóa `pbx_*` (`pbx_enabled`, `pbx_ami_host/port/user/secret`, `pbx_context`, `pbx_originate_channel`, `pbx_dial_prefix`, `pbx_ext_maxlen`, `pbx_wss_url`, `pbx_sip_domain`, `pbx_ice`, `pbx_recording_url/user/pass`, `pbx_popup`, `pbx_status`).

### 3.7 Ai đọc / ghi bảng nào

| Schema | Service sở hữu (ghi chính) | Service khác ghi | Chỉ đọc |
|---|---|---|---|
| identity | identity | omnichannel (trạng thái, presence_logs), channels worker (tự ngoại tuyến) | tất cả (tên nhân viên, quyền) |
| crm | crm | omnichannel / channels (tạo khách tiềm năng từ hội thoại, bình luận) | reporting, omnichannel |
| omni | omnichannel, channels | telephony (hội thoại kênh `call`) | reporting, realtime, crm (hội thoại liên quan) |
| social | omnichannel | channels (webhook bình luận) | realtime |
| files | files | omnichannel, channels | — |
| voice | telephony | — | realtime |
| system | omnichannel (`/api/channels`, `/api/routing`) | migrator, telephony (`pbx_*`) | tất cả |

## 4. Nhập dữ liệu từ bản Python

`migrator` tự nhập khi đặt `IMPORT_FROM` trong `.env` và CSDL mới **còn trống** (đặt `IMPORT_FORCE=1` để ghi đè):

- SQLite: chép `crm.db` vào `./data/import/` → `IMPORT_FROM=sqlite:////import/crm.db`
- PostgreSQL: `IMPORT_FROM=postgresql://user:pass@host:5432/crm` (bảng ở schema `public`)

Mọi bảng được chép 1-1 (giữ nguyên `id`), sau đó đặt lại bộ đếm tự tăng. Trạng thái nhân viên “away” cũ đổi thành “busy”. Ảnh/tệp: chép thư mục `data/uploads` cũ sang `UPLOAD_PATH` (giữ nguyên tên tệp, link cũ vẫn mở được vì cùng `SECRET_KEY`).

## 5. Lựa chọn thiết kế để vận hành gọn

| Chủ đề | Bản đang chạy | Lý do | Khi nào nâng cấp |
|---|---|---|---|
| CSDL | 1 PostgreSQL, tách schema | Một bản sao lưu, một lần khôi phục; giao dịch nhận/đóng case nhất quán | Tách CSDL cho `crm` / `omni` khi một khách > vài triệu tin nhắn |
| Giao tiếp | REST qua gateway + CSDL chung, **không dùng RabbitMQ** | Ít thành phần phải trông; webhook được xử lý ngay và ghi log `webhook.processed/failed` | Thêm hàng đợi (CAP + RabbitMQ) khi cần gửi tin ra hàng loạt có thử lại |
| Realtime | SSE + Redis `omini:poke` (tùy chọn) + kiểm tra thay đổi mỗi giây | Chạy được nhiều bản `realtime`; Redis dừng cũng không mất thông báo | SignalR khi cần ứng dụng di động |
| Lõi đa kênh | Thư viện `Omini.Conversations` dùng chung cho omnichannel + channels | Không lặp mã nhận/gửi tin, cùng một luật điều phối | Tách service `routing` riêng khi có nhiều worker |
| Worker nền | Trong `channels`, khóa `pg_try_advisory_lock` | Chạy nhiều bản `channels` vẫn chỉ 1 worker hoạt động; tắt bằng `RUN_WORKER=0` | — |
| Lưu tệp | Thư mục `./data/uploads` (bind mount) | Sao lưu bằng `tar`, không cần MinIO | Chuyển S3/MinIO khi chạy nhiều máy chủ |
| Log | File logfmt trên máy chủ (`./data/logs/chat|connection|service`) giống bản Python + `docker compose logs` | Tra lỗi bằng `grep` theo mã phiên `C12-S3`, mã phiếu, kênh | Đẩy thêm sang Loki/Grafana |

## 6. Mở rộng

- Tăng số bản chạy: `docker compose up -d --scale omnichannel=2 --scale channels=2 --scale crm=2` (Docker DNS trả về mọi bản chạy, gateway chia kết nối theo DNS; worker nền chỉ hoạt động ở một bản nhờ khóa CSDL). Sau khi scale nên `docker compose restart gateway` để gateway mở kết nối mới tới các bản vừa thêm..
- Mỗi service dùng tối đa `DB_POOL_SIZE` kết nối; tổng (số bản × pool) phải nhỏ hơn `PG_MAX_CONNECTIONS`.
- Cấu hình gợi ý cho ~30 nhân viên: 2 vCPU / 4 GB RAM / 40 GB SSD; khách lớn hơn tăng RAM cho PostgreSQL (`PG_SHARED_BUFFERS`) trước.
