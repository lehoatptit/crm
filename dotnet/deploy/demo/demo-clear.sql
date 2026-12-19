-- OMINI-CRM — XÓA DỮ LIỆU MẪU (chỉ xóa đúng những gì demo-data.sql tạo ra, dữ liệu thật giữ nguyên)
-- Nhận diện dữ liệu mẫu:
--   • nhân viên mẫu:            email đuôi @demo.omini.vn
--   • khách hàng / tiềm năng:   email đuôi @demo.omini.vn
--   • hội thoại:                external_user_id bắt đầu bằng "demo-"
--   • cuộc gọi:                 linkedid bắt đầu bằng "demo-"
--   • nhóm:                     tên kết thúc bằng "(mẫu)"
--   • chiến dịch telesale:      mã bắt đầu bằng "DEMO-"
\set ON_ERROR_STOP on
BEGIN;

CREATE TEMP TABLE demo_u  ON COMMIT DROP AS SELECT id FROM identity.users  WHERE email LIKE '%@demo.omini.vn';
CREATE TEMP TABLE demo_c  ON COMMIT DROP AS SELECT id FROM crm.customers   WHERE email LIKE '%@demo.omini.vn';
CREATE TEMP TABLE demo_l  ON COMMIT DROP AS SELECT id FROM crm.leads       WHERE email LIKE '%@demo.omini.vn';
CREATE TEMP TABLE demo_cv ON COMMIT DROP AS SELECT id FROM omni.conversations WHERE external_user_id LIKE 'demo-%';

DELETE FROM omni.messages              WHERE conversation_id IN (SELECT id FROM demo_cv);
DELETE FROM omni.surveys               WHERE conversation_id IN (SELECT id FROM demo_cv);
DELETE FROM omni.case_tickets          WHERE conversation_id IN (SELECT id FROM demo_cv);
DELETE FROM omni.conversation_sessions WHERE conversation_id IN (SELECT id FROM demo_cv);
DELETE FROM omni.conversations         WHERE id IN (SELECT id FROM demo_cv);
DELETE FROM voice.calls                WHERE linkedid LIKE 'demo-%';
DO $$ BEGIN
  IF to_regclass('sales.campaigns') IS NOT NULL THEN
    DELETE FROM sales.attempts    WHERE campaign_id IN (SELECT id FROM sales.campaigns WHERE code LIKE 'DEMO-%');
    DELETE FROM sales.contacts    WHERE campaign_id IN (SELECT id FROM sales.campaigns WHERE code LIKE 'DEMO-%');
    DELETE FROM sales.daily_stats WHERE campaign_id IN (SELECT id FROM sales.campaigns WHERE code LIKE 'DEMO-%');
    DELETE FROM sales.campaigns   WHERE code LIKE 'DEMO-%';
  END IF;
END $$;

DELETE FROM crm.activities WHERE (related_type = 'customer' AND related_id IN (SELECT id FROM demo_c))
                              OR (related_type = 'lead' AND related_id IN (SELECT id FROM demo_l))
                              OR user_id IN (SELECT id FROM demo_u);
DELETE FROM crm.tasks      WHERE (related_type = 'customer' AND related_id IN (SELECT id FROM demo_c))
                              OR (related_type = 'lead' AND related_id IN (SELECT id FROM demo_l))
                              OR owner_id IN (SELECT id FROM demo_u);
DELETE FROM crm.deals      WHERE customer_id IN (SELECT id FROM demo_c) OR owner_id IN (SELECT id FROM demo_u);
DELETE FROM crm.customers  WHERE id IN (SELECT id FROM demo_c);
DELETE FROM crm.leads      WHERE id IN (SELECT id FROM demo_l);

DELETE FROM identity.presence_logs WHERE user_id IN (SELECT id FROM demo_u);
DELETE FROM omni.internal_messages WHERE user_id IN (SELECT id FROM demo_u);
DELETE FROM omni.internal_reads    WHERE user_id IN (SELECT id FROM demo_u);
DELETE FROM voice.extensions       WHERE user_id IN (SELECT id FROM demo_u);
-- hội thoại thật lỡ được giao cho nhân viên mẫu (khi đang có dữ liệu mẫu) → trả về hàng chờ
UPDATE omni.conversations SET owner_id = NULL WHERE owner_id IN (SELECT id FROM demo_u);
DELETE FROM identity.users  WHERE id IN (SELECT id FROM demo_u);
DELETE FROM identity.teams  WHERE name LIKE '%(mẫu)';

COMMIT;
