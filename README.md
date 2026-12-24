# ALLAM ERP

نظام إدارة عربي (RTL) لمشروع ملابس وطباعة سلك سكرين، يعمل على ويندوز داخل شبكة محلية دون إنترنت.

- **التقنية:** .NET 8 · WPF + MVVM (CommunityToolkit.Mvvm) · EF Core 8 للكتابة · Dapper للتقارير · SQL Server Express · QuestPDF · ClosedXML.
- **الطبقات:** `AllamErp.Shared` ← `AllamErp.Domain` ← `AllamErp.Application` ← `AllamErp.Infrastructure` ← `AllamErp.Wpf`.
- **البناء:** على GitHub Actions `windows-latest` (WPF لا يُبنى على لينكس). كل تعديل يجب أن يمر بـ CI أخضر.
- **الحساب المالي:** `decimal` فقط. فلوس `DECIMAL(18,4)`، كميات `DECIMAL(18,3)`. كل الحسابات في `Domain` وليس في الواجهة.
- **الترخيص:** RSA-2048، التطبيق يحتوي المفتاح العام فقط.

## التشغيل

1. أنشئ قاعدة `AllamErp` على SQL Server Express (أو دع البرنامج ينشئها).
2. اضبط سلسلة الاتصال في `appsettings.json` (أو عبر متغير البيئة `ALLAM_ERP_CONNECTION`).
3. أول دخول: المستخدم `admin` من غير كلمة سر معروفة — البرنامج بيطلب منك تعيّن كلمة سر المدير عند أول تشغيل،
   وبعدها بتدخل بيها. مفيش كلمة سر افتراضية ثابتة في الكود.

## المستندات

`docs/Architecture.md` · `docs/ERD-Reconciliation.md` · `docs/CostingFormulas.md` · `docs/OpenDecisions.md` · `docs/AcceptanceChecklist.md` · `docs/Runbook-*.md` · `docs/PhaseReports/`

## ملاحظات ترخيص ونسخ لازم تتعرف قبل البيع

### QuestPDF
البرنامج بيستخدم QuestPDF لكل الطباعة (السندات، الورق المطبوع، التقارير). الكود بيظبط
`QuestPDF.Settings.License = LicenseType.Community` — ده **إعداد تقني**، مش إقرار إن المشروع مؤهل
للنسخة المجتمعية. قبل توزيع البرنامج على شركات لازم يتحدد الأساس اللي إحنا مؤهلين بيه فعلاً، ويتسجل هنا.

- شروط النسخة المجتمعية: https://questpdf.com/license/community.html
- دليل الترخيص: https://www.questpdf.com/license/guide.html

الحالة الحالية: **مفتوح** — محتاج تأكيد من صاحب المنتج قبل أول توزيع تجاري.

### ملفات المستخدم خارج قاعدة البيانات
الرسمات (`Documents/AllamERP/designs`) والمرفقات (`attachments`) والطبوعات (`prints`) ملفات على القرص،
مش صفوف في قاعدة البيانات. نسخة قاعدة البيانات لوحدها بتحفظ الصفوف وتضيّع الملفات.

- `BackupService` بيضغط المجلدات دي في `allam-assets_<التاريخ>.zip` جانب نسخة القاعدة.
- الاستعادة لازم تشمل ملف الـzip ده قبل ما أي رسمة أو مرفق يتفتح.
- فيه اختبار في البوابة (`--design-backup-test`) بيتأكد إن رسمتين مربوطين بأمر بيرجعوا بنفس البصمة
  والربط بعد الاسترجاع على بروفايل نظيف.
