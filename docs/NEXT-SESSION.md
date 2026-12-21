# الجلسة الجاية — من أين نكمل (محدّث)

## الحالة الآن

- **SQLite مدعوم**: `Microsoft.EntityFrameworkCore.Sqlite` مضاف، و`AddAllamErpInfrastructure` بيختار الـprovider من الـconnection string (`Data Source=` بدون `Server=` = SQLite)، و`AppDbContext` بيولّد `RowVersion` بنفسه على SQLite، و`DocumentSequenceService` و`BackupService` ليهم مسار SQLite (`INSERT OR IGNORE` + `VACUUM INTO`)، و`EnsureCreated` أول تشغيل بدل migrations، والـdefault بقى `%LOCALAPPDATA%\AllamERP\allam.db`.
- الشكل: الهيدر «علام تكستايل»، شريط أدوات فوق العنوان، جدول بـ`Auto,*,Auto` وصف إجمالي في `Border` منفصل، خط Tajawal بمسار الملف، و«+» متغلّف بـLRM.
- أداة اللقطات بتصغّر تصميم 1440×900 داخل نافذة 1024×768 (LayoutTransform) فالصورة بتوريك التصميم كامل.
- عمود «العميل» اتصلح (كان `Width="*"` بيرجع العمود لآخر الجدول فاضي → بقى 220 ثابت).
- اختبارات SQLite جديدة (٥) في `SqliteSmokeTests`: إنشاء + seeding، داشبورد بيرجع أوامر بأسماء عملاء، مخزون ومبيعات، دفتر الأستاذ، وأرقام مستندات فريدة. CI أخضر بـ٨٨ اختبار.
- **الخط**: لسه مش متأكد بصرياً إن Tajawal بيتحمّل — أول حاجة في v3.
- tooltip الشارت: لسه مرسوم بـDrawingContext؛ المطلوب `Popup` (بند v3).
- شاشات المخزون/المبيعات/المشتريات/الحسابات: الـviewmodels موجودة لبعضها بس الشاشات نفسها placeholders — محتاجة ربط فعلي بـSQLite واختبار لكل واحدة (بند وظيفي لسه).
- **ممنوع** شغل شكل جديد لحد ما Main يبعت `v3-spec.md` ويوافق.


## أهم قرار جديد

**التطبيق لازم يشتغل من غير SQL Server.** المطلوب: **SQLite** (أو LocalDB كحد أدنى)، والـDB تتعمل لوحدها أول تشغيل.
ده أعلى أولوية وظيفية — النسخة الحالية مش هتشتغل على جهاز محمد.

خطوات SQLite:
1. إضافة `Microsoft.EntityFrameworkCore.Sqlite` في `Directory.Packages.props` + Infrastructure.
2. `UseSqlite` بدل `UseSqlServer` في `AddAllamErpInfrastructure` مع مسار `%LOCALAPPDATA%\AllamERP\allam.db`.
3. مراجعة ما يخص SQL Server فقط: `DocumentSequenceService` (Dapper + UPDLOCK/ROWLOCK)، `rowversion` (`byte[]` → SQLite مفيش rowversion؛ استخدم concurrency token على `RowVersion` مع `IsRowVersion` أو trigger)، `DECIMAL` (SQLite بيخزّن REAL — لازم تحويل صريح)، `BackupService` (CHECKSUM/VERIFYONLY).
4. migrations جديدة للـSQLite (مشتركة مع SqlServer مش هتشتغل) — اعمل provider-specific migrations أو احذف القديمة وابني جديدة.
5. اختبارات التكامل: SQLite in-memory أو ملف مؤقت بدل LocalDB.

## إصلاحات الشكل المطلوبة بالترتيب (من مراجعة محمد)

1. **القائمة الجانبية 240px دايماً** — شيل وضع الـcompact بالكامل، ولو الشاشة أضيق من 1100 يبقى سكرول أفقي. ممنوع إخفاء التنقل.
2. **البيانات**: الأوامر مش واصلة للاستعلامات (المبيعات 15,487 ظهرت، الأوامر صفر، الشارت فاضي). راجع seeding في `AllamErp.UiSnapshot` وتواريخه (21 ديسمبر 2026) وإن الاستعلامات بترجع صفوف قبل الرندر.
3. **الهيدر** من اليمين: اللوجو «AL» + «علام تكستايل» + السطر الصغير، بعدهم صندوق البحث (وسط، عريض)، بعدهم «+ جديد»، بعدهم الأيقونات، وأخيراً دائرة المستخدم على الشمال. يعني الهيدر بعرض الشاشة كامل والقائمة تحته.
4. **عنوان الصفحة** في سطر لوحده يمين، والسطر التوضيحي تحته، والأزرار (أمر تشغيل · تصدير · ديسمبر) على الشمال في نفس الصف.
5. **نصوص**: «أوامر شاغلة» → «أوامر شغالة». كارت «أوامر متأخرة» = «١+ تحتاج قرار اليوم»، كارت «أوامر شغالة» = «٣+ عن الأسبوع الماضي».
6. **الخط**: التأكد إن Tajawal بيتحمّل فعلاً (مضمّن في `Assets/Fonts` و`AppFont` على مستوى الـWindow).

## شغّال ومؤكد

- `main` أخضر (بناء + ٨٣ اختبار).
- توكنز مقيسة في `Theme/Tokens.xaml` + `docs/DESIGN-v2.md`، و`Theme/Controls.xaml`، `Theme/Motion.xaml`.
- داشبورد v2 كامل العناصر (KPI + sparkline، area chart، جدول أوامر + صف إجمالي، حالة فاضية، skeleton).
- شل RTL + أنيميشن (انتقال، hover، stagger، توست).
- أداة اللقطات: `PrintWindow` شغال، بتصوّر 1024×737 (سطح مكتب الـrunner)، والمحتوى ٧٧٪ مش فاضي.
  - **ملاحظة:** صورة `PrintWindow` بتطلع معكوسة أفقياً على الـrunner؛ اتعمل لها mirror قبل الإرسال. الأفضل نجرّب `CopyFromScreen` بعد `Show()+Activate()` على `(0,0,1024,768)`.
- نسخة self-contained single-file اتبنت واترفعت: https://gofile.io/d/tgie85p0 (68,283,390 بايت، MD5 `3eb6f0097a3036c562b3632362682c71`) — بس لسه محتاجة SQL Server.

## لسه

- المقارنة جنب لجنب مع v2 + الخطوط الحمرا + الفيديو ١٠ ثواني.
- الوضع الليلي (v2-05) كمفتاح theme.
- باقي الشاشات بعد موافقة محمد.
