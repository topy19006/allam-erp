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
