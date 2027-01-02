# الفاتورة الإلكترونية المصرية (ETA)

بناء مستند الفاتورة بالمواصفة الرسمية، توقيعه بشهادة eSeal، رفعه لمنظومة مصلحة الضرائب المصرية
(اختبار أو إنتاج)، ومتابعة حالته لحد ما تبقى «سليمة» أو «مرفوضة» مع أسباب الرفض.

## المصادر الرسمية اللي اتبنى عليها الشغل

- مستند الفاتورة v1.0 (كل الحقول وأنواعها): https://sdk.invoicing.eta.gov.eg/documents/invoice-v1-0/
- تسجيل الدخول (OAuth2 client credentials): https://sdk.invoicing.eta.gov.eg/api/01-login-as-taxpayer-system/
- رفع المستندات: https://sdk.invoicing.eta.gov.eg/einvoicingapi/01-submit-documents/
- متابعة الإرسال: https://sdk.invoicing.eta.gov.eg/einvoicingapi/09-get-submission/
- تفاصيل المستند وحالة الفحص: https://sdk.invoicing.eta.gov.eg/einvoicingapi/11-get-document-details/
- النسخة القانونية (canonical): https://sdk.invoicing.eta.gov.eg/document-serialization-approach/
- التوقيع (CAdES-BES): https://sdk.invoicing.eta.gov.eg/signature-creation/
- قواعد الفحص والمعادلات: https://sdk.invoicing.eta.gov.eg/document-validation-rules/
- أكواد النشاط / الوحدات / أنواع الضريبة: `https://sdk.invoicing.eta.gov.eg/codes/…`
  (كود نشاط الطباعة 1811، والخدمات المرتبطة بالطباعة 1812)

## البيئات

| البيئة | تسجيل الدخول | الواجهات |
| --- | --- | --- |
| اختبار (preprod) | `https://id.preprod.eta.gov.eg` | `https://api.preprod.invoicing.eta.gov.eg` |
| إنتاج | `https://id.eta.gov.eg` | `https://api.invoicing.eta.gov.eg` |

العناوين دي افتراضية حسب البيئة المختارة، وينفع تتغيّر من الإعدادات (`Integration.Eta.IdentityBaseUrl`
و `Integration.Eta.ApiBaseUrl`) لو ETA غيّرتهم.

## المسار الكامل

1. **بناء المستند** (`EtaDocumentBuilder`) من الفاتورة نفسها: المُصدر من الإعدادات، المستلم من بيانات
   العميل، والبنود من سطور الفاتورة + بند للإضافات لو موجودة.
2. **النسخة القانونية** (`EtaCanonicalizer`): أسماء كابيتال بين تنصيص، القيم بنصها الخام، اسم المصفوفة
   مكرر قبل كل عنصر، وقسم `signatures` مستثنى.
3. **التوقيع** (`EtaSigner`): SHA-256 ثم CAdES-BES بالشهادة (signingTime + signingCertificateV2)،
   والنتيجة Base64 في `signatures[0].value`.
4. **الرفع** (`EtaApiClient.SubmitAsync`): توكن OAuth2 ثم `POST /api/v1.0/documentsubmissions/`.
   الرد 202 معناه «اتقبل للفحص» ومعاه `submissionUUID` و `acceptedDocuments[].uuid` — الـUUID ده هو
   اللي بيتخزن (مش UUID محلي).
5. **المتابعة** (`RefreshStatusAsync`): `GET /api/v1.0/documents/{uuid}/details` وقراءة
   `status` (`submitted` / `valid` / `invalid` / `rejected` / `cancelled`) وأسباب الفحص.

## التحويل من الفاتورة للمستند

| عند ETA | من البرنامج |
| --- | --- |
| `salesTotal` | الكمية × سعر الوحدة |
| `discount.amount` | خصم السطر + نصيبه من خصم الفاتورة |
| `netTotal` | صافي السطر بعد كل الخصومات |
| `taxableItems` | ضريبة القيمة المضافة على السطر (T1 + V009، أو V003/V004 للنسبة صفر) |
| `total` | صافي السطر + ضريبته |
| `totalSalesAmount` | مجموع `salesTotal` لكل البنود (+ بند الإضافات) |
| `totalDiscountAmount` | مجموع `discount.amount` |
| `netAmount` | مجموع `netTotal` = صافي الفاتورة |
| `taxTotals` | مجموع ضريبة البنود + ضريبة الإضافات |
| `totalAmount` | `netAmount` + `taxTotals` = إجمالي الفاتورة |

المعادلات دي هي نفسها اللي فاحص الحقول البسيط عند ETA بيتحقق منها، وأي فرق أكبر من قرش بيمنع الإرسال
برسالة عربية توضح الرقمين.

## الإعدادات المطلوبة من العميل

1. **رقم التسجيل الضريبي (RIN)** — ٩ إلى ١١ رقم، واسم الشركة كما هو مسجل، وكود النشاط (1811 للطباعة).
2. **العنوان المسجل**: المحافظة، المدينة، الشارع، رقم المبنى، وكود الفرع.
3. **Client ID / Client Secret** — من بوابة ETA بعد تسجيل الـERP.
4. **شهادة eSeal** — ملف PFX وكلمة سره، أو بصمة الشهادة في مخزن ويندوز (توكن). لازم الشهادة سارية
   واسمها فيه رقم التسجيل الضريبي، وإلا التوقيع بيترفض.
5. **أكواد الأصناف** — كل صنف له كود GS1 أو EGS مسجل عند ETA، ووحدة قياس من جدول ETA، ونوع ضريبة.
   الأصناف اللي من غير كود بتظهر في تاب «أكواد الأصناف» وبتتمنع من الإرسال.
6. **حد الرقم القومي** — ETA بتطلب الرقم القومي للعميل (شخص طبيعي) فوق حد معيّن. الحد ده بيتحدد من
   ETA ومش منشور في التوثيق، فبيتسجل في الإعدادات:
   - **الحد متسجل والمبلغ عدّاه** ⇒ المستند بيتوقف بسبب واضح (ETA بترفض المستند ده فعلاً).
   - **الحد مش متسجل** (الخانة فاضية) ⇒ تحذير في المستند، مش منع: المستند بيتبني وبيتبعت والمستخدم
     يقرر. القاعدة: الحد اللي ETA بتحدده ومش منشور مش يمنع مستند — بيسجّل تحذير.
   - **صفر مكتوب بإيد المستخدم** ⇒ إجباري على أي فاتورة (منع).

## اللي بيتغير عند الدمج (ملفات مشتركة — مش متلمسة في الباتش)

1. `DatabaseUpgradeService.CurrentVersion` من ٣ إلى ٤ — من غير كده القواعد الموجودة عند العملاء
   مش هتعمل الجداول الجديدة (`EtaDocuments` / `EtaSubmissionAttempts` / `EtaItemCodes`).
2. `ShellViewModel` — سطر واحد في مجموعة «الإعدادات» أو «تحليلات المالك»:
   `Screen("EtaInvoicing", "الفاتورة الإلكترونية")`.
3. `AppDbContext.OnModelCreating` (اختياري) — فهارس:
   `modelBuilder.Entity<EtaDocumentRecord>().HasIndex(d => d.InvoiceId).IsUnique();`
   `modelBuilder.Entity<EtaItemCode>().HasIndex(c => c.ItemId).IsUnique();`
   الكود بيشتغل من غيرهم، بس بيمنع تكرار السجل لكل فاتورة على مستوى قاعدة البيانات.
4. **الـmigration** — بيتولّد عند الدمج (`dotnet ef migrations add EtaInvoicing`).

## خارج نطاق الباتش

- **إشعارات ETA** (`/api/v1.0/...` notifications): ETA بتنادي على الـERP عند تغيّر الحالة. البرنامج
  حاليًا بيسأل بنفسه (`RefreshStatusAsync`)، والربط التلقائي محتاج endpoint عام على السيرفر.
- **الإشعار الدائن (Credit Note)**: الفاتورة المرتجعة بتتبعت كمستند `C` مربوط بالفاتورة الأصلية —
  الهيكل جاهز (`DocumentType`) بس التحويل من `CreditNote` محتاج شغل منفصل.
- **الإلغاء والرفض**: `POST /api/v1.0/documents/{uuid}/cancel` و `/reject` (نفس العميل، دوال زيادة).
