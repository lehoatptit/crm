# OMINI-CRM trên .NET — Kiến trúc microservice, cơ sở dữ liệu & triển khai Docker

> Tài liệu thiết kế cho việc chuyển OMINI-CRM từ Python (FastAPI) sang **.NET 10 (LTS, hỗ trợ tới 11/2028)** để triển khai production cho khách hàng.
> Trạng thái: **bản thiết kế để duyệt** — chưa có mã .NET. Bản Python hiện tại vẫn chạy production cho tới khi chuyển xong.

---

## 1. Mục tiêu & nguyên tắc

| Mục tiêu | Cách đạt |
|---|---|
| Triển khai production cho nhiều khách hàng, dễ vận hành | Mỗi khách một bộ container (`docker compose` hoặc Kubernetes), cấu hình bằng `.env`, ảnh Docker đóng sẵn |
| Không gián đoạn khách đang dùng | Chuyển dần kiểu **strangler**: API Gateway chuyển từng nhóm API sang service .NET, phần chưa chuyển vẫn gọi bản Python |
| Giữ nguyên trải nghiệm người dùng | **Giữ nguyên giao diện web** (HTML/JS hiện có) và **giữ nguyên hợp đồng API** `/api/...` — giao diện không phải viết lại |
| Tách theo nghiệp vụ, mỗi phần mở rộng độc lập | 9 service theo nghiệp vụ + Gateway; mỗi service sở hữu schema CSDL riêng, giao tiếp bằng REST + sự kiện |
| Không mất tin nhắn khi một service lỗi | Hàng đợi sự kiện RabbitMQ + **Outbox/Inbox** (DotNetCore.CAP), webhook lưu trước rồi xử lý, gửi đi có hàng đợi và thử lại |
| Tra lỗi nhanh như hiện nay | Log có cấu trúc (Serilog) gắn mã phiên `C12-S3`, mã phiếu `PH-…`, kênh; xem trên Seq/Grafana **và** vẫn ghi file trên máy chủ |

**Công nghệ:** .NET 10 LTS · ASP.NET Core Minimal API · EF Core 10 + Npgsql · PostgreSQL 17 · RabbitMQ 4 + DotNetCore.CAP (outbox) · Valkey 8 (tương thích Redis) · MinIO (S3) · YARP (gateway) · Serilog + OpenTelemetry · xUnit + Testcontainers.

Chọn thành phần **mã nguồn mở, miễn phí cho thương mại** để bán / triển khai cho khách không phát sinh phí bản quyền:
- .NET 8 đã hết hỗ trợ (11/2026) nên dùng .NET 10.
- Hàng đợi dùng CAP (MIT), không dùng MassTransit vì từ v9 MassTransit cần giấy phép thương mại.
- Bộ nhớ đệm dùng Valkey (BSD) thay Redis vì Redis đã đổi giấy phép.
- Log dùng Grafana Loki (AGPL, chạy nội bộ không ảnh hưởng) hoặc Seq (miễn phí 1 người dùng, có phí khi nhiều người xem).

---

## 2. Bản đồ microservice

```
                        Internet (HTTPS)
                              │
                   ┌──────────▼──────────┐
                   │  edge: Nginx/Traefik │  TLS, nén, giới hạn upload 30 MB
                   └──────────┬──────────┘
                   ┌──────────▼──────────┐
                   │   gateway (YARP)    │  định tuyến /api/*, kiểm JWT, rate-limit,
                   │   + giao diện web   │  phục vụ HTML/JS/CSS, /files, /survey
                   └──┬───┬───┬───┬───┬──┘
   ┌──────────────────┘   │   │   │   └───────────────────────┐
   ▼            ▼         ▼   ▼   ▼            ▼              ▼
identity      crm   conversation routing   channel-connector  file
   │            │         │       │            │   ▲  (webhook Zalo/FB/WA/SMS, IMAP, gửi ra)
   │            │         │       │            │   └── Internet: Zalo, Facebook, WhatsApp, SMTP/IMAP, SMS
   └────────────┴────┬────┴───────┴────────────┘
                     │  sự kiện (RabbitMQ)
          ┌──────────┼──────────────┐
          ▼          ▼              ▼
     reporting    realtime          ai ──► Anthropic Claude API
   (KPI, báo cáo) (SSE/SignalR      (chấm điểm, gợi ý trả lời)
                   + Valkey)
Hạ tầng: PostgreSQL (mỗi service 1 schema) · RabbitMQ · Valkey · MinIO · Loki/Grafana (log)
```

### 2.1 Danh sách service

| # | Service | Trách nhiệm | Schema CSDL | Thay cho (bản Python) | Số bản chạy gợi ý |
|---|---|---|---|---|---|
| 0 | **gateway** | Cổng vào duy nhất: định tuyến `/api/*`, xác thực JWT, rate-limit, phục vụ giao diện web, chuyển phần chưa chuyển sang bản Python | — | `main.py` (phục vụ trang), Nginx | 2 |
| 1 | **identity** | Đăng nhập, JWT + refresh token, người dùng, nhóm, kỹ năng, vai trò & quyền, nhật ký thao tác | `identity` | `auth.py`, API người dùng | 1–2 |
| 2 | **crm** | Khách hàng, khách tiềm năng, cơ hội bán hàng, công việc, hoạt động, thẻ, tìm kiếm toàn cục, nhận diện khách theo SĐT/email/ID mạng xã hội | `crm` | phần CRM trong `main.py` | 1–2 |
| 3 | **conversation** | Hội thoại, tin nhắn, phiên hỗ trợ (case), phiếu hỗ trợ, khảo sát CSAT, mẫu trả lời nhanh, ghi chú nội bộ, chat nội bộ | `conversation` | `omni.py`, `sessions.py`, `cases.py` | 2+ |
| 4 | **routing** (ACD) | Trạng thái nhân viên (Sẵn sàng/Bận/Ngoại tuyến), hàng chờ, quy tắc phân bổ, chế độ nhận xử lý / tự động, SLA, giờ làm việc, tự đóng case | `routing` | `routing.py`, phần presence | 1 (chạy nền có khóa phân tán) |
| 5 | **channel-connector** | Webhook vào (Zalo, Messenger, WhatsApp, SMS), đọc email IMAP, gửi tin ra mọi kênh (có hàng đợi + thử lại), làm mới token Zalo, bài viết & bình luận Fanpage, khung chat website | `channel` | `channels.py`, `fbposts.py`, phần livechat | 2 |
| 6 | **file** | Nhận tệp tải lên, kiểm tra loại tệp, lưu MinIO/S3, tải tệp từ nền tảng về lưu trữ, cấp liên kết tải | `file` | `files.py` | 1–2 |
| 7 | **reporting** | Bảng điều khiển, báo cáo CSKH, KPI nhân viên, xuất Excel — dữ liệu đọc riêng (CQRS) tổng hợp từ sự kiện, không truy vấn chéo service | `reporting` | `reports.py`, `home.py`, dashboard | 1 |
| 8 | **realtime** | Đẩy thông báo tức thì tới trình duyệt (SSE như hiện nay, có thể thêm SignalR), số chưa đọc, âm báo | — (Valkey) | `realtime.py` | 2 (Valkey backplane) |
| 9 | **ai** | Gọi Claude: chấm điểm khách tiềm năng, gợi ý trả lời, soạn email, trợ lý; theo dõi chi phí token | `ai` | `ai.py` | 1 |

**Bản gọn cho khách nhỏ:** các service vẫn là các project riêng nhưng có thể gộp vào **3 container** (`gateway+identity+crm+file`, `conversation+routing+channel`, `reporting+realtime+ai`) bằng cùng mã nguồn — chọn bằng biến môi trường, không phải sửa code. Khách lớn tách đủ 10 container và tăng số bản chạy cho `conversation`, `channel-connector`.

### 2.2 Giao tiếp giữa các service

- **Đồng bộ (REST qua mạng nội bộ):** chỉ dùng khi cần câu trả lời ngay — vd. `conversation` hỏi `crm` thông tin khách khi mở hội thoại. Có timeout + retry + circuit breaker (Polly).
- **Bất đồng bộ (RabbitMQ):** mọi thay đổi nghiệp vụ phát thành sự kiện; mỗi service ghi sự kiện vào bảng `outbox` cùng giao dịch với dữ liệu → không mất sự kiện khi RabbitMQ tạm dừng.
- **Không khóa ngoại chéo service.** Tham chiếu sang service khác chỉ lưu ID (vd. `owner_id` là ID người dùng của `identity`), tên hiển thị được sao chép sẵn qua sự kiện khi cần.

| Sự kiện | Phát bởi | Ai nhận | Dùng để |
|---|---|---|---|
| `InboundMessageReceived` | channel-connector | conversation | Lưu tin khách, mở phiên mới nếu cần |
| `ConversationWaiting` | conversation | routing | Đưa vào hàng chờ, tính hạn SLA |
| `ConversationAssigned` / `Claimed` / `Transferred` | routing / conversation | conversation, reporting, realtime | Đổi người xử lý, cập nhật bảng điều khiển |
| `OutboundMessageRequested` | conversation | channel-connector | Gửi tin ra nền tảng (hàng đợi, thử lại) |
| `OutboundMessageSent` / `Failed` | channel-connector | conversation, reporting, realtime | Trạng thái gửi, cảnh báo lỗi |
| `SessionClosed` (kèm phiếu) | conversation | reporting, routing, realtime | KPI, giải phóng chỗ của nhân viên |
| `SurveyAnswered` | conversation | reporting, realtime | CSAT |
| `AgentPresenceChanged` | routing | reporting, realtime | Giám sát nhân viên |
| `LeadCreated` / `DealStageChanged` | crm | reporting, ai | Báo cáo kinh doanh, chấm điểm |
| `FbCommentReceived` | channel-connector | realtime, crm | Thông báo, tạo khách tiềm năng |
| `UserChanged` | identity | mọi service | Đồng bộ tên/nhóm/vai trò |

---

## 3. Cơ sở dữ liệu theo từng tính năng

### 3.1 Quy ước chung (áp dụng mọi bảng)

- PostgreSQL 16, **mỗi service một schema** (cùng cụm cho khách nhỏ, tách database/máy chủ cho khách lớn). Tên bảng/cột `snake_case`, số nhiều.
- Khóa chính `bigint` tự tăng (`GENERATED ALWAYS AS IDENTITY`). Mã hiển thị cho người dùng (vd. `PH-261206-00012`, `KH-000123`) là cột riêng có ràng buộc duy nhất.
- Thời gian `timestamptz`, lưu UTC; giao diện hiển thị giờ Việt Nam. Ngày/giờ địa phương cần cho báo cáo được tính sẵn trong `reporting`.
- Tiền `numeric(18,2)` + `currency char(3)` (mặc định `VND`). Trạng thái là `varchar` có `CHECK` (dễ đọc khi tra cứu SQL).
- Mọi bảng nghiệp vụ có `created_at`, `updated_at`; bảng người dùng có thể xóa thì thêm `deleted_at` (xóa mềm).
- Dữ liệu nhiều: **bảng `messages` phân vùng theo tháng**; nhật ký (`audit_logs`, `presence_logs`, `webhook_events`) có chính sách xóa tự động.
- Bí mật (token Zalo/Facebook, mật khẩu SMTP) **mã hóa** bằng ASP.NET Data Protection trước khi lưu.
- Mỗi service có thêm 2 bảng hạ tầng do CAP quản lý: `cap_published` (outbox — sự kiện chờ gửi) và `cap_received` (inbox — chống xử lý trùng sự kiện) — không liệt kê lại bên dưới.
- Thay đổi so với bản Python, để gọn và dễ vận hành hơn:
  - bảng `settings` dạng khóa–giá trị được thay bằng **bảng cấu hình có kiểu** theo từng service;
  - cột văn bản ghép bằng dấu phẩy (`tags`, `skills`, `keywords`) → **bảng liên kết**;
  - tệp đính kèm lưu JSON trong tin nhắn → bảng `message_attachments`;
  - thêm bảng **nhận diện khách đa kênh** và **lịch sử phân công, đổi giai đoạn** để báo cáo chính xác.

### 3.2 identity — Người dùng, nhóm & phân quyền

| Bảng | Mục đích | Cột chính | Chỉ mục / ràng buộc |
|---|---|---|---|
| `users` | Tài khoản nhân viên | `id`, `email`, `full_name`, `password_hash`, `role_code`, `team_id`, `is_active`, `accept_chats`, `max_concurrent_chats`, `avatar_file_id`, `last_login_at`, `created_at`, `updated_at` | UNIQUE(`lower(email)`) |
| `roles` | Vai trò: admin, manager, leader, agent… (khách có thể thêm) | `code` PK, `name`, `is_system` | |
| `role_permissions` | Quyền theo vai trò (vd. `reports.view_all`, `routing.manage`) | `role_code`, `permission` | PK(`role_code`,`permission`) |
| `teams` | Nhóm / bộ phận CSKH | `id`, `name`, `description`, `overflow_team_id`, `overflow_after_min` | |
| `skills` | Danh mục kỹ năng (bảo hành, tiếng Anh…) | `code` PK, `name` | |
| `user_skills` | Kỹ năng của nhân viên | `user_id`, `skill_code`, `level` | PK(`user_id`,`skill_code`) |
| `refresh_tokens` | Phiên đăng nhập, đăng xuất từ xa | `id`, `user_id`, `token_hash`, `expires_at`, `revoked_at`, `ip`, `user_agent` | INDEX(`user_id`), UNIQUE(`token_hash`) |
| `audit_logs` | Nhật ký thao tác quan trọng (đổi quyền, xóa khách, đổi cấu hình) | `id`, `actor_id`, `action`, `entity_type`, `entity_id`, `data jsonb`, `ip`, `created_at` | INDEX(`entity_type`,`entity_id`), giữ 1 năm |

### 3.3 crm — Khách hàng & bán hàng

| Bảng | Mục đích | Cột chính | Chỉ mục / ràng buộc |
|---|---|---|---|
| `customers` | Khách hàng | `id`, `code`, `kind` (person/company), `full_name`, `phone`, `email`, `company`, `address`, `source`, `owner_id`, `is_vip`, `note`, `created_at`, `updated_at`, `deleted_at` | UNIQUE(`code`), INDEX(`phone`), INDEX(`lower(email)`), GIN trigram(`full_name`) cho tìm kiếm |
| `leads` | Khách tiềm năng | `id`, `full_name`, `phone`, `email`, `company`, `source`, `need`, `status`, `ai_score`, `ai_reason`, `owner_id`, `converted_customer_id`, `converted_at`, `created_at`, `updated_at` | INDEX(`status`,`owner_id`), INDEX(`phone`) |
| `contact_identities` | **Nhận diện khách đa kênh**: SĐT, email, Zalo user id, Facebook PSID, WhatsApp id… trỏ về khách / khách tiềm năng → gộp lịch sử | `id`, `customer_id`, `lead_id`, `type`, `value`, `verified`, `created_at` | UNIQUE(`type`,`value`) |
| `deals` | Cơ hội bán hàng | `id`, `title`, `customer_id`, `amount numeric(18,2)`, `currency`, `stage`, `expected_close_date`, `won_at`, `lost_at`, `lost_reason`, `owner_id`, `note`, `created_at`, `updated_at` | INDEX(`stage`,`owner_id`), INDEX(`won_at`) |
| `deal_stage_history` | Lịch sử đổi giai đoạn (báo cáo doanh số chính xác theo ngày thắng) | `id`, `deal_id`, `from_stage`, `to_stage`, `changed_by`, `changed_at` | INDEX(`deal_id`) |
| `tasks` | Công việc | `id`, `title`, `due_at`, `priority`, `status` (open/done/cancelled), `related_type`, `related_id`, `assignee_id`, `created_by`, `completed_at`, `created_at` | INDEX(`assignee_id`,`status`,`due_at`) |
| `activities` | Dòng thời gian: ghi chú, cuộc gọi, email, cuộc họp, sự kiện hệ thống | `id`, `kind`, `content`, `related_type`, `related_id`, `user_id`, `created_at` | INDEX(`related_type`,`related_id`,`created_at` DESC) |
| `tags` | Danh mục thẻ dùng chung | `id`, `name`, `color` | UNIQUE(`lower(name)`) |
| `entity_tags` | Gắn thẻ cho khách / khách tiềm năng / cơ hội | `tag_id`, `entity_type`, `entity_id` | PK(cả 3 cột) |

### 3.4 conversation — Hội thoại, case, phiếu & khảo sát

| Bảng | Mục đích | Cột chính | Chỉ mục / ràng buộc |
|---|---|---|---|
| `conversations` | Một luồng trò chuyện với một khách trên một kênh | `id`, `channel`, `channel_account_id`, `external_user_id`, `customer_id`, `lead_id`, `display_name`, `avatar_url`, `contact`, `subject`, `status` (open/closed), `priority`, `is_vip`, `team_id`, `skill_code`, `owner_id`, `last_owner_id`, `current_session_id`, `waiting_since`, `sla_due_at`, `last_message_at`, `last_message_preview`, `unread_count`, `created_at` | UNIQUE(`channel_account_id`,`external_user_id`), INDEX(`status`,`owner_id`), INDEX(`last_message_at` DESC), INDEX(`waiting_since`) WHERE `status`='open' |
| `messages` | Tin nhắn (vào / ra / ghi chú nội bộ / hệ thống) — **phân vùng theo tháng** | `id`, `conversation_id`, `session_id`, `direction` (in/out/note/system), `sender_type` (customer/agent/bot/system), `sender_user_id`, `body`, `external_id`, `delivery_status` (pending/sent/failed/read), `error`, `created_at` | PK(`id`,`created_at`), INDEX(`conversation_id`,`id`), UNIQUE(`external_id`,`created_at`) WHERE `external_id` IS NOT NULL |
| `message_attachments` | Ảnh / tệp của tin nhắn (trỏ sang service file) | `id`, `message_id`, `file_id`, `kind`, `file_name`, `size_bytes`, `mime` | INDEX(`message_id`) |
| `support_sessions` | **Case / phiên hỗ trợ**: từ lúc khách nhắn tới khi đóng (mã `C12-S3`) | `id`, `code`, `conversation_id`, `seq`, `channel`, `opened_at`, `opened_by`, `agent_id`, `claimed_at`, `first_response_at`, `closed_at`, `closed_by`, `close_reason`, `msgs_in`, `msgs_out`, `transfers` | UNIQUE(`code`), INDEX(`conversation_id`), INDEX(`agent_id`,`opened_at`), INDEX(`closed_at`) |
| `ticket_categories` | Danh mục phân loại phiếu (khách tự cấu hình) | `id`, `name`, `sort_order`, `is_active` | |
| `case_tickets` | **Phiếu hỗ trợ** — đúng 1 phiếu / case | `id`, `code` (`PH-yymmdd-xxxxx`), `session_id`, `conversation_id`, `channel`, `agent_id`, `category_id`, `result` (resolved/follow_up/escalated/unresolved/auto), `note`, `created_by`, `created_at`, `updated_by`, `updated_at` | UNIQUE(`code`), **UNIQUE(`session_id`)**, INDEX(`agent_id`,`created_at`) |
| `csat_surveys` | **Khảo sát hài lòng** — 1 khảo sát / case | `id`, `token`, `session_id`, `conversation_id`, `channel`, `agent_id`, `sent_at`, `send_status`, `send_error`, `score` (CHECK 1–5), `comment`, `answered_at`, `answered_via` (link/reply/widget) | UNIQUE(`token`), **UNIQUE(`session_id`)**, INDEX(`answered_at`) |
| `csat_settings` | Cấu hình khảo sát & đóng case (1 dòng) | `enabled`, `send_on_auto_close`, `reply_window_hours`, `message_template`, `thanks_template`, `ticket_note_required` | |
| `quick_replies` | Mẫu trả lời nhanh (`/chao`) | `id`, `shortcut`, `title`, `content`, `owner_id` (NULL = dùng chung), `created_at` | INDEX(`owner_id`,`shortcut`) |
| `conversation_tags` | Thẻ của hội thoại | `conversation_id`, `tag` | PK(cả 2 cột) |
| `internal_rooms` | Phòng chat nội bộ (chung, theo nhóm, 1–1) | `id`, `key`, `type`, `name`, `created_at` | UNIQUE(`key`) |
| `internal_messages` | Tin chat nội bộ (có thể gắn với một hội thoại khách) | `id`, `room_id`, `user_id`, `body`, `conversation_id`, `created_at` | INDEX(`room_id`,`id`) |
| `internal_read_states` | Vị trí đã đọc của từng người | `user_id`, `room_id`, `last_message_id` | PK(`user_id`,`room_id`) |

### 3.5 routing — Điều phối tương tác (ACD) & trạng thái nhân viên

| Bảng | Mục đích | Cột chính | Chỉ mục / ràng buộc |
|---|---|---|---|
| `agent_states` | Trạng thái hiện tại của nhân viên (1 dòng / người) | `user_id` PK, `presence` (online/busy/offline), `busy_reason`, `since`, `last_heartbeat_at`, `open_count`, `max_concurrent`, `last_assigned_at`, `last_reply_at`, `team_id` | INDEX(`presence`,`team_id`) |
| `presence_logs` | Lịch sử Sẵn sàng / Bận (lý do) / Ngoại tuyến — giám sát | `id`, `user_id`, `status`, `reason`, `source` (user/supervisor/timeout/login/logout), `started_at`, `ended_at` | INDEX(`user_id`,`started_at`), giữ 13 tháng |
| `busy_reasons` | Danh mục lý do Bận | `id`, `label`, `sort_order`, `is_active`, `max_minutes` (cảnh báo khi quá) | |
| `queue_items` | Hàng chờ đang hoạt động (bản đọc riêng của routing) | `conversation_id` PK, `channel`, `priority`, `is_vip`, `team_id`, `skill_code`, `waiting_since`, `sla_due_at`, `offered_to`, `offered_at` | INDEX(`team_id`,`priority` DESC,`sla_due_at`) |
| `routing_rules` | Quy tắc phân bổ theo kênh / từ khóa / VIP | `id`, `name`, `position`, `is_active`, `channel`, `vip_only`, `team_id`, `skill_code`, `priority` | INDEX(`position`) |
| `routing_rule_keywords` | Từ khóa của quy tắc | `rule_id`, `keyword` | PK(cả 2 cột) |
| `routing_settings` | Cấu hình (1 dòng): chế độ nhận xử lý / tự động, SLA thường / VIP, tự đóng sau X phút, chuyển khách khi nhân viên ngoại tuyến | `mode`, `sla_minutes`, `sla_vip_minutes`, `auto_close_idle_minutes`, `reassign_on_offline`, `offline_after_heartbeat_sec`, `strategy` | |
| `business_hours` | Giờ làm việc theo thứ | `weekday`, `open_time`, `close_time` | PK(`weekday`) |
| `holidays` | Ngày nghỉ | `date` PK, `name` | |
| `assignment_history` | Lịch sử nhận / phân công / chuyển / trả về hàng chờ | `id`, `conversation_id`, `session_id`, `from_agent_id`, `to_agent_id`, `kind` (claim/auto/transfer/requeue/supervisor), `by_user_id`, `created_at` | INDEX(`conversation_id`), INDEX(`to_agent_id`,`created_at`) |

### 3.6 channel-connector — Kênh kết nối, webhook, gửi tin, Fanpage

| Bảng | Mục đích | Cột chính | Chỉ mục / ràng buộc |
|---|---|---|---|
| `channel_accounts` | Tài khoản kênh: Zalo OA, Fanpage, số WhatsApp, hộp thư email, nhà mạng SMS, khung chat web — **một khách có thể nối nhiều tài khoản mỗi kênh** | `id`, `type`, `name`, `external_id` (Page ID / OA ID / số điện thoại / email), `config jsonb`, `secrets_enc bytea`, `status`, `last_ok_at`, `last_error`, `created_at` | UNIQUE(`type`,`external_id`) |
| `channel_tokens` | Token có hạn (Zalo access/refresh token) | `account_id` PK, `access_token_enc`, `refresh_token_enc`, `expires_at`, `refreshed_at` | |
| `webhook_events` | Mọi webhook nhận được: lưu trước, xử lý sau, chống trùng | `id`, `account_id`, `provider`, `provider_event_id`, `signature_ok`, `payload jsonb`, `received_at`, `processed_at`, `attempts`, `error` | UNIQUE(`provider`,`provider_event_id`), INDEX(`processed_at`) WHERE NULL, giữ 30 ngày |
| `outbound_messages` | Hàng đợi gửi tin ra nền tảng, thử lại khi lỗi | `id`, `account_id`, `conversation_id`, `message_id`, `recipient`, `payload jsonb`, `status` (queued/sending/sent/failed), `attempts`, `next_attempt_at`, `provider_message_id`, `error`, `created_at`, `sent_at` | INDEX(`status`,`next_attempt_at`) |
| `email_sync_states` | Vị trí đã đọc IMAP | `account_id` PK, `uid_validity`, `last_uid`, `synced_at` | |
| `livechat_settings` | Khung chat website: tiêu đề, màu, lời chào, form hỏi thông tin, domain được nhúng | `account_id` PK, `title`, `color`, `greeting`, `ask_info`, `allowed_origins` | |
| `livechat_visitors` | Khách truy cập khung chat web | `id`, `account_id`, `visitor_key`, `token_hash`, `name`, `phone`, `email`, `page_url`, `user_agent`, `created_at`, `last_seen_at` | UNIQUE(`account_id`,`visitor_key`) |
| `fb_posts` | Bài viết Fanpage | `id`, `account_id`, `fb_post_id`, `message`, `picture_url`, `permalink`, `created_time`, `owner_id`, `synced_at` | UNIQUE(`fb_post_id`), INDEX(`created_time` DESC) |
| `fb_comments` | Bình luận & trả lời | `id`, `post_id`, `fb_comment_id`, `parent_fb_id`, `from_id`, `from_name`, `message`, `attachment_url`, `is_page`, `status` (new/replied/done/hidden/removed), `assignee_id`, `replied_by`, `replied_at`, `lead_id`, `created_time` | UNIQUE(`fb_comment_id`), INDEX(`status`,`assignee_id`), INDEX(`post_id`) |

### 3.7 file — Ảnh & tệp

| Bảng | Mục đích | Cột chính | Chỉ mục / ràng buộc |
|---|---|---|---|
| `files` | Siêu dữ liệu tệp; nội dung nằm trên MinIO/S3 | `id`, `token`, `bucket`, `object_key`, `original_name`, `mime`, `kind` (image/video/audio/text/file), `size_bytes`, `sha256`, `source` (agent/customer/system), `uploaded_by`, `conversation_id`, `created_at`, `deleted_at` | UNIQUE(`token`), INDEX(`sha256`) (chống lưu trùng), INDEX(`conversation_id`) |
| `file_settings` | Giới hạn dung lượng, loại tệp cấm, thời gian lưu | `max_mb`, `blocked_extensions`, `retention_days` | |

### 3.8 reporting — Báo cáo, KPI, bảng điều khiển (chỉ đọc, tổng hợp từ sự kiện)

| Bảng | Mục đích | Cột chính | Chỉ mục / ràng buộc |
|---|---|---|---|
| `fact_cases` | 1 dòng / case, đủ mọi chỉ số — nguồn cho Báo cáo CSKH và xuất Excel | `session_id` PK, `session_code`, `ticket_code`, `conversation_id`, `customer_name`, `channel`, `agent_id`, `team_id`, `opened_at`, `claimed_at`, `first_response_at`, `closed_at`, `wait_sec`, `first_response_sec`, `handle_sec`, `sla_met`, `msgs_in`, `msgs_out`, `transfers`, `result`, `category`, `csat_score`, `csat_comment`, `survey_sent`, `local_date`, `local_hour` | INDEX(`local_date`), INDEX(`agent_id`,`local_date`), INDEX(`channel`,`local_date`) |
| `agg_agent_daily` | Tổng hợp theo nhân viên × ngày (bảng xếp hạng, KPI nhanh) | `date`, `agent_id`, `cases`, `closed`, `resolved`, `frt_sum`, `frt_count`, `sla_met`, `csat_sum`, `csat_count`, `online_sec`, `busy_sec`, `msgs_out` | PK(`date`,`agent_id`) |
| `agg_channel_hourly` | Lưu lượng theo kênh × giờ (biểu đồ theo giờ, so sánh hôm qua) | `date`, `hour`, `channel`, `cases`, `msgs_in` | PK(`date`,`hour`,`channel`) |
| `fact_deals` | Doanh số theo ngày thắng (báo cáo kinh doanh) | `deal_id` PK, `owner_id`, `amount`, `stage`, `won_date`, `created_date` | INDEX(`won_date`) |
| `dim_agents` | Bản sao tên / nhóm nhân viên để hiển thị báo cáo | `agent_id` PK, `name`, `team_id`, `team_name`, `is_active` | |

### 3.9 ai — Trợ lý AI

| Bảng | Mục đích | Cột chính | Chỉ mục / ràng buộc |
|---|---|---|---|
| `ai_settings` | Bật/tắt, mô hình, giới hạn chi phí theo tháng | `enabled`, `model`, `monthly_budget_usd`, `features jsonb` | |
| `ai_requests` | Nhật ký gọi AI để theo dõi chi phí & chất lượng | `id`, `user_id`, `feature` (lead_score/reply_suggest/email_draft/assistant), `model`, `input_tokens`, `output_tokens`, `latency_ms`, `status`, `error`, `created_at` | INDEX(`created_at`), INDEX(`user_id`) |

### 3.10 Tổng hợp

| Service | Số bảng nghiệp vụ |
|---|---|
| identity | 8 |
| crm | 9 |
| conversation | 14 |
| routing | 10 |
| channel-connector | 9 |
| file | 2 |
| reporting | 5 |
| ai | 2 |
| **Tổng** | **59** (+ 2 bảng outbox/inbox của CAP mỗi service) |

### 3.11 Chuyển dữ liệu từ bản Python

| Bảng Python hiện tại | Sang bảng .NET |
|---|---|
| `users` | `identity.users`, `identity.user_skills` (tách cột `skills`), `routing.agent_states` (các cột presence) |
| `teams` | `identity.teams` |
| `customers`, `leads`, `deals`, `tasks`, `activities` | `crm.*` cùng tên (`deals.value` → `amount`; `tasks.done` → `status`); cột `tags` → `crm.entity_tags` |
| `conversations` | `conversation.conversations` (+ `conversation_tags`); SĐT/email/ID kênh → `crm.contact_identities`; các cột hàng chờ → `routing.queue_items` |
| `messages` | `conversation.messages` (phân vùng) + `message_attachments` (tách từ JSON `attachments`) |
| `conversation_sessions` | `conversation.support_sessions` |
| `case_tickets` | `conversation.case_tickets` (`category` chữ → `ticket_categories`) |
| `surveys` | `conversation.csat_surveys` |
| `quick_replies` | `conversation.quick_replies` |
| `internal_messages`, `internal_reads` | `conversation.internal_rooms` / `internal_messages` / `internal_read_states` |
| `presence_logs` | `routing.presence_logs` |
| `routing_rules` | `routing.routing_rules` + `routing_rule_keywords` |
| `uploads` (+ thư mục `data/uploads`) | `file.files` + tải tệp lên MinIO |
| `fb_posts`, `fb_comments` | `channel.fb_posts`, `channel.fb_comments` |
| `settings` (khóa–giá trị) | Tách vào `channel.channel_accounts` / `channel_tokens` / `livechat_settings`, `routing.routing_settings` / `business_hours`, `conversation.csat_settings` / `ticket_categories`, `ai.ai_settings` |
| (không có) | `reporting.*` được dựng lại từ dữ liệu cũ bằng lệnh `rebuild-reports` |

Công cụ `tools/Migrator` (console .NET) đọc CSDL cũ (SQLite hoặc PostgreSQL), ghi sang schema mới, chạy được nhiều lần (idempotent). Có chế độ `--dry-run` in số dòng sẽ chuyển và so khớp tổng số bản ghi sau khi chạy.

---

## 4. Cấu trúc mã nguồn

```
dotnet/
├── OminiCrm.sln
├── Directory.Build.props            # .NET 10, nullable, analyzers, version chung
├── src/
│   ├── BuildingBlocks/
│   │   ├── Omini.Common             # JWT, quyền, lỗi chuẩn (ProblemDetails), giờ VN, phân trang
│   │   ├── Omini.Data               # EF Core base, quy ước snake_case, audit, xóa mềm
│   │   ├── Omini.Messaging          # CAP (RabbitMQ + outbox PostgreSQL), hợp đồng sự kiện (Contracts)
│   │   └── Omini.Observability      # Serilog (console JSON + file + Loki/Seq), OpenTelemetry, health checks
│   ├── Gateway/Omini.Gateway        # YARP + phục vụ giao diện web (thư mục web/)
│   └── Services/
│       ├── Identity/   Omini.Identity.Api   (+ .Domain, .Infrastructure nếu cần)
│       ├── Crm/        Omini.Crm.Api
│       ├── Conversation/ Omini.Conversation.Api
│       ├── Routing/    Omini.Routing.Api        # có BackgroundService: SLA, tự đóng, phân bổ
│       ├── Channel/    Omini.Channel.Api        # webhook + worker gửi tin + IMAP
│       ├── File/       Omini.File.Api
│       ├── Reporting/  Omini.Reporting.Api
│       ├── Realtime/   Omini.Realtime.Api       # SSE /api/stream (+ SignalR), Valkey backplane
│       └── Ai/         Omini.Ai.Api
├── web/                             # giao diện hiện có (index.html, app.js, omni.js, home.js, style.css, widget.js…)
├── tests/                           # xUnit + Testcontainers (PostgreSQL, RabbitMQ thật trong test)
├── tools/Migrator/                  # chuyển dữ liệu từ bản Python
└── deploy/
    ├── docker-compose.yml           # bản đầy đủ
    ├── docker-compose.compact.yml   # bản gọn 3 container
    ├── .env.example
    ├── edge/nginx.conf              # TLS, /api/stream không đệm, 30 MB
    └── scripts/ (backup.sh, restore.sh, update.sh)
```

Mỗi service: Minimal API theo nhóm endpoint, FluentValidation, EF Core migrations riêng (tự chạy khi khởi động hoặc bằng lệnh `migrate`), health check `/health/live` và `/health/ready`, OpenAPI (Swagger) chỉ bật ở môi trường dev.

---

## 5. Đóng gói & triển khai Docker

### 5.1 Ảnh Docker

- Build nhiều tầng: `mcr.microsoft.com/dotnet/sdk:10.0` → chạy trên `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled` (không shell, không root, ~110 MB).
- Một `Dockerfile` dùng chung, chọn service bằng `--build-arg SERVICE=Crm`; gắn nhãn phiên bản `omini/crm:1.4.0`.
- Đẩy lên registry riêng (GitHub Container Registry / Harbor) bằng CI (GitHub Actions: build → test → quét lỗ hổng bằng Trivy → push).

### 5.2 docker compose (mỗi khách một bộ)

| Container | Ảnh | Cổng nội bộ | Dữ liệu (volume) |
|---|---|---|---|
| edge | nginx:1.27-alpine | 80, 443 (mở ra ngoài) | chứng chỉ TLS |
| gateway | omini/gateway | 8080 | — |
| identity, crm, conversation, routing, channel, file, reporting, realtime, ai | omini/<service> | 8080 | log `/var/log/omini` (bind mount) |
| postgres | postgres:17-alpine | 5432 | `pgdata` |
| rabbitmq | rabbitmq:4-management-alpine | 5672 | `rabbitmq` |
| valkey | valkey/valkey:8-alpine | 6379 | — (AOF tùy chọn) |
| minio | minio/minio | 9000 | `minio` |
| loki + grafana (hoặc seq) | grafana/loki, grafana/grafana | 3100 / 3000 (chỉ nội bộ / VPN) | `loki`, `grafana` |
| backup | postgres:17-alpine + cron | — | `backups` |

- Chỉ `edge` mở cổng ra Internet; mọi container khác nằm trong mạng nội bộ của Docker.
- `restart: unless-stopped`, health check cho từng container, `depends_on: condition: service_healthy`.
- Giới hạn tài nguyên (`deploy.resources.limits`) để một service lỗi không làm treo cả máy.
- Bí mật (mật khẩu CSDL, khóa JWT, khóa Data Protection, API key Claude) qua `.env` hoặc Docker secrets — không nằm trong ảnh.
- Cấu hình tối thiểu cho 1 khách khoảng 30 nhân viên: **4 vCPU / 8 GB RAM / 80 GB SSD** (bản đầy đủ); bản gọn chạy được trên 2 vCPU / 4 GB.

### 5.3 Vận hành

| Việc | Cách làm |
|---|---|
| Cài mới | `cp .env.example .env` → điền tên miền, mật khẩu → `docker compose up -d` → mở `https://ten-mien` tạo tài khoản admin |
| Cập nhật | `docker compose pull && docker compose up -d` (migrations tự chạy, không mất dữ liệu) |
| Sao lưu | container `backup`: `pg_dump` hằng ngày 2h sáng + đồng bộ MinIO, giữ 14 bản; có `restore.sh` |
| Xem log | Grafana/Seq (tìm theo mã phiên `C12-S3`, mã phiếu, kênh, nhân viên) **hoặc** file `/var/log/omini/<service>/…` trên máy chủ như hiện nay |
| Giám sát | `/health/ready` từng service; tùy chọn thêm Prometheus + Grafana (profile `monitoring`) |
| Mở rộng | `docker compose up -d --scale conversation=3 --scale channel=2`; chuyển sang Kubernetes dùng lại nguyên ảnh |

---

## 6. Lộ trình chuyển đổi (không gián đoạn)

Gateway .NET đứng trước, **phần nào chưa chuyển thì tự chuyển tiếp sang container Python cũ**. Mỗi giai đoạn xong là đưa lên chạy thật được ngay.

| Giai đoạn | Nội dung | Kết quả kiểm tra |
|---|---|---|
| 1. Nền tảng | Solution, BuildingBlocks, Gateway (YARP) + giao diện web, docker compose đầy đủ hạ tầng, CI build ảnh | Toàn bộ CRM chạy qua Gateway .NET, phía sau vẫn là Python |
| 2. identity + file | Đăng nhập, người dùng, nhóm, quyền; tải tệp lên MinIO | Đăng nhập & gửi tệp chạy trên .NET |
| 3. crm | Khách hàng, khách tiềm năng, cơ hội, công việc, hoạt động, tìm kiếm | Các màn hình bán hàng chạy trên .NET |
| 4. Lõi đa kênh | channel-connector, conversation, routing (webhook, gửi tin, case, phiếu, khảo sát, hàng chờ, SLA, trạng thái nhân viên) | Kiểm thử đầy đủ từng kênh như bộ test hiện có; chạy song song đối chiếu |
| 5. realtime + reporting + ai | Thông báo tức thì, Bảng điều khiển, Báo cáo CSKH, Claude | So khớp số liệu báo cáo với bản Python trên cùng dữ liệu |
| 6. Chuyển hẳn | Migrator chuyển dữ liệu, kiểm thử tải, tắt container Python | Hướng dẫn cài đặt .NET cho khách mới |

Mỗi giai đoạn có bộ kiểm thử tự động (xUnit + Testcontainers) và chạy lại các kịch bản kiểm thử end-to-end hiện có trên trình duyệt (Playwright).

---

## 7. Cần chốt trước khi viết mã

1. **Mô hình khách hàng:** mỗi khách một bộ container và CSDL riêng (đề xuất — cách ly dữ liệu, dễ bàn giao) hay một hệ thống chung nhiều khách (multi-tenant, thêm `tenant_id` vào mọi bảng)?
2. **Mức tách:** chạy đủ 10 container hay bản gọn 3 container cho khách nhỏ (cùng mã nguồn)?
3. **Lưu tệp:** MinIO đi kèm (đề xuất) hay dịch vụ S3 của khách / nhà cung cấp cloud?
4. **Xem log:** Grafana + Loki (miễn phí, đề xuất) hay Seq (gọn hơn, có phí khi nhiều người dùng)?
