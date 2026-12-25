-- ٠٠٠٦: تفعيل النسخة الجديدة (AllamErp / WPF) بسيريال سحابي.
-- العمودين دول بيخلّوا اللوحة تفرّق بين جهاز النسخة القديمة (Electron) وجهاز النسخة الجديدة،
-- وبيورّوا آخر IP اتصل منه الجهاز في تفاصيل العميل.

ALTER TABLE devices ADD COLUMN platform TEXT;
ALTER TABLE devices ADD COLUMN last_ip TEXT;

CREATE INDEX IF NOT EXISTS idx_devices_platform ON devices (platform);
