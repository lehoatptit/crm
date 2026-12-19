-- OMINI-CRM — DỮ LIỆU MẪU để xem thử các dashboard / báo cáo.
-- Chạy bằng:  ./deploy/demo.sh load      (tự xóa bộ mẫu cũ rồi tạo lại, thời gian tính theo hôm nay)
-- Xóa bằng:   ./deploy/demo.sh clear
-- Tạo ra (thời gian lùi từ hiện tại):
--   2 nhóm, 6 nhân viên mẫu (mật khẩu Demo@123), trạng thái làm việc hôm nay
--   45 khách hàng, 70 khách tiềm năng, 55 cơ hội (6 tháng), 36 công việc, ~110 hoạt động
--   ~150 hội thoại đa kênh 14 ngày (case, tin nhắn, phiếu hỗ trợ, khảo sát CSAT), vài khách đang chờ
--   ~280 cuộc gọi 30 ngày (gọi đến / gọi đi / gọi nhỡ)
--   Telesale: 3 chiến dịch (mã DEMO-01..03), ~900 khách, ~2.000 lần gọi 14 ngày (báo cáo telesale)
\set ON_ERROR_STOP on
BEGIN;

-- ---------------------------------------------------------------- hàm phụ (chỉ tồn tại trong phiên này)
CREATE FUNCTION pg_temp.pick(a text[]) RETURNS text LANGUAGE sql VOLATILE AS
  $$ SELECT a[1 + floor(random() * array_length(a, 1))::int] $$;
CREATE FUNCTION pg_temp.pick_i(a int[]) RETURNS int LANGUAGE sql VOLATILE AS
  $$ SELECT a[1 + floor(random() * array_length(a, 1))::int] $$;
CREATE FUNCTION pg_temp.rnd(lo int, hi int) RETURNS int LANGUAGE sql VOLATILE AS
  $$ SELECT lo + floor(random() * (hi - lo + 1))::int $$;
-- giờ Việt Nam hiện tại (CSDL lưu giờ UTC không múi giờ)
CREATE FUNCTION pg_temp.vn_now() RETURNS timestamp LANGUAGE sql STABLE AS
  $$ SELECT (now() AT TIME ZONE 'Asia/Ho_Chi_Minh') $$;
CREATE FUNCTION pg_temp.utc_now() RETURNS timestamp LANGUAGE sql STABLE AS
  $$ SELECT (now() AT TIME ZONE 'UTC') $$;
-- một thời điểm ngẫu nhiên trong giờ làm việc (8h–18h, dày hơn 9–11h và 14–16h) của ngày cách đây d ngày → trả về UTC
CREATE FUNCTION pg_temp.at_day(d int) RETURNS timestamp LANGUAGE plpgsql VOLATILE AS $$
DECLARE vn timestamp := pg_temp.vn_now(); base timestamp := date_trunc('day', vn) - make_interval(days => d); t timestamp;
BEGIN
  IF random() < 0.55 THEN
    t := base + (CASE WHEN random() < 0.5 THEN interval '9 hours' ELSE interval '14 hours' END) + random() * interval '2 hours';
  ELSE
    t := base + interval '8 hours' + random() * interval '10 hours';
  END IF;
  IF t > vn - interval '3 minutes' THEN t := vn - interval '3 minutes' - random() * LEAST(vn - base, interval '5 hours'); END IF;
  RETURN t - interval '7 hours';
END $$;
CREATE FUNCTION pg_temp.phone() RETURNS text LANGUAGE sql VOLATILE AS $$
  SELECT pg_temp.pick(ARRAY['090','091','093','094','096','097','098','032','033','035','036','037','038','039','070','077','079','081','083','085','088'])
         || lpad(floor(random() * 10000000)::int::text, 7, '0') $$;
CREATE FUNCTION pg_temp.person() RETURNS text LANGUAGE sql VOLATILE AS $$
  SELECT pg_temp.pick(ARRAY['Nguyễn','Trần','Lê','Phạm','Hoàng','Huỳnh','Phan','Vũ','Võ','Đặng','Bùi','Đỗ','Hồ','Ngô','Dương','Lý','Trịnh','Mai'])
   || ' ' || pg_temp.pick(ARRAY['Thị','Văn','Minh','Ngọc','Thanh','Quốc','Hoàng','Thu','Đức','Hải','Phương','Gia','Bảo','Khánh','Anh'])
   || ' ' || pg_temp.pick(ARRAY['An','Bình','Châu','Dũng','Giang','Hà','Hải','Hạnh','Hiếu','Hoa','Hùng','Hương','Khánh','Lan','Linh','Long','Mai',
                                'Minh','Nam','Ngân','Nhung','Phúc','Phương','Quân','Sơn','Tâm','Thảo','Trang','Trung','Tuấn','Uyên','Vy','Yến','Đạt','Thắng']) $$;
CREATE FUNCTION pg_temp.slug(s text) RETURNS text LANGUAGE sql IMMUTABLE AS $$
  SELECT regexp_replace(translate(lower(s),
    'àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵđ',
    repeat('a',17) || repeat('e',11) || repeat('i',5) || repeat('o',17) || repeat('u',11) || repeat('y',5) || 'd'), '[^a-z0-9]+', '.', 'g') $$;

DO $$ BEGIN PERFORM setseed(0.2026); END $$;

DO $$
DECLARE
  hash  constant text := 'pbkdf2$c136228ee1c593a1532612abf0b461f1$f9614fc9c0493bba114d8ffaf52a2e8ac79fd09fcaa611b504c593cb36b63f2e'; -- Demo@123
  now_u constant timestamp := pg_temp.utc_now();
  vn    constant timestamp := pg_temp.vn_now();
  today_u constant timestamp := date_trunc('day', pg_temp.vn_now()) - interval '7 hours'; -- 00:00 hôm nay (giờ VN) đổi ra UTC
  t_cs int; t_sale int;
  ag int[] := '{}';          -- 5 nhân viên xử lý
  ext text[] := ARRAY['201','202','203','204','205'];
  boss int;
  cust int[] := '{}'; cust_ph text[] := '{}'; cust_nm text[] := '{}'; cust_vip bool[] := '{}';
  lead int[] := '{}'; lead_ph text[] := '{}'; lead_nm text[] := '{}';
  companies text[] := ARRAY['Công ty TNHH Minh Phát','Công ty CP Thực phẩm Sài Gòn Xanh','Công ty TNHH Nội thất Hòa Bình','Công ty CP Dược Phúc An',
    'Công ty TNHH Thời trang Mộc','Công ty CP Logistics Đông Dương','Chuỗi cà phê Nhà Gỗ','Công ty TNHH Điện máy Tân Tiến','Trung tâm Anh ngữ Bright Star',
    'Phòng khám Nha khoa Smile','Công ty CP Xây dựng Thành Công','Công ty TNHH Mỹ phẩm Hoa Sen','Khách sạn Biển Xanh','Công ty CP Bất động sản An Gia',
    'Công ty TNHH Phần mềm Sao Việt','Nhà hàng Hương Quê','Công ty TNHH Ô tô Phú Mỹ','Công ty CP Nông sản Đất Việt'];
  districts text[] := ARRAY['Quận 1, TP.HCM','Quận 3, TP.HCM','Quận 7, TP.HCM','TP. Thủ Đức, TP.HCM','Quận Bình Thạnh, TP.HCM','Quận Cầu Giấy, Hà Nội',
    'Quận Đống Đa, Hà Nội','Quận Hoàn Kiếm, Hà Nội','Quận Hải Châu, Đà Nẵng','TP. Biên Hòa, Đồng Nai','TP. Thủ Dầu Một, Bình Dương','Quận Ninh Kiều, Cần Thơ'];
  sources text[] := ARRAY['Facebook','Facebook','Zalo','Website','Website','Giới thiệu','Gọi điện','Hội chợ','Google Ads','Email marketing'];
  needs text[] := ARRAY['Cần báo giá gói CRM cho 10 nhân viên','Muốn tích hợp Zalo OA và Facebook vào một chỗ','Quan tâm tổng đài gọi ra cho đội sale',
    'Hỏi về chatbot trả lời tự động ngoài giờ','Cần demo phần mềm trong tuần này','Muốn chuyển từ phần mềm cũ sang, cần hỗ trợ nhập dữ liệu',
    'Hỏi chính sách giá cho chuỗi 5 cửa hàng','Cần giải pháp chăm sóc khách hàng đa kênh','Quan tâm báo cáo KPI nhân viên CSKH'];
  products text[] := ARRAY['Gói CRM Pro 12 tháng','Triển khai tổng đài IP','Chatbot Zalo OA','Gói CSKH đa kênh 20 người dùng','Tích hợp website & form',
    'Đào tạo và tư vấn triển khai','Gia hạn bản quyền năm 2027','Gói SMS Brandname','Gói CRM Enterprise','Tích hợp phần mềm kế toán'];
  cats text[] := ARRAY['Tư vấn sản phẩm','Tư vấn sản phẩm','Báo giá / đặt hàng','Báo giá / đặt hàng','Hỗ trợ kỹ thuật','Hỗ trợ kỹ thuật','Bảo hành / đổi trả','Khiếu nại','Khác'];
  q_in text[] := ARRAY['Chào shop, cho mình hỏi giá gói Pro ạ','Bên mình có hỗ trợ cài đặt tận nơi không?','Mình đặt hàng hôm qua mà chưa thấy xác nhận',
    'Cho em xin báo giá cho 15 tài khoản','Phần mềm báo lỗi không đăng nhập được','Mình muốn đổi gói sang năm có được giảm giá không?',
    'Hóa đơn VAT tháng này gửi qua email giúp mình nhé','Có bản dùng thử không ạ?','Nhân viên bên mình cần hướng dẫn dùng tính năng báo cáo',
    'Khi nào thì bên bạn giao hàng?','Mình cần hỗ trợ gấp, hệ thống chậm quá','Cho mình hỏi chính sách bảo hành'];
  q_more text[] := ARRAY['Vâng, mình cảm ơn','Ok bạn, vậy gửi giúp mình nhé','Số điện thoại của mình là 09xx, gọi lại giúp nhé','Như vậy là được rồi ạ',
    'Bạn gửi thêm tài liệu giúp mình','Tuần sau mình xác nhận lại nhé','Đã nhận được, cảm ơn bạn nhiều'];
  a_out text[] := ARRAY['Dạ chào anh/chị, em có thể hỗ trợ gì ạ?','Dạ em gửi anh/chị bảng giá chi tiết ạ','Dạ em đã kiểm tra, đơn hàng đang được xử lý ạ',
    'Anh/chị vui lòng thử đăng xuất và đăng nhập lại giúp em ạ','Dạ bên em có hỗ trợ cài đặt và đào tạo miễn phí ạ','Em đã chuyển yêu cầu cho bộ phận kỹ thuật ạ',
    'Dạ em gửi hướng dẫn qua email cho anh/chị rồi ạ','Cảm ơn anh/chị đã liên hệ, chúc anh/chị một ngày tốt lành!'];
  comments text[] := ARRAY['Nhân viên tư vấn nhiệt tình','Phản hồi nhanh, rất hài lòng','Giải quyết đúng vấn đề','Hơi chậm nhưng ok','Cần cải thiện thời gian phản hồi',
    'Rất chuyên nghiệp','Tư vấn dễ hiểu'];
  act_txt text[] := ARRAY['Gọi tư vấn, khách hẹn gọi lại tuần sau','Đã gửi báo giá qua email','Gặp trực tiếp tại văn phòng khách','Khách yêu cầu demo thêm tính năng báo cáo',
    'Gửi hợp đồng bản nháp','Khách phản hồi tốt về bản dùng thử','Nhắc khách thanh toán đợt 2','Khách giới thiệu thêm 1 đối tác'];
  task_txt text[] := ARRAY['Gọi lại tư vấn gói Pro','Gửi báo giá chi tiết','Hẹn lịch demo phần mềm','Theo dõi thanh toán','Gửi hợp đồng ký','Chăm sóc sau bán',
    'Xác nhận nhu cầu triển khai','Nhắc gia hạn bản quyền'];
  chans text[] := ARRAY['zalo','zalo','zalo','messenger','messenger','messenger','web','web','email','whatsapp','sms','call'];
  i int; j int; d int; n int; k int; vid int; sid int; cid int; a int; x int;
  nm text; ph text; ch text; st text; res text; txt text;
  t0 timestamp; t1 timestamp; t2 timestamp; t3 timestamp; tm timestamp;
  r float8; is_vip bool; c_id int; l_id int; nin int; nout int; open_case bool; in_queue bool;
BEGIN
  -- ============================================================ nhóm & nhân viên
  INSERT INTO identity.teams(name, description, overflow_minutes, created_at) VALUES ('CSKH (mẫu)', 'Nhóm chăm sóc khách hàng — dữ liệu mẫu', 0, now_u) RETURNING id INTO t_cs;
  INSERT INTO identity.teams(name, description, overflow_minutes, created_at) VALUES ('Kinh doanh (mẫu)', 'Nhóm kinh doanh — dữ liệu mẫu', 0, now_u) RETURNING id INTO t_sale;

  INSERT INTO identity.users(email, name, password_hash, role, active, created_at, accept_chats, team_id, max_chats, presence, presence_since, presence_at)
  VALUES ('lan.nguyen@demo.omini.vn', 'Nguyễn Thị Lan', hash, 'leader', true, now_u - interval '200 days', false, t_cs, 5, 'online', today_u + interval '8 hours', now_u)
  RETURNING id INTO boss;
  FOR i IN 1..5 LOOP
    nm := (ARRAY['Trần Minh Đức','Lê Thu Hà','Phạm Quốc Huy','Võ Ngọc Anh','Đặng Hải Yến'])[i];
    INSERT INTO identity.users(email, name, password_hash, role, active, created_at, accept_chats, team_id, max_chats, presence, presence_reason, presence_since, presence_at, last_assigned_at, last_reply_at)
    VALUES (pg_temp.slug(nm) || '@demo.omini.vn', nm, hash, 'sales', true, now_u - make_interval(days => 120 + i * 20), true,
            CASE WHEN i <= 3 THEN t_cs ELSE t_sale END, 5,
            (ARRAY['online','online','busy','online','offline'])[i], CASE WHEN i = 3 THEN 'Nghỉ giải lao' END,
            CASE WHEN i = 3 THEN now_u - interval '9 minutes' WHEN i = 5 THEN now_u - interval '40 minutes' ELSE today_u + interval '8 hours' END,
            now_u, now_u - make_interval(mins => i * 7), now_u - make_interval(mins => i * 5))
    RETURNING id INTO a;
    ag := ag || a;
    -- nhật ký trạng thái hôm nay: làm việc → nghỉ trưa → làm việc tiếp
    t0 := GREATEST(today_u + interval '8 hours', now_u - interval '10 hours');
    IF t0 > now_u - interval '20 minutes' THEN t0 := now_u - interval '20 minutes'; END IF;
    t1 := t0 + (now_u - t0) * 0.45; t2 := t0 + (now_u - t0) * 0.55;
    INSERT INTO identity.presence_logs(user_id, status, reason, started_at, ended_at, source) VALUES
      (a, 'online', NULL, t0, t1, 'user'), (a, 'busy', 'Nghỉ trưa', t1, t2, 'user');
    IF i = 3 THEN
      INSERT INTO identity.presence_logs(user_id, status, reason, started_at, ended_at, source) VALUES
        (a, 'online', NULL, t2, now_u - interval '9 minutes', 'user'), (a, 'busy', 'Nghỉ giải lao', now_u - interval '9 minutes', NULL, 'user');
    ELSIF i = 5 THEN
      INSERT INTO identity.presence_logs(user_id, status, reason, started_at, ended_at, source) VALUES
        (a, 'online', NULL, t2, now_u - interval '40 minutes', 'user'), (a, 'offline', NULL, now_u - interval '40 minutes', NULL, 'logout');
    ELSE
      INSERT INTO identity.presence_logs(user_id, status, reason, started_at, ended_at, source) VALUES (a, 'online', NULL, t2, NULL, 'user');
    END IF;
  END LOOP;

  -- ============================================================ khách hàng
  FOR i IN 1..45 LOOP
    is_vip := random() < 0.14;
    IF random() < 0.55 THEN
      nm := companies[1 + (i % array_length(companies, 1))]; IF i > array_length(companies, 1) THEN nm := nm || ' — CN ' || pg_temp.pick(ARRAY['Hà Nội','Đà Nẵng','Cần Thơ','Hải Phòng']); END IF;
      ph := pg_temp.phone();
      INSERT INTO crm.customers(name, kind, phone, email, company, address, source, tags, note, owner_id, created_at, vip)
      VALUES (nm, 'company', ph, 'lienhe' || i || '@demo.omini.vn', nm, pg_temp.pick(districts), pg_temp.pick(sources),
              pg_temp.pick(ARRAY['doanh nghiệp','khách sỉ','đối tác','doanh nghiệp, ưu tiên']), 'Người liên hệ: ' || pg_temp.person(),
              pg_temp.pick_i(ag), now_u - make_interval(days => pg_temp.rnd(5, 400)), is_vip) RETURNING id INTO vid;
    ELSE
      nm := pg_temp.person(); ph := pg_temp.phone();
      INSERT INTO crm.customers(name, kind, phone, email, company, address, source, tags, note, owner_id, created_at, vip)
      VALUES (nm, 'person', ph, pg_temp.slug(nm) || i || '@demo.omini.vn', NULL, pg_temp.pick(districts), pg_temp.pick(sources),
              pg_temp.pick(ARRAY['khách lẻ','khách quen','mua lại','']), NULL, pg_temp.pick_i(ag), now_u - make_interval(days => pg_temp.rnd(5, 400)), is_vip) RETURNING id INTO vid;
    END IF;
    cust := cust || vid; cust_ph := cust_ph || ph; cust_nm := cust_nm || nm; cust_vip := cust_vip || is_vip;
  END LOOP;

  -- ============================================================ khách tiềm năng
  FOR i IN 1..70 LOOP
    nm := pg_temp.person(); ph := pg_temp.phone(); r := random();
    st := CASE WHEN r < 0.25 THEN 'new' WHEN r < 0.50 THEN 'contacted' WHEN r < 0.70 THEN 'qualified' WHEN r < 0.85 THEN 'lost' ELSE 'converted' END;
    -- ~1/3 tạo trong tháng này để có "khách tiềm năng mới trong tháng"
    t0 := CASE WHEN i % 3 = 0 THEN GREATEST(date_trunc('month', vn) - interval '7 hours', now_u - make_interval(days => pg_temp.rnd(0, 25)))
               ELSE now_u - make_interval(days => pg_temp.rnd(1, 150)) END;
    INSERT INTO crm.leads(name, phone, email, company, source, need, status, score, owner_id, created_at)
    VALUES (nm, ph, pg_temp.slug(nm) || i || '@demo.omini.vn', CASE WHEN random() < 0.4 THEN pg_temp.pick(companies) END, pg_temp.pick(sources),
            pg_temp.pick(needs), st, CASE WHEN random() < 0.6 THEN pg_temp.rnd(25, 95) END, pg_temp.pick_i(ag), t0) RETURNING id INTO vid;
    lead := lead || vid; lead_ph := lead_ph || ph; lead_nm := lead_nm || nm;
  END LOOP;

  -- ============================================================ cơ hội bán hàng (6 tháng, có doanh thu mỗi tháng)
  FOR i IN 1..55 LOOP
    r := random();
    st := CASE WHEN r < 0.36 THEN 'won' WHEN r < 0.50 THEN 'lost' WHEN r < 0.66 THEN 'prospect' WHEN r < 0.82 THEN 'proposal' ELSE 'negotiation' END;
    IF i <= 4 THEN st := 'won'; END IF;                               -- chắc chắn có doanh thu tháng này
    k := pg_temp.rnd(1, array_length(cust, 1));
    IF st IN ('won', 'lost') THEN
      t1 := CASE WHEN i <= 4 THEN GREATEST(date_trunc('month', vn) - interval '7 hours', now_u - make_interval(days => pg_temp.rnd(0, 20)))
                 ELSE now_u - make_interval(days => pg_temp.rnd(0, 175)) END;   -- ngày chốt
      t0 := t1 - make_interval(days => pg_temp.rnd(7, 45));
    ELSE
      t0 := now_u - make_interval(days => pg_temp.rnd(2, 60)); t1 := t0 + make_interval(days => pg_temp.rnd(0, 10));
      IF t1 > now_u THEN t1 := now_u; END IF;
    END IF;
    INSERT INTO crm.deals(title, customer_id, value, stage, close_date, note, owner_id, created_at, updated_at)
    VALUES (pg_temp.pick(products) || ' — ' || cust_nm[k], cust[k], round((8 + random() * 420))::numeric * 1000000, st,
            CASE WHEN st IN ('won','lost') THEN (t1 + interval '7 hours')::date ELSE (vn + make_interval(days => pg_temp.rnd(3, 45)))::date END,
            CASE WHEN st = 'lost' THEN pg_temp.pick(ARRAY['Khách chọn nhà cung cấp khác','Ngân sách chưa đủ','Tạm hoãn sang năm sau']) END,
            pg_temp.pick_i(ag), t0, t1);
  END LOOP;

  -- ============================================================ công việc
  FOR i IN 1..36 LOOP
    k := pg_temp.rnd(-6, 12);
    IF random() < 0.5 THEN x := pg_temp.rnd(1, array_length(cust, 1)); txt := 'customer'; vid := cust[x]; nm := cust_nm[x];
    ELSE x := pg_temp.rnd(1, array_length(lead, 1)); txt := 'lead'; vid := lead[x]; nm := lead_nm[x]; END IF;
    INSERT INTO crm.tasks(title, due_date, priority, done, related_type, related_id, owner_id, created_at)
    VALUES (pg_temp.pick(task_txt) || ' — ' || nm, (vn + make_interval(days => k))::date, pg_temp.pick(ARRAY['low','normal','normal','high']),
            k < -1 AND random() < 0.7, txt, vid, CASE WHEN i % 6 = 0 THEN boss ELSE ag[1 + i % 5] END, now_u - make_interval(days => pg_temp.rnd(1, 20)));
  END LOOP;

  -- ============================================================ hoạt động (dòng thời gian khách)
  FOR i IN 1..70 LOOP
    IF random() < 0.6 THEN x := pg_temp.rnd(1, array_length(cust, 1)); txt := 'customer'; vid := cust[x];
    ELSE x := pg_temp.rnd(1, array_length(lead, 1)); txt := 'lead'; vid := lead[x]; END IF;
    INSERT INTO crm.activities(kind, content, related_type, related_id, user_id, created_at)
    VALUES (pg_temp.pick(ARRAY['note','call','email','meeting']), pg_temp.pick(act_txt), txt, vid, pg_temp.pick_i(ag), pg_temp.at_day(pg_temp.rnd(0, 30)));
  END LOOP;

  -- ============================================================ hội thoại đa kênh: case, tin nhắn, phiếu, khảo sát (14 ngày)
  n := 0;
  FOR d IN REVERSE 13..0 LOOP
    FOR j IN 1..(CASE WHEN d = 0 THEN 16 WHEN extract(isodow FROM vn - make_interval(days => d)) = 7 THEN 3 ELSE pg_temp.rnd(7, 13) END) LOOP
      n := n + 1;
      ch := pg_temp.pick(chans);
      r := random(); c_id := NULL; l_id := NULL; is_vip := false;
      IF r < 0.55 THEN x := pg_temp.rnd(1, array_length(cust, 1)); c_id := cust[x]; nm := cust_nm[x]; ph := cust_ph[x]; is_vip := cust_vip[x];
      ELSIF r < 0.85 THEN x := pg_temp.rnd(1, array_length(lead, 1)); l_id := lead[x]; nm := lead_nm[x]; ph := lead_ph[x];
      ELSE nm := CASE WHEN ch = 'web' THEN 'Khách website #' || substr(md5(random()::text), 1, 4) ELSE pg_temp.person() END; ph := pg_temp.phone(); END IF;
      a := pg_temp.pick_i(ag);
      t0 := pg_temp.at_day(d);
      -- hôm nay: 5 case cuối còn mở (3 đang chờ nhận, 2 đang xử lý)
      open_case := d = 0 AND j > 11; in_queue := open_case AND j > 13;
      IF in_queue THEN t0 := now_u - make_interval(mins => pg_temp.rnd(2, 26)); END IF;
      t1 := t0 + make_interval(secs => CASE WHEN random() < 0.85 THEN pg_temp.rnd(15, 300) ELSE pg_temp.rnd(600, 1500) END);   -- nhận xử lý
      t2 := t1 + make_interval(secs => pg_temp.rnd(10, 150));                                                                       -- phản hồi đầu
      t3 := t2 + make_interval(mins => pg_temp.rnd(4, 55));                                                                          -- đóng case
      IF NOT open_case AND t3 > now_u THEN t3 := now_u - interval '1 minute'; END IF;
      IF open_case AND NOT in_queue AND t2 > now_u THEN t1 := now_u - interval '3 minutes'; t2 := now_u - interval '2 minutes'; END IF;
      nin := pg_temp.rnd(2, 5); nout := CASE WHEN in_queue THEN 0 ELSE pg_temp.rnd(2, 4) END;

      INSERT INTO omni.conversations(channel, external_user_id, name, customer_id, lead_id, owner_id, last_owner_id, last_text, last_message_at, unread, created_at,
                                     status, priority, vip, team_id, assigned_at, waiting_since, sla_due_at, first_response_at, contact)
      VALUES (ch, 'demo-' || ch || '-' || n, nm, c_id, l_id, CASE WHEN in_queue THEN NULL ELSE a END, CASE WHEN in_queue THEN NULL ELSE a END, '',
              t0, CASE WHEN in_queue THEN nin ELSE 0 END, t0, CASE WHEN open_case THEN 'open' ELSE 'closed' END, CASE WHEN is_vip THEN 2 ELSE 1 END, is_vip,
              t_cs, CASE WHEN in_queue THEN NULL ELSE t1 END, CASE WHEN in_queue THEN t0 END,
              CASE WHEN in_queue THEN t0 + CASE WHEN is_vip THEN interval '5 minutes' ELSE interval '15 minutes' END END,
              CASE WHEN in_queue THEN NULL ELSE t2 END,
              CASE WHEN ch = 'email' THEN pg_temp.slug(nm) || '@demo.omini.vn' WHEN ch IN ('web','messenger') THEN NULL ELSE ph END)
      RETURNING id INTO cid;
      INSERT INTO omni.conversation_sessions(conversation_id, seq, code, channel, opened_at, opened_by, agent_id, claimed_at, first_response_at,
                                             closed_at, closed_by_id, close_reason, msgs_in, msgs_out, transfers)
      VALUES (cid, 1, 'C' || cid || '-S1', ch, t0, 'customer', CASE WHEN in_queue THEN NULL ELSE a END, CASE WHEN in_queue THEN NULL ELSE t1 END,
              CASE WHEN in_queue THEN NULL ELSE t2 END, CASE WHEN open_case THEN NULL ELSE t3 END, CASE WHEN open_case THEN NULL ELSE a END,
              CASE WHEN open_case THEN NULL ELSE 'agent' END, nin, nout, CASE WHEN random() < 0.08 THEN 1 ELSE 0 END)
      RETURNING id INTO sid;
      UPDATE omni.conversations SET session_id = sid WHERE id = cid;

      -- tin nhắn: khách hỏi → nhân viên trả lời xen kẽ
      tm := t0;
      FOR k IN 1..GREATEST(nin, nout) LOOP
        IF k <= nin THEN
          txt := CASE WHEN k = 1 THEN pg_temp.pick(q_in) ELSE pg_temp.pick(q_more) END;
          INSERT INTO omni.messages(conversation_id, direction, text, external_id, status, created_at, session_id)
          VALUES (cid, 'in', txt, 'demo-' || cid || '-in' || k, 'ok', tm, sid);
          tm := CASE WHEN k = 1 AND NOT in_queue THEN t2 ELSE tm + make_interval(secs => pg_temp.rnd(20, 240)) END;
        END IF;
        IF k <= nout THEN
          txt := CASE WHEN k = nout AND NOT open_case THEN 'Cảm ơn anh/chị đã liên hệ, chúc anh/chị một ngày tốt lành!' ELSE pg_temp.pick(a_out) END;
          INSERT INTO omni.messages(conversation_id, direction, text, external_id, sender_user_id, status, created_at, session_id)
          VALUES (cid, 'out', txt, 'demo-' || cid || '-out' || k, a, 'ok', tm, sid);
          tm := tm + make_interval(secs => pg_temp.rnd(30, 300));
        END IF;
      END LOOP;
      UPDATE omni.conversations SET last_text = left(txt, 300), last_message_at = LEAST(tm, now_u) WHERE id = cid;

      IF NOT open_case THEN
        -- phiếu hỗ trợ khi đóng case
        r := random();
        res := CASE WHEN r < 0.78 THEN 'resolved' WHEN r < 0.88 THEN 'follow_up' WHEN r < 0.93 THEN 'escalated' WHEN r < 0.96 THEN 'unresolved' ELSE 'auto' END;
        IF res = 'auto' THEN UPDATE omni.conversation_sessions SET close_reason = 'auto_idle', closed_by_id = NULL WHERE id = sid; END IF;
        INSERT INTO omni.case_tickets(session_id, conversation_id, channel, agent_id, category, result, note, created_by, created_at)
        VALUES (sid, cid, ch, a, CASE WHEN res = 'auto' THEN NULL ELSE pg_temp.pick(cats) END, res,
                CASE WHEN res = 'auto' THEN 'Hệ thống tự đóng sau 24 giờ không có tương tác'
                     WHEN res = 'resolved' THEN pg_temp.pick(ARRAY['Đã tư vấn và gửi báo giá','Đã hướng dẫn khách xử lý','Khách đã nhận đủ thông tin','Đã xác nhận đơn hàng'])
                     ELSE pg_temp.pick(ARRAY['Hẹn gọi lại khách ngày mai','Chuyển bộ phận kỹ thuật kiểm tra','Chờ khách gửi thêm thông tin']) END,
                CASE WHEN res = 'auto' THEN NULL ELSE a END, t3)
        RETURNING id INTO vid;
        UPDATE omni.case_tickets SET code = 'PH-' || to_char(t3 + interval '7 hours', 'YYMMDD') || '-' || lpad(vid::text, 5, '0') WHERE id = vid;
        -- khảo sát hài lòng
        IF res <> 'auto' AND random() < 0.85 THEN
          r := random();
          INSERT INTO omni.surveys(token, session_id, conversation_id, channel, agent_id, sent_at, send_status, score, comment, answered_at, answered_via)
          SELECT substr(md5(random()::text || cid), 1, 24), sid, cid, ch, a, t3 + interval '10 seconds', 'ok', s,
                 CASE WHEN s IS NOT NULL AND random() < 0.4 THEN CASE WHEN s >= 4 THEN pg_temp.pick(comments) ELSE 'Cần cải thiện thời gian phản hồi' END END,
                 CASE WHEN s IS NOT NULL THEN LEAST(t3 + make_interval(mins => pg_temp.rnd(1, 90)), now_u) END,
                 CASE WHEN s IS NOT NULL THEN pg_temp.pick(ARRAY['widget','reply']) END
          FROM (SELECT CASE WHEN random() < 0.35 THEN NULL WHEN r < 0.56 THEN 5 WHEN r < 0.84 THEN 4 WHEN r < 0.94 THEN 3 WHEN r < 0.97 THEN 2 ELSE 1 END AS s) z;
        END IF;
      END IF;
    END LOOP;
  END LOOP;

  -- ============================================================ cuộc gọi (30 ngày)
  n := 0;
  FOR d IN REVERSE 29..0 LOOP
    FOR j IN 1..(CASE WHEN extract(isodow FROM vn - make_interval(days => d)) = 7 THEN 2 WHEN d = 0 THEN 9 ELSE pg_temp.rnd(7, 13) END) LOOP
      n := n + 1;
      r := random(); c_id := NULL; l_id := NULL; nm := NULL;
      IF r < 0.5 THEN x := pg_temp.rnd(1, array_length(cust, 1)); c_id := cust[x]; ph := cust_ph[x]; nm := cust_nm[x];
      ELSIF r < 0.82 THEN x := pg_temp.rnd(1, array_length(lead, 1)); l_id := lead[x]; ph := lead_ph[x]; nm := lead_nm[x];
      ELSE ph := pg_temp.phone(); END IF;
      k := pg_temp.rnd(1, 5); a := ag[k];
      t0 := pg_temp.at_day(d);
      IF random() < 0.58 THEN   -- gọi đến
        r := random(); res := CASE WHEN r < 0.83 THEN 'answered' ELSE 'missed' END;
        x := CASE WHEN res = 'answered' THEN pg_temp.rnd(2, 18) ELSE pg_temp.rnd(15, 40) END;      -- giây đổ chuông
        INSERT INTO voice.calls(linkedid, direction, state, result, phone, caller_name, did, extension, agent_id, ringing_exts, queue,
                                started_at, answered_at, ended_at, ring_sec, talk_sec, hangup_cause, customer_id, lead_id, updated_at)
        VALUES ('demo-' || n, 'in', 'ended', res, ph, nm, '19001234', CASE WHEN res = 'answered' THEN ext[k] END, CASE WHEN res = 'answered' THEN a END,
                CASE WHEN res = 'missed' THEN '201,202,203' END, CASE WHEN random() < 0.4 THEN 'cskh' END,
                t0, CASE WHEN res = 'answered' THEN t0 + make_interval(secs => x) END, t0 + make_interval(secs => x) + CASE WHEN res = 'answered' THEN make_interval(secs => pg_temp.rnd(40, 540)) ELSE interval '0' END,
                x, 0, CASE WHEN res = 'answered' THEN 'Normal Clearing' ELSE 'No Answer' END, c_id, l_id, t0)
        RETURNING id INTO vid;
      ELSE                      -- gọi đi
        r := random(); res := CASE WHEN r < 0.68 THEN 'answered' WHEN r < 0.86 THEN 'noanswer' WHEN r < 0.94 THEN 'busy' ELSE 'failed' END;
        x := CASE WHEN res = 'answered' THEN pg_temp.rnd(4, 20) WHEN res = 'noanswer' THEN pg_temp.rnd(25, 45) ELSE pg_temp.rnd(1, 6) END;
        INSERT INTO voice.calls(linkedid, direction, state, result, phone, caller_name, extension, agent_id, started_at, answered_at, ended_at,
                                ring_sec, talk_sec, hangup_cause, customer_id, lead_id, created_by, updated_at)
        VALUES ('demo-' || n, 'out', 'ended', res, ph, nm, ext[k], a, t0, CASE WHEN res = 'answered' THEN t0 + make_interval(secs => x) END,
                t0 + make_interval(secs => x) + CASE WHEN res = 'answered' THEN make_interval(secs => pg_temp.rnd(30, 720)) ELSE interval '0' END,
                x, 0, CASE res WHEN 'answered' THEN 'Normal Clearing' WHEN 'busy' THEN 'User busy' WHEN 'failed' THEN 'Unallocated number' ELSE 'No Answer' END,
                c_id, l_id, a, t0)
        RETURNING id INTO vid;
      END IF;
      UPDATE voice.calls SET talk_sec = CASE WHEN answered_at IS NOT NULL THEN extract(epoch FROM ended_at - answered_at)::int ELSE 0 END,
                             ended_at = LEAST(ended_at, now_u), updated_at = LEAST(ended_at, now_u),
                             note = CASE WHEN random() < 0.12 THEN pg_temp.pick(ARRAY['Khách hẹn gọi lại sau 15h','Đã chốt lịch demo','Khách hỏi giá gói Pro','Cần gửi báo giá qua Zalo']) END
      WHERE id = vid;
      IF (c_id IS NOT NULL OR l_id IS NOT NULL) AND random() < 0.3 THEN
        INSERT INTO crm.activities(kind, content, related_type, related_id, user_id, created_at)
        SELECT 'call', CASE c.direction WHEN 'in' THEN 'Cuộc gọi đến' ELSE 'Gọi đi' END || ' · ' ||
                       CASE WHEN c.result = 'answered' THEN lpad((c.talk_sec / 60)::text, 2, '0') || ':' || lpad((c.talk_sec % 60)::text, 2, '0')
                            ELSE CASE c.result WHEN 'missed' THEN 'gọi nhỡ' WHEN 'busy' THEN 'máy bận' WHEN 'failed' THEN 'không liên lạc được' ELSE 'không nghe máy' END END,
               CASE WHEN c_id IS NOT NULL THEN 'customer' ELSE 'lead' END, COALESCE(c_id, l_id), c.agent_id, c.ended_at
        FROM voice.calls c WHERE c.id = vid;
      END IF;
    END LOOP;
  END LOOP;

  RAISE NOTICE 'Đã tạo dữ liệu mẫu: 6 nhân viên, % khách hàng, % khách tiềm năng, % hội thoại, % cuộc gọi',
    array_length(cust, 1), array_length(lead, 1),
    (SELECT count(*) FROM omni.conversations WHERE external_user_id LIKE 'demo-%'), (SELECT count(*) FROM voice.calls WHERE linkedid LIKE 'demo-%');
END $$;

-- ---------------------------------------------------------------- TELESALE: 3 chiến dịch mẫu (mã DEMO-xx), ~900 khách, ~2.000 lần gọi 14 ngày
DO $$
DECLARE
  ag int[] := ARRAY(SELECT id FROM identity.users WHERE email LIKE '%@demo.omini.vn' ORDER BY id);
  camp int; cname text; ccode text; cstatus text; ncont int; ci int; k int; nmax int;
  cid int; agent int; t timestamp; res text; r float; cb timestamp; amt numeric; prod text; src text; hr int;
  srcs text[] := ARRAY['Data KH tiết kiệm đáo hạn','Data đối tác bảo hiểm','Đăng ký trên website','Khách cũ 2025'];
  prods text[] := ARRAY['Thẻ tín dụng Platinum','Thẻ tín dụng Classic','Vay tiêu dùng','Bảo hiểm nhân thọ'];
  vn_today date := (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date; now_u timestamp := pg_temp.utc_now();
  last_res text; n_att int; next_at timestamp;
BEGIN
  IF array_length(ag, 1) IS NULL THEN RETURN; END IF;
  FOR ci IN 1..3 LOOP
    cname := (ARRAY['Bán chéo thẻ tín dụng – KH tiết kiệm (mẫu)','Gia hạn hợp đồng bảo hiểm Q1 (mẫu)','Khảo sát hài lòng sau giao dịch (mẫu)'])[ci];
    ccode := 'DEMO-0' || ci; cstatus := (ARRAY['running','running','ended'])[ci]; ncont := (ARRAY[420, 300, 180])[ci];
    INSERT INTO sales.campaigns(code, name, description, status, start_date, end_date, members, script, fields, max_attempts, retry_minutes, reclaim_days, daily_cap, call_from, call_to, skip_sunday, created_at, updated_at)
    VALUES (ccode, cname, 'Chiến dịch mẫu để xem báo cáo telesale', cstatus, vn_today - 20, CASE WHEN ci = 3 THEN vn_today - 1 END, array_to_string(ag, ','),
      E'Chào anh/chị, em gọi từ ...\n\nXác minh thông tin khách hàng\n\nGiới thiệu ưu đãi\n\nChốt và hẹn bước tiếp theo',
      '["Sản phẩm hiện có","Hạn mức đề xuất","Ngày đáo hạn"]', 3, 180, 3, 0, '08:00', '20:00', true, now_u - interval '20 days', now_u)
    RETURNING id INTO camp;
    FOR k IN 1..ncont LOOP
      agent := ag[1 + (k % array_length(ag, 1))];
      src := srcs[1 + floor(random() * 4)::int];
      INSERT INTO sales.contacts(campaign_id, name, phone, phone_tail, external_id, source, data, agent_id, assigned_at, state, attempts, created_at, updated_at)
      VALUES (camp, pg_temp.person(), '09' || lpad(((ci * 10000000 + k * 7919) % 100000000)::text, 8, '0'), right('09' || lpad(((ci * 10000000 + k * 7919) % 100000000)::text, 8, '0'), 9),
        'CIF' || (200000 + ci * 1000 + k), src,
        json_build_object('Sản phẩm hiện có', pg_temp.pick(ARRAY['Tiết kiệm 12 tháng','Tài khoản thanh toán','Thẻ ghi nợ']), 'Hạn mức đề xuất', (pg_temp.rnd(2, 20) * 10000000)::text,
          'Ngày đáo hạn', to_char(vn_today + pg_temp.rnd(5, 90), 'DD/MM/YYYY'))::text,
        agent, now_u - interval '15 days', 'new', 0, now_u - interval '20 days', now_u)
      RETURNING id INTO cid;
      IF random() < (CASE WHEN ci = 3 THEN 0.95 ELSE 0.72 END) THEN
        -- chuỗi cuộc gọi tới số này
        t := pg_temp.at_day(pg_temp.rnd(1, 13)); n_att := 0; last_res := NULL; next_at := NULL; cb := NULL;
        LOOP
          n_att := n_att + 1;
          hr := extract(hour FROM t + interval '7 hours')::int;
          r := random() + CASE WHEN hr IN (11, 12, 13) THEN 0.12 ELSE 0 END + CASE WHEN src = 'Data đối tác bảo hiểm' THEN 0.08 WHEN src = 'Đăng ký trên website' THEN -0.1 ELSE 0 END;
          res := CASE WHEN r < 0.30 THEN 'noanswer' WHEN r < 0.38 THEN 'busy' WHEN r < (CASE WHEN src = 'Data đối tác bảo hiểm' THEN 0.50 ELSE 0.43 END) THEN 'wrong'
                      WHEN r < 0.56 THEN 'callback' WHEN r < 0.70 THEN 'interested' WHEN r < 0.80 THEN 'won' WHEN r < 0.96 THEN 'rejected' ELSE 'dnc' END;
          IF ci = 3 AND res = 'won' THEN res := 'interested'; END IF;
          cb := CASE WHEN res = 'callback' THEN t + make_interval(hours => pg_temp.rnd(2, 48)) END;
          amt := CASE WHEN res = 'won' THEN pg_temp.rnd(5, 120) * 1000000 END;
          prod := CASE WHEN res = 'won' THEN prods[1 + floor(random() * 4)::int] END;
          INSERT INTO sales.attempts(campaign_id, contact_id, agent_id, result, note, callback_at, talk_sec, attempt_no, connected, amount, product, day_vn, hour_vn, created_at)
          VALUES (camp, cid, agent, res, CASE WHEN res IN ('callback','interested','won') THEN pg_temp.pick(ARRAY['Khách quan tâm, cần trao đổi thêm','Hỏi lãi suất / phí thường niên','Đồng ý mở thẻ','Hẹn gọi lại khi rảnh']) END,
            cb, CASE WHEN res IN ('noanswer','busy','wrong') THEN 0 ELSE pg_temp.rnd(45, 420) END, n_att, res NOT IN ('noanswer','busy','wrong'), amt, prod,
            (t + interval '7 hours')::date, extract(hour FROM t + interval '7 hours')::smallint, t);
          last_res := res;
          EXIT WHEN res NOT IN ('noanswer','busy','callback') OR n_att >= 4;
          next_at := CASE WHEN res = 'callback' THEN cb + make_interval(mins => CASE WHEN random() < 0.7 THEN pg_temp.rnd(-10, 12) ELSE pg_temp.rnd(20, 240) END)
                          ELSE t + make_interval(hours => pg_temp.rnd(3, 30)) END;
          IF next_at > now_u - interval '10 minutes' OR random() < 0.12 THEN
            IF res = 'callback' THEN cb := cb; END IF;
            EXIT;
          END IF;
          t := next_at;
        END LOOP;
        UPDATE sales.contacts SET attempts = n_att, last_result = last_res, last_call_at = t,
          state = CASE WHEN last_res = 'dnc' THEN 'dnc' WHEN last_res = 'callback' THEN 'callback' WHEN last_res IN ('noanswer','busy') AND n_att < 3 THEN 'retry' ELSE 'done' END,
          next_call_at = CASE WHEN last_res = 'callback' THEN cb WHEN last_res IN ('noanswer','busy') AND n_att < 3 THEN t + interval '3 hours' END, updated_at = t
        WHERE id = cid;
      END IF;
    END LOOP;
    INSERT INTO sales.daily_stats(day, campaign_id, agent_id, attempts, connected, first_touch, noanswer, busy, wrong, callback, interested, won, rejected, dnc, talk_sec, amount, updated_at)
    SELECT day_vn, campaign_id, coalesce(agent_id, 0), count(*), count(*) FILTER (WHERE connected), count(*) FILTER (WHERE attempt_no = 1),
      count(*) FILTER (WHERE result = 'noanswer'), count(*) FILTER (WHERE result = 'busy'), count(*) FILTER (WHERE result = 'wrong'), count(*) FILTER (WHERE result = 'callback'),
      count(*) FILTER (WHERE result = 'interested'), count(*) FILTER (WHERE result = 'won'), count(*) FILTER (WHERE result = 'rejected'), count(*) FILTER (WHERE result = 'dnc'),
      coalesce(sum(talk_sec), 0), coalesce(sum(amount), 0), now_u
    FROM sales.attempts WHERE campaign_id = camp GROUP BY day_vn, campaign_id, coalesce(agent_id, 0);
  END LOOP;
  RAISE NOTICE 'Telesale mẫu: % chiến dịch, % khách, % lần gọi',
    (SELECT count(*) FROM sales.campaigns WHERE code LIKE 'DEMO-%'),
    (SELECT count(*) FROM sales.contacts WHERE campaign_id IN (SELECT id FROM sales.campaigns WHERE code LIKE 'DEMO-%')),
    (SELECT count(*) FROM sales.attempts WHERE campaign_id IN (SELECT id FROM sales.campaigns WHERE code LIKE 'DEMO-%'));
END $$;

COMMIT;
