# القسم ٥ و٦ من قائمة الـ٢٠٠ تحسين — المخزون والمشتريات والإنتاج والسلك سكرين

الفرع `erp-sys-inventory`، الأساس `86cef93`. ٣٤ بند: ١٨ مخزون ومشتريات + ١٦ إنتاج وسلك سكرين.

## جداول جديدة (migration: `InventoryProductionFlow`)

| الجدول | البند |
|---|---|
| `StockReservations` | ٩١، ١١٠ |
| `ItemUnitConversions` | ٩٣ |
| `SupplierItemPrices` | ٩٩ |
| `StockCountSchedules` | ٩٦ |
| `StockAdjustments` | ١٠٦ |
| `ItemBarcodes` | ١٠٤ |
| `SupplierBillLines` + `SupplierBillMatches` | ١٠١ |
| `Machines` + `StageCapacities` + `ProductionScheduleSlots` | ١٠٩، ١١٦، ١١٧ |
| `StageTimeEntries` | ١١٢، ١١٣ |
| `OrderComponents` | ١١٨ |
| `SilkScreenRegistries` | ١١٩ |
| `SilkConsumptionAverages` | ١٢٠ |
| `PrintingCorrectiveActions` | ١٢٢ |

حقول جديدة على جداول قائمة: `PurchaseOrder.{ApprovalRequestId, ApprovedByUserId, ApprovedAt, ApprovalNote}`،
`PurchaseOrderLine.ExpectedDate`، `StockCount.{LockWarehouse, LockedAt, UnlockedAt}`،
`StockTransfer.{SentAt, SentByUserId, ReceivedAt, ReceivedByUserId, AutoCloseAt, CloseReason}` + `StockTransferLine.BatchJson`،
`WorkshopCustody.{DueDate, CustodianEmployeeId}`، `ProductionOrder.{DeliveredQty, ClosedAt, WorkCardToken, SuggestedRescheduleDate, DelayNotifiedAt}`،
`WasteLog.{ReasonCode, ResponsibleEmployeeId, ResponsibleName}`،
`PrintingJob.{EstimatedCostTotal, ActualCost, CostVariance, CostVariancePct, StatusMessageSentAt}`.

## إعدادات جديدة (AppSettings)

| المفتاح | الافتراضي | البند |
|---|---|---|
| `Stock.LockDuringCount` | true | ٩٥ |
| `Stock.TransferAutoCloseDays` | 7 | ٩٢ |
| `Stock.CustodyOverdueDays` | 14 | ١٠٧ |
| `Stock.BlockCustodyWhenOverdue` | true | ١٠٧ |
| `Purchases.ApprovalThreshold` | 0 (مقفول) | ١٠٣ |
| `Purchases.RoleLimit.<RoleName>` | بلا حد | ١٠٣ |

## شاشات

- `ProductionCapacity` (جديد): تحميل المراحل أسبوع قدام، الأوامر المتأخرة بتاريخ مقترح وتطبيقه،
  مؤقت المرحلة والكفاءة، الماكينات وحالتها. (١٠٩، ١١٣، ١١٦، ١١٧)
- `PurchaseMatch` (جديد): المطابقة الثلاثية سطر بسطر مع الفروق واعتماد فروق الفاتورة. (١٠١)
- `ReportStockAging` (جديد): أعمار المخزون، قيمة الراكد لكل مخزن، وأصناف تحت الحد الأدنى بكم يوم تغطية، مع تصدير. (١٠٨)
- `SilkScreens` (جديد): سجل الشبلونات وتسجيل الاستخدام والحالة. (١١٩)
- `StockCount` (موجود، اتعدل): الجرد الأعمى بيخفي رصيد النظام ويبدأ العدّاد فاضي، وبيعمل جلسة تقفل المخزن لحد الاعتماد،
  وقارئ الباركود بقى يقرأ كود الصنف والدفعة من سجل الباركود ويعرض رقم الدفعة والصلاحية. (٩٤، ٩٥، ١٠٤)
- `ItemCard` (موجود، اتعدل): زر «ملصقات الدفعات» بيطبع ملصق لكل دفعة بالكمية ورقم الدفعة وتاريخ الانتهاء. (١٠٤)

## ملاحظات للدمج

- `IssueAsync` زادت باراميترات اختيارية: `ignoreReservations`، `negativeReason`، `expiredOverrideReason` — النداءات القديمة زي ما هي.
- `InventoryService` بقى بياخد `ApprovalService` في الـconstructor (مسجل في DI).
- `ProductionService` بقى `partial` (الشاشات والاختبارات اللي بتعمل `new ProductionService(...)` زي ما هي).
- قيد الفاتورة قبل المطابقة: `CreateSupplierInvoiceWithLinesAsync` بتحط الفاتورة على `pending_match` لما يكون فيه فرق،
  و`ApproveInvoiceVarianceAsync` هي اللي بترحّل فرق السعر.
