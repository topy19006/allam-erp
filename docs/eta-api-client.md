# عميل واجهة الفاتورة الإلكترونية المصرية (ETA) — API client

ده عميل الـAPI بس: المصادقة، الإرسال، قراءة الاستجابة، وحفظ الحالة.
تجهيز مستند الفاتورة نفسه (البيانات + التوقيع الإلكتروني eSeal) **مش** هنا — بيتعمل عند وكيل تاني
من خلال الواجهة `IEtaPayloadSource`، والعميل بيلفّ المستند في مظروف الإرسال ويرسله زي ما هو.

## المصادر الرسمية (اتقرأت في ٢٤ ديسمبر ٢٠٢٦)

| الصفحة | إيه اللي أخدناه منها |
| --- | --- |
| https://sdk.invoicing.eta.gov.eg/faq/ | عناوين البيئتين: Identity و System API لكل بيئة (preprod / production) |
| https://sdk.invoicing.eta.gov.eg/api/01-login-as-taxpayer-system/ | `POST /connect/token`، OAuth 2.0 client credentials، Basic(clientId:clientSecret)، هيدر `onbehalfof` للوسيط، `expires_in` = ٣٦٠٠ ثانية |
| https://sdk.invoicing.eta.gov.eg/einvoicingapi/01-submit-documents/ | `POST /api/v1.0/documentsubmissions/`، رد 202 مع `submissionUUID` و`acceptedDocuments[{uuid,longId,internalId}]` و`rejectedDocuments[{internalId,error}]`، أخطاء `BadStructure` / `MaximumSizeExceeded` / `IncorrectSubmitter` / `Forbidden` / `DuplicateSubmission` (422 مع `Retry-After`) |
| https://sdk.invoicing.eta.gov.eg/einvoicingapi/11-get-document-details/ | `GET /api/v1.0/documents/{uuid}/details`، حالات `submitted` / `valid` / `invalid` / `rejected` / `cancelled`، و`validationResults.validationSteps[].error` |
| https://sdk.invoicing.eta.gov.eg/einvoicingapi/09-get-submission/ | `GET /api/v1.0/documentsubmissions/{uuid}`، `overallStatus` (`in progress` / `valid` / `partially valid` / `invalid`) و`documentSummary[]` |
| https://sdk.invoicing.eta.gov.eg/standard-header-parameters/ | `Accept-Language` (`ar`/`en`) لرسائل الخطأ |
| https://sdk.invoicing.eta.gov.eg/standard-error-response/ | شكل الخطأ `{error:{code,message,target,details}}`، أكواد 400/401/403/404/429/500/501/503، وهيدر `correlationId` |
| https://sdk.invoicing.eta.gov.eg/apigovernance/ | 429 مع `Retry-After`، و503 إعادة محاولة بعد ١–٣ ثواني، وحدود المعدل: تفاصيل المستند ٢ طلب/ثانية |

## البيئتان

| البيئة | خدمة الهوية | الـAPI |
| --- | --- | --- |
| preprod (افتراضي) | https://id.preprod.eta.gov.eg | https://api.preprod.invoicing.eta.gov.eg |
| production | https://id.eta.gov.eg | https://api.invoicing.eta.gov.eg |

التبديل من الإعدادات: `Integration.Eta.Environment` = `preprod` أو `production`.
أي قيمة تانية بتتعامل كـpreprod (أأمن — عمرها ما تبعت فاتورة حقيقية بالغلط).

## المفاتيح المستخدمة

- `Integration.Eta.Enabled` — من غيره العميل ما بيكلمش الشبكة خالص.
- `Integration.Eta.Environment`
- `Integration.Eta.ClientId` / `Integration.Eta.ClientSecret` — بيتقروا من جدول الإعدادات وقت كل طلب، ومابيتكتبوش في أي لوج.

## المسار

1. `POST {identity}/connect/token` → `access_token` بيتخزن في الذاكرة لكل (بيئة + Client ID) وبيتجدد قبل انتهائه بهامش دقيقتين.
2. `POST {api}/api/v1.0/documentsubmissions` بجسم `{"documents":[<المستند زي ما هو>]}` و`Content-Type` من المستند.
3. 202 → بنقرا `submissionUUID` وUUID وlongId لكل مستند، والحالة بتبقى `submitted`.
4. للمتابعة: `GET {api}/api/v1.0/documents/{uuid}/details` بالـUUID اللي ETA أدّته.

## خريطة الحالات

| حالة ETA | عندنا | متى |
| --- | --- | --- |
| — | `pending` | لسه ما اترفعش، أو فشل إرسال/شبكة، أو استجابة مش واضحة |
| `submitted` | `submitted` | ETA استلمت والتحقق شغال |
| `valid` | `accepted` | التحقق نجح |
| `invalid` | `invalid` | فشل التحقق، أو رفض هيكلي وقت الإرسال (`rejectedDocuments`) |
| `rejected` / `cancelled` | `rejected` | رفض من المستلم أو إلغاء (النص الخام بيتحفظ في `RawStatus`) |

رسالة الخطأ بتتحفظ زي ما جت من المنظومة (`ErrorMessage`) مع الكود (`ErrorCode`)، وأخطاء التحقق بتتجمع
في سطر واحد من `validationSteps`.

## المهلة وإعادة المحاولة

- مهلة كل محاولة: ٣٠ ثانية (قابلة للتغيير من `EtaApiOptions.RequestTimeout`)، والـHttpClient نفسه من غير مهلة ثابتة.
- إجمالي المحاولات: ٤ (١ + ٣ إعادة)، بتراجع أسّي ١ → ٢ → ٤ ثانية بسقف ٣٠ ثانية.
- بيعيد المحاولة على: 408، 429، 500، 502، 503، 504، وأخطاء الشبكة/المهلة.
- بيحترم `Retry-After` لو ETA بعتته (429 و422 DuplicateSubmission).
- 401 → بيجيب توكن جديد ويحاول مرة تانية.
- **مش** بيعيد المحاولة على 400/403/404/422 — دي أخطاء بيانات أو صلاحيات، وإعادة نفس الطلب مش هتنجح.
- كل محاولة بتتسجل في اللوج بكود الـHTTP والمسار بس — مفيش توكن ولا Client Secret ولا جسم الطلب.

## حفظ الحالة

جدول `EtaApiSubmissions` (`EtaApiSubmission` في `Domain/Entities/EtaApiSubmission.cs`):

`InternalId`, `InvoiceId?`, `Environment`, `Status`, `RawStatus`, `SubmissionUuid`, `DocumentUuid`, `LongId`,
`ErrorCode`, `ErrorMessage`, `Attempts`, `LastHttpStatusCode`, `CreatedAt`, `UpdatedAt`, `SubmittedAt`, `LastCheckedAt`.

سجل واحد لكل (بيئة + رقم داخلي). المحاولات بتتجمع على نفس السجل، و`AwaitingResultAsync` بترجع اللي لسه
مستني نتيجة (`pending` / `submitted`) عشان عامل المتابعة يسأل ETA عنه.

> **مطلوب من المهندس الرئيسي:** مفيش EF migration هنا (حسب التعليمات). الجدول بيتعمل تلقائيًا في الاختبارات
> بـ`EnsureCreated`، وفي قاعدة موجودة محتاج migration جديدة لـ`EtaApiSubmissions`.

## الملفات

| الملف | الدور |
| --- | --- |
| `src/AllamErp.Application/Abstractions/IEtaApiClient.cs` | الواجهات والموديلات (`IEtaApiClient`, `IEtaPayloadSource`, الحالات والنتائج) |
| `src/AllamErp.Domain/Entities/EtaApiSubmission.cs` | كيان سجل المتابعة |
| `src/AllamErp.Application/Abstractions/IEtaDocumentTrackingContext.cs` + `Infrastructure/Persistence/EtaDbSets.cs` | الـDbSet على AppDbContext من غير لمس الملفات المشتركة |
| `src/AllamErp.Infrastructure/Integrations/Eta/EtaApiOptions.cs` | البيئات والعناوين والمهلة وإعادة المحاولة + قراءة الإعدادات |
| `src/AllamErp.Infrastructure/Integrations/Eta/EtaAccessTokenProvider.cs` | توكن OAuth مع كاش وتجديد |
| `src/AllamErp.Infrastructure/Integrations/Eta/EtaApiClient.cs` | الإرسال والاستعلام والمحاولات وقراءة الاستجابة |
| `src/AllamErp.Infrastructure/Integrations/Eta/EtaSubmissionService.cs` | حفظ الحالة والمتابعة |
| `src/AllamErp.Infrastructure/Integrations/Eta/EtaRegistration.cs` | التسجيل في DI (`AddAllamErpEtaApi`) |
| `tests/AllamErp.Integration.Tests/Eta*.cs` | ٢٧ اختبار بمحاكاة ردود، بدون اتصال حقيقي |

## الاستخدام

```csharp
// من الـDI
var eta = serviceProvider.GetRequiredService<EtaSubmissionService>();

var payload = new EtaDocumentPayload(invoice.InvoiceNumber, documentJson);
var result = await eta.SubmitAsync(new[] { payload }, invoiceId: invoice.Id);
if (result.Document(payload.InternalId)?.Status == EtaDocumentStatus.Submitted)
    await eta.RefreshAsync(payload.InternalId);   // يسأل ETA ويحدّث الحالة
```

## اللي لسه برّه النطاق

- تجهيز المستند وتوقيعه بـeSeal (وكيل الـpayload).
- شاشات الواجهة (وكيل تاني).
- استقبال إشعارات ETA (callback) — الـAPI ده بيستعلم (polling) بس.
- عامل خلفي مجدول للمتابعة: `AwaitingResultAsync` جاهزة له، بس مفيش HostedService بيلف عليها.
