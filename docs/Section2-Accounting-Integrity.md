# القسم ٢ — دقة المحاسبة وسلامة القيود (٢٦ بند)

الفرع: `erp-sys-accounting` — الأساس: `origin/main` عند `86cef93`.
كل الترحيل المحاسبي بيعدي من `JournalPostingService` (مفيش مسار ترحيل جديد من بره).

| # | البند | التنفيذ | الاختبار |
|---|---|---|---|
| 25 | مطابقة ضريبة القيمة المضافة | `TaxReconciliationService.ReconcileAsync` — كل فاتورة/إشعار/فاتورة مورد مقابل قيده، والإجمالي مقابل حركة حساب الضريبة | `Vat_reconciliation_*` |
| 26 | ضريبة الخصم والإضافة على الموردين | `Supplier.WhtRatePct/WhtApplicable`، `VoucherService.CreatePaymentAsync` بتحتسب وتُرحّل على حساب الخصم، `WhtService` + شهادة `WhtCertificate` + `AdminPdfDocuments.WhtCertificate` للطباعة | `Supplier_payment_withholds_tax_and_issues_a_certificate` |
| 27 | تعدد العملات | `CurrencyRate` + `CurrencyService`، `Invoice.CurrencyCode/FxRate/BaseTotal`، `InvoicePayment.FxRate/BaseAmount/FxDifference`، `Voucher.CurrencyCode/FxRate/BaseAmount`، فروق العملة على حساب مستقل | `Foreign_currency_invoice_*` |
| 28 | تكلفة البضاعة المباعة على كل فاتورة | `InvoiceCostingService.PostSaleCostAsync` بيتنادى مع إصدار الفاتورة (WAC + خروج مخزون)، وتقرير ربح إجمالي بالفاتورة | `Invoice_posts_cost_of_goods_sold_*` |
| 29 | FIFO مقابل WAC | **قرار محمد لسه معلّق** — WAC شغال زي ما هو، `CostLayers` متسابة مكانها من غير تفعيل ومن غير شيل | — |
| 30 | إقفال السنة المالية | `PeriodCloseService.CloseYearAsync` — قيد إقفال على الأرباح المحتجزة + السنة الجديدة بفتراتها + قفل الفترات | `Closing_the_year_*` |
| 31 | قيد عكسي لكل إلغاء | `DocumentGuardService.CancelInvoiceAsync/CancelVoucherAsync` — سبب إلزامي، قيد عكسي مربوط بالقيد الأصلي وتاريخ الإلغاء، و`JournalEntry.ReversalReason` | `Cancelling_an_invoice_*` |
| 32 | أرصدة افتتاحية بقيد واحد | `PeriodCloseService.PreviewOpeningAsync/PostOpeningAsync` — معاينة، ومنع الترحيل لو مش متوازن | `Opening_balances_*` |
| 33 | قيود يدوية تحت المراجعة | `JournalPostingService.CreateDraftAsync/ApproveDraftAsync/DeleteDraftAsync` + `ManualJournalService` (سبب إلزامي، مسودة، اعتماد مدير، تقرير شهري) | `Manual_journal_*` |
| 34 | جرد الكاش | `CashCountService.CountAsync` — فرق الجرد على حساب «فروق جرد الخزينة» ورصيد الخزنة بيظبط على المعدود | `Cash_count_posts_the_variance_*` |
| 35 | مطابقة المخزون مع الدفاتر | `AccountingReconciliationService.InventoryAsync` | `Inventory_reconciliation_*` |
| 36 | تحقق مزدوج على المبالغ | `AmountPolicy` + إعدادات `Accounting.MaxDocumentAmount` و`Accounting.LargeAmountConfirm`، مطبقة في الفواتير والسندات | `Invoice_above_the_configured_document_limit_*` |
| 37 | ضريبة كسب العمل | `IncomeTaxCalculator` (شرائح من الإعدادات) + `PayrollLine.IncomeTaxAmount` + قيد على `IncomeTaxPayable` | `Payroll_deducts_income_tax_*` |
| 38 | التأمينات الاجتماعية | حصة العامل وحصة الشركة من الإعدادات + `SocialInsurancePayable` | نفس الاختبار |
| 39 | مكافأة نهاية الخدمة | `EndOfServiceCalculator` + مخصص شهري اختياري + `PayrollService.SettleEndOfServiceAsync` | `End_of_service_settlement_*` |
| 40 | تسوية الفروق البنكية بقيد | `BankReconciliationService.PostDifferenceAsync` (مصاريف بنكية / فروق تسوية) و`CloseAsync` بيرحّل الفرق تلقائيًا قبل الإقفال | — (موجود من قبل + الإقفال بقى يرحّل) |
| 41 | فروق التقريب ليها حساب | `RoundingService` + `RoundingEntry` + حساب «فروق تقريب»، والتحصيل النقدي بيتقرّب لأصغر وحدة عملة | `Receipt_with_extra_decimals_*`, `Pending_rounding_entries_*` |
| 42 | مطابقة أرصدة العملاء والموردين | `AccountingReconciliationService.PartyBalancesAsync/RebalancePartiesAsync` | `Party_balances_*` |
| 43 | ربط خصم السلفة بقيد | قيد المسير بقى بيخصم السلفة على `LoansReceivable`، و`LoansAsync/LoansDifferenceAsync` بيقارنوا الأرصدة بالدفاتر | `Payroll_deducts_*` |
| 44 | جدولة الإهلاك مع إقفال الشهر | `PeriodCloseService.RunDepreciationAsync` بيتنادى جوه `CloseGuardedAsync`، وقائمة التحقق بتمنع الإقفال لو الشهر من غير إهلاك | `Pre_close_checklist_*` |
| 45 | التدفق النقدي من الحركة الفعلية | `AccountingReconciliationService.CashFlowAsync` — الدفاتر مقابل السندات والتحصيلات والمصروفات والجرد | — |
| 46 | سجل تغيير الأسعار | `PriceChangeService` + `PriceChangeLog` + تقرير «أسعار اتغيرت الشهر ده» | `Changing_an_item_price_*` |
| 47 | مراجعة ضريبية سنوية | `TaxReconciliationService.AnnualReviewAsync` — شهر بشهر جاهز للمراجع | `Annual_tax_review_*` |
| 48 | منع تعديل مستند له حركة لاحقة | `DocumentGuardService.InvoiceAsync/EnsureInvoiceEditableAsync` + تعديل الملاحظات بس | `Invoice_with_a_payment_cannot_be_cancelled` |
| 49 | قائمة تحقق قبل إقفال الشهر | `PeriodCloseService.ChecklistAsync` — ٨ بنود، و`CloseGuardedAsync` بيمنع الإقفال لحد ما تتصلح | `Pre_close_checklist_*` |
| 50 | ترقيم المستندات بدون فجوات | الترقيم بيتاخد جوه معاملة الحفظ (المسودات بتاخد رقم مؤقت `DR-`)، و`NumberGapService` بيطلّع الفجوات بسبابها | `Number_gap_report_*` |

## قرارات مفتوحة (مش من حقي أحسمها)

1. **FIFO مقابل WAC (بند ٢٩):** محمد لسه ما قررش. WAC شغال، و`CostLayers` متسابة كما هي (لا تفعيل ولا حذف) زي ما اتطلب.
2. **شرائح ضريبة كسب العمل والتأمينات:** القيم الافتراضية هي شرائح القانون المصري الحالية (إعفاء ٢٠٠٠٠، شرائح لحد ٢٥٪، تأمينات ١١٪ عامل و١٨٫٧٥٪ شركة). كلها إعدادات في `Payroll.*` وبتتغير من غير كود لما القانون يتعدل. محتاج تأكيد المحاسب على الأرقام المعمول بيها في الشركة (خاصة حد الأجر التأميني).
3. **ضريبة الخصم:** النسبة لكل مورد بتتسجل على المورد نفسه (`Supplier.WhtRatePct`) — مفيش نسبة عامة على مستوى النظام، عشان كل مورد نوع خدمته بيحدد نسبته.
4. **تكلفة البضاعة المباعة مع الفاتورة:** مفعّلة افتراضيًا (`Accounting.PostCogsOnInvoice = true`). بتخصم المخزون من أول مخزن فيه رصيد. لو الشركة بتصرف البضاعة بإذن تسليم منفصل، لازم الإعداد ده يتقفل عشان مفيش خصم مزدوج.
5. **قيد افتتاحي للسنة الجديدة:** `CloseYearAsync` بيعمل قيد إقفال بس (بيصفّر الإيرادات والمصروفات على الأرباح المحتجزة) — مفيش قيد افتتاحي مكرر، لأن الأرصدة في النظام مستمرة على نفس الحسابات؛ القيد المكرر بيضاعف الأرصدة. الأرصدة الافتتاحية متاحة للمراجعة من `OpeningBalancesAsync`، وبتترحّل بقيد واحد من شاشة الأرصدة الافتتاحية لما تكون شركة جديدة.

## اللي لسه محتاج شغل واجهة (مش في نطاق الفرع ده)

الخدمات جاهزة ومختبرة، لكن الشاشات دي محتاجة ربط في WPF (الشاشات مش بتتبني ولا بتترندر على لينكس):

- شاشة جرد الكاش (بند ٣٤) — `CashCountService`.
- شاشة القيود اليدوية بالمسودات والاعتماد (بند ٣٣) — `ManualJournalService`.
- شاشة الأرصدة الافتتاحية (بند ٣٢) — `PeriodCloseService.PreviewOpeningAsync/PostOpeningAsync`.
- تقارير: مطابقة الضريبة، المراجعة السنوية، ربح إجمالي بالفاتورة، المخزون مقابل الدفاتر، أرصدة الأطراف، التدفق النقدي، فروق التقريب، أسعار اتغيرت، فجوات الترقيم.
- زرار «إقفال الشهر» لازم ينادي `PeriodCloseService.CloseGuardedAsync` بدل `AccountingService.ClosePeriodAsync` المباشر.
- طباعة شهادة الخصم: `AdminPdfDocuments.WhtCertificate` جاهزة، محتاجة زرار في شاشة الموردين/السندات.
