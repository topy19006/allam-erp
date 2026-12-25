-- ٠٠٠٧: عدّاد توقيع لكل ترخيص (منع إعادة استخدام رد قديم).
-- كل رد موقّع بياخد رقم أكبر من اللي قبله، والرقم ده جوه الحمولة الموقّعة.
-- البرنامج بيرفض أي مظروف رقمه أقل من أو يساوي آخر رقم قبله — فمظروف قديم
-- محفوظ عند العميل (replay) مش هينفع يرجّعه لحالة سابقة.

ALTER TABLE licenses ADD COLUMN sign_counter INTEGER NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS idx_devices_last_seen ON devices (last_seen_at);
