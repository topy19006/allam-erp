# جرد أعمدة `*Id` اللي ملهاش foreign key

**مقيس، مش مخمّن.** الأرقام دي اتقاست على `AppDbContextModelSnapshot.cs` وكروس-تشيك على ملفات الـMigrations — مش على قراءة عين.

## الأرقام

- **337 عمود `*Id` بلا `HasOne`/foreign key**، في **144 جدول**.
- **187 منهم في 111 جدول** العمود فيهم بيشاور على كيان موجود بنفس الاسم (CustomerId → Customers).
- `غير محدد`: 33 · `متعدد/غير محدد` (ReferenceId/SourceId/EntityId…): 40 · `حقل مستخدم/اعتماد` (CreatedByUserId/ApprovedByUserId…): 69 · `نص مش مفتاح رقمي`: 8.
- **للمقارنة: إجمالي الـFKs الموجودة في القاعدة كلها ٤٨.**

## طريقة القياس

1. من `AppDbContextModelSnapshot.cs`: لكل كيان، اتجمّعت كل `HasOne(...)`/`HasForeignKey(...)`، وكل `Property<...>("...Id")`.
2. أي عمود `*Id` (غير المفتاح الأساسي) مش موجود في قايمة الـFKs = بلا علاقة في الموديل.
3. كروس-تشيك على الـDDL: `grep` على `FK_` في ملفات `Migrations/*.cs` — الأعمدة اللي في الجرد مش موجودة فيهم.

**تحذير على عمود «الجدول المقصود»:** مشتق من **اسم العمود**، مش من علاقة معلنة. لو الاسم مضلِّل، العمود ممكن يشاور على جدول تاني. الأرقام (العدد، الجداول، الغياب في الـDDL) هي اللي مقيسة ومتأكد منها.

## ليه ده مش عيب في كل الحالات

EF بيعمل foreign key تلقائيًا لما يكون فيه navigation property. الموديل هنا بيستخدم `CustomerId` بلا navigation في الغالب، والكود بيضمن الربط. فالمسار العادي سليم؛ **الخطر في حالتين بس**: الحذف النهائي (بيسيب صفوف يتيمة)، والاستعلامات اللي بتفترض وجود الصف (inner join بيشيل الصف بصمت).

## الأولوية

**`JournalLines.AccountId`** أخطر واحد في القايمة: بند قيد محاسبي بيشاور على حساب مش موجود = دفتر أستاذ مكسور. بعده أطراف المستندات المالية: `Invoices.CustomerId` · `InvoicePayments.InvoiceId` · `Voucher.PartyId` · `Cheque.PartyId` · `PurchaseOrder.SupplierId` · `GoodsReceipt.SupplierId` · `SupplierBill.SupplierId` · `WhtCertificate.SupplierId` · `JournalEntries.PeriodId` · `StockBalances.ItemId`.

## القايمة الكاملة — المفاتيح الأجنبية المحتملة

| # | الجدول | العمود | النوع | nullable | عليه index | الجدول المقصود (من الاسم) |
|---|---|---|---|---|---|---|
| 1 | `AlertAcknowledgements` | `UserId` | `int?` | نعم | لأ | `Users` |
| 2 | `Attendance` | `EmployeeId` | `int` | لأ | نعم | `Employees` |
| 3 | `AuditLogs` | `UserId` | `int?` | نعم | لأ | `Users` |
| 4 | `CashBoxes` | `BranchId` | `int?` | نعم | نعم | `Branches` |
| 5 | `CashCounts` | `CashBoxId` | `int` | لأ | لأ | `CashBoxes` |
| 6 | `CashCounts` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 7 | `Cheques` | `CashBoxId` | `int?` | نعم | لأ | `CashBoxes` |
| 8 | `Cheques` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 9 | `CostLayers` | `ItemId` | `int` | لأ | لأ | `Items` |
| 10 | `CreditNoteLines` | `ItemId` | `int?` | نعم | نعم | `Items` |
| 11 | `CreditNotes` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 12 | `CreditNotes` | `InvoiceId` | `int` | لأ | نعم | `Invoices` |
| 13 | `CreditNotes` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 14 | `CreditNotes` | `WarehouseId` | `int?` | نعم | لأ | `Warehouses` |
| 15 | `CustomerCustodies` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 16 | `CustomerCustodies` | `ProductionOrderId` | `int?` | نعم | نعم | `ProductionOrders` |
| 17 | `CustomerCustodies` | `WarehouseId` | `int?` | نعم | نعم | `Warehouses` |
| 18 | `CustomerCustodyCountLines` | `VoucherId` | `int?` | نعم | لأ | `Vouchers` |
| 19 | `CustomerCustodyCounts` | `CustomerId` | `int?` | نعم | لأ | `Customers` |
| 20 | `CustomerCustodyVouchers` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 21 | `CustomerCustodyVouchers` | `ProductionOrderId` | `int?` | نعم | لأ | `ProductionOrders` |
| 22 | `DashboardCardPreferences` | `UserId` | `int` | لأ | لأ | `Users` |
| 23 | `DeliveryNotes` | `ProductionOrderId` | `int` | لأ | نعم | `ProductionOrders` |
| 24 | `DepartmentTransfers` | `StockTransferId` | `int?` | نعم | لأ | `StockTransfers` |
| 25 | `DepreciationEntries` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 26 | `DesignSeparations` | `PrintingJobId` | `int?` | نعم | لأ | `PrintingJobs` |
| 27 | `DesignUsages` | `PrintingJobId` | `int` | لأ | نعم | `PrintingJobs` |
| 28 | `Designs` | `CustomerId` | `int?` | نعم | نعم | `Customers` |
| 29 | `DtfConsumables` | `ItemId` | `int?` | نعم | لأ | `Items` |
| 30 | `DtfOrders` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 31 | `DtfOrders` | `ProductionOrderId` | `int?` | نعم | لأ | `ProductionOrders` |
| 32 | `DtfSheetLogs` | `EmployeeId` | `int?` | نعم | لأ | `Employees` |
| 33 | `DtfStageEvents` | `UserId` | `int?` | نعم | لأ | `Users` |
| 34 | `EmployeeAdjustments` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 35 | `EmployeeContracts` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 36 | `EmployeeDocuments` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 37 | `EmployeeEvaluations` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 38 | `EmployeeJobHistory` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 39 | `EmployeeSalaryChanges` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 40 | `EmployeeStageRates` | `EmployeeId` | `int` | لأ | نعم | `Employees` |
| 41 | `Employees` | `ShiftId` | `int?` | نعم | لأ | `Shifts` |
| 42 | `EtaDocuments` | `CreditNoteId` | `int?` | نعم | لأ | `CreditNotes` |
| 43 | `EtaDocuments` | `InvoiceId` | `int` | لأ | لأ | `Invoices` |
| 44 | `EtaItemCodes` | `ItemId` | `int` | لأ | لأ | `Items` |
| 45 | `EtaSubmissionAttempts` | `EtaDocumentRecordId` | `int` | لأ | لأ | `EtaDocuments` |
| 46 | `EtaSubmissions` | `InvoiceId` | `int` | لأ | لأ | `Invoices` |
| 47 | `ExpensePayments` | `CashBoxId` | `int?` | نعم | لأ | `CashBoxes` |
| 48 | `ExpensePayments` | `ExpenseId` | `int` | لأ | لأ | `Expenses` |
| 49 | `Expenses` | `CashBoxId` | `int?` | نعم | نعم | `CashBoxes` |
| 50 | `Expenses` | `CostCenterId` | `int?` | نعم | لأ | `CostCenters` |
| 51 | `Expenses` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 52 | `FavoriteReports` | `UserId` | `int` | لأ | لأ | `Users` |
| 53 | `FieldCollections` | `CashBoxId` | `int?` | نعم | لأ | `CashBoxes` |
| 54 | `FieldCollections` | `CustomerId` | `int` | لأ | لأ | `Customers` |
| 55 | `FieldCollections` | `InvoiceId` | `int?` | نعم | لأ | `Invoices` |
| 56 | `FieldCollections` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 57 | `FixedAssets` | `CostCenterId` | `int?` | نعم | لأ | `CostCenters` |
| 58 | `GoodsReceiptLines` | `ItemId` | `int` | لأ | نعم | `Items` |
| 59 | `GoodsReceipts` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 60 | `GoodsReceipts` | `SupplierId` | `int` | لأ | نعم | `Suppliers` |
| 61 | `ImportBatches` | `UserId` | `int?` | نعم | لأ | `Users` |
| 62 | `InvoiceAttachments` | `InvoiceId` | `int` | لأ | لأ | `Invoices` |
| 63 | `InvoiceLines` | `ItemId` | `int?` | نعم | نعم | `Items` |
| 64 | `InvoiceLines` | `PrintingJobId` | `int?` | نعم | لأ | `PrintingJobs` |
| 65 | `InvoiceLines` | `ProductionOrderId` | `int?` | نعم | لأ | `ProductionOrders` |
| 66 | `InvoicePayments` | `CashBoxId` | `int?` | نعم | لأ | `CashBoxes` |
| 67 | `InvoicePayments` | `ChequeId` | `int?` | نعم | لأ | `Cheques` |
| 68 | `InvoicePayments` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 69 | `InvoicePayments` | `VoucherId` | `int?` | نعم | لأ | `Vouchers` |
| 70 | `Invoices` | `ApprovalRequestId` | `int?` | نعم | لأ | `ApprovalRequests` |
| 71 | `Invoices` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 72 | `Invoices` | `DtfOrderId` | `int?` | نعم | لأ | `DtfOrders` |
| 73 | `Invoices` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 74 | `Invoices` | `PrintingJobId` | `int?` | نعم | لأ | `PrintingJobs` |
| 75 | `Invoices` | `ProductionOrderId` | `int?` | نعم | لأ | `ProductionOrders` |
| 76 | `Invoices` | `SublimationOrderId` | `int?` | نعم | لأ | `SublimationOrders` |
| 77 | `ItemBarcodes` | `ItemId` | `int` | لأ | لأ | `Items` |
| 78 | `ItemBatches` | `GoodsReceiptLineId` | `int?` | نعم | لأ | `GoodsReceiptLines` |
| 79 | `ItemBatches` | `ItemId` | `int` | لأ | نعم | `Items` |
| 80 | `ItemBatches` | `SupplierId` | `int?` | نعم | لأ | `Suppliers` |
| 81 | `ItemBatches` | `WarehouseId` | `int` | لأ | لأ | `Warehouses` |
| 82 | `ItemUnitConversions` | `ItemId` | `int` | لأ | لأ | `Items` |
| 83 | `JournalLines` | `AccountId` | `int` | لأ | نعم | `Accounts` |
| 84 | `JournalLines` | `CostCenterId` | `int?` | نعم | نعم | `CostCenters` |
| 85 | `LeaveBalances` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 86 | `LeaveRequests` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 87 | `LoanInstallments` | `PayrollRunId` | `int?` | نعم | لأ | `PayrollRuns` |
| 88 | `Loans` | `CashBoxId` | `int?` | نعم | لأ | `CashBoxes` |
| 89 | `Loans` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 90 | `Loans` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 91 | `MaterialIssueLines` | `ItemId` | `int` | لأ | نعم | `Items` |
| 92 | `MaterialIssues` | `DtfOrderId` | `int?` | نعم | لأ | `DtfOrders` |
| 93 | `MaterialIssues` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 94 | `MaterialIssues` | `PrintingJobId` | `int?` | نعم | لأ | `PrintingJobs` |
| 95 | `MaterialIssues` | `ProductionOrderId` | `int` | لأ | نعم | `ProductionOrders` |
| 96 | `MaterialIssues` | `SublimationOrderId` | `int?` | نعم | لأ | `SublimationOrders` |
| 97 | `MaterialIssues` | `WarehouseId` | `int?` | نعم | نعم | `Warehouses` |
| 98 | `MonthlyCustomerBalanceSummaries` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 99 | `MonthlyItemFlowSummaries` | `ItemId` | `int` | لأ | نعم | `Items` |
| 100 | `MonthlyItemFlowSummaries` | `WarehouseId` | `int` | لأ | نعم | `Warehouses` |
| 101 | `NumberGapLogs` | `UserId` | `int?` | نعم | لأ | `Users` |
| 102 | `OrderComponents` | `ProductionOrderId` | `int` | لأ | نعم | `ProductionOrders` |
| 103 | `OrderCostLines` | `ItemId` | `int?` | نعم | نعم | `Items` |
| 104 | `PasswordHistories` | `UserId` | `int` | لأ | لأ | `Users` |
| 105 | `PayrollLines` | `CashBoxId` | `int?` | نعم | لأ | `CashBoxes` |
| 106 | `PayrollLines` | `EmployeeId` | `int` | لأ | نعم | `Employees` |
| 107 | `PayrollRuns` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 108 | `PriceChangeLogs` | `ItemId` | `int` | لأ | لأ | `Items` |
| 109 | `PrintingJobs` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 110 | `PrintingJobs` | `DesignId` | `int?` | نعم | لأ | `Designs` |
| 111 | `PrintingJobs` | `ProductionOrderId` | `int?` | نعم | نعم | `ProductionOrders` |
| 112 | `PrintingMaterialIssueLines` | `ItemId` | `int` | لأ | لأ | `Items` |
| 113 | `PrintingMaterialIssueLines` | `StockMovementId` | `int?` | نعم | لأ | `StockMovements` |
| 114 | `PrintingMaterialIssues` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 115 | `PrintingMaterialIssues` | `WarehouseId` | `int` | لأ | لأ | `Warehouses` |
| 116 | `PrintingOrderPayments` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 117 | `PrintingStageLogs` | `EmployeeId` | `int?` | نعم | لأ | `Employees` |
| 118 | `PrintingStageLogs` | `PayrollLineId` | `int?` | نعم | لأ | `PayrollLines` |
| 119 | `ProductionLogs` | `EmployeeId` | `int?` | نعم | نعم | `Employees` |
| 120 | `ProductionLogs` | `PayrollLineId` | `int?` | نعم | لأ | `PayrollLines` |
| 121 | `ProductionLogs` | `ProductionOrderId` | `int` | لأ | نعم | `ProductionOrders` |
| 122 | `ProductionOrders` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 123 | `ProductionScheduleSlots` | `MachineId` | `int?` | نعم | لأ | `Machines` |
| 124 | `ProductionScheduleSlots` | `ProductionOrderId` | `int` | لأ | لأ | `ProductionOrders` |
| 125 | `PurchaseOrderLines` | `ItemId` | `int` | لأ | نعم | `Items` |
| 126 | `PurchaseOrders` | `ApprovalRequestId` | `int?` | نعم | لأ | `ApprovalRequests` |
| 127 | `PurchaseOrders` | `ProductionOrderId` | `int?` | نعم | لأ | `ProductionOrders` |
| 128 | `PurchaseOrders` | `SupplierId` | `int` | لأ | نعم | `Suppliers` |
| 129 | `PurchaseRequestLines` | `ItemId` | `int` | لأ | لأ | `Items` |
| 130 | `PurchaseRequests` | `PurchaseOrderId` | `int?` | نعم | لأ | `PurchaseOrders` |
| 131 | `QuoteLines` | `ItemId` | `int?` | نعم | نعم | `Items` |
| 132 | `Quotes` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 133 | `RecurringExpenses` | `CashBoxId` | `int?` | نعم | لأ | `CashBoxes` |
| 134 | `RecurringExpenses` | `CostCenterId` | `int?` | نعم | لأ | `CostCenters` |
| 135 | `RoundingEntries` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 136 | `StagePieceRates` | `EmployeeId` | `int` | لأ | لأ | `Employees` |
| 137 | `StageTimeEntries` | `EmployeeId` | `int?` | نعم | لأ | `Employees` |
| 138 | `StageTimeEntries` | `ProductionOrderId` | `int` | لأ | لأ | `ProductionOrders` |
| 139 | `StockAdjustments` | `ItemId` | `int` | لأ | لأ | `Items` |
| 140 | `StockAdjustments` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 141 | `StockAdjustments` | `StockCountId` | `int?` | نعم | لأ | `StockCounts` |
| 142 | `StockAdjustments` | `WarehouseId` | `int` | لأ | لأ | `Warehouses` |
| 143 | `StockBalances` | `ItemId` | `int` | لأ | نعم | `Items` |
| 144 | `StockBalances` | `WarehouseId` | `int` | لأ | نعم | `Warehouses` |
| 145 | `StockCountLines` | `ItemId` | `int` | لأ | لأ | `Items` |
| 146 | `StockCountSchedules` | `WarehouseId` | `int` | لأ | لأ | `Warehouses` |
| 147 | `StockCounts` | `WarehouseId` | `int` | لأ | لأ | `Warehouses` |
| 148 | `StockMovements` | `CostCenterId` | `int?` | نعم | لأ | `CostCenters` |
| 149 | `StockMovements` | `DtfOrderId` | `int?` | نعم | لأ | `DtfOrders` |
| 150 | `StockMovements` | `ItemId` | `int` | لأ | نعم | `Items` |
| 151 | `StockMovements` | `PrintingJobId` | `int?` | نعم | لأ | `PrintingJobs` |
| 152 | `StockMovements` | `ProductionOrderId` | `int?` | نعم | لأ | `ProductionOrders` |
| 153 | `StockMovements` | `WarehouseId` | `int` | لأ | نعم | `Warehouses` |
| 154 | `StockReservations` | `ItemId` | `int` | لأ | لأ | `Items` |
| 155 | `StockReservations` | `MaterialIssueId` | `int?` | نعم | لأ | `MaterialIssues` |
| 156 | `StockReservations` | `WarehouseId` | `int` | لأ | لأ | `Warehouses` |
| 157 | `StockTransferLines` | `ItemId` | `int` | لأ | لأ | `Items` |
| 158 | `SublimationOrders` | `CustomerCustodyId` | `int?` | نعم | لأ | `CustomerCustodies` |
| 159 | `SublimationOrders` | `CustomerId` | `int` | لأ | نعم | `Customers` |
| 160 | `SublimationOrders` | `ProductionOrderId` | `int?` | نعم | نعم | `ProductionOrders` |
| 161 | `SublimationRolls` | `ItemId` | `int?` | نعم | لأ | `Items` |
| 162 | `SublimationRolls` | `WarehouseId` | `int?` | نعم | لأ | `Warehouses` |
| 163 | `SublimationStageLogs` | `EmployeeId` | `int?` | نعم | لأ | `Employees` |
| 164 | `SupplierBillLines` | `ItemId` | `int` | لأ | نعم | `Items` |
| 165 | `SupplierBills` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 166 | `SupplierBills` | `SupplierId` | `int` | لأ | نعم | `Suppliers` |
| 167 | `SupplierItemLastPrices` | `ItemId` | `int` | لأ | نعم | `Items` |
| 168 | `SupplierItemLastPrices` | `SupplierId` | `int` | لأ | نعم | `Suppliers` |
| 169 | `SupplierItemPrices` | `ItemId` | `int` | لأ | لأ | `Items` |
| 170 | `SupplierItemPrices` | `SupplierId` | `int` | لأ | لأ | `Suppliers` |
| 171 | `SupplierItems` | `ItemId` | `int` | لأ | لأ | `Items` |
| 172 | `SupplierReturns` | `ItemId` | `int` | لأ | لأ | `Items` |
| 173 | `SupplierReturns` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 174 | `SupplierReturns` | `SupplierId` | `int` | لأ | لأ | `Suppliers` |
| 175 | `UserNotifications` | `UserId` | `int?` | نعم | لأ | `Users` |
| 176 | `UserSessions` | `UserId` | `int` | لأ | لأ | `Users` |
| 177 | `Users` | `EmployeeId` | `int?` | نعم | لأ | `Employees` |
| 178 | `Vouchers` | `CashBoxId` | `int` | لأ | نعم | `CashBoxes` |
| 179 | `Vouchers` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 180 | `Warehouses` | `BranchId` | `int?` | نعم | نعم | `Branches` |
| 181 | `WasteLogs` | `PrintingJobId` | `int?` | نعم | لأ | `PrintingJobs` |
| 182 | `WasteLogs` | `ProductionOrderId` | `int?` | نعم | لأ | `ProductionOrders` |
| 183 | `WhtCertificates` | `JournalEntryId` | `int?` | نعم | لأ | `JournalEntries` |
| 184 | `WhtCertificates` | `SupplierId` | `int` | لأ | لأ | `Suppliers` |
| 185 | `WhtCertificates` | `VoucherId` | `int?` | نعم | لأ | `Vouchers` |
| 186 | `WorkshopCustodies` | `WarehouseId` | `int` | لأ | لأ | `Warehouses` |
| 187 | `WorkshopCustodyLines` | `ItemId` | `int` | لأ | لأ | `Items` |

## الباقي

التصنيفات التانية (حقول المستخدم/الاعتماد، الأعمدة المتعددة، الأعمدة النصية) مش في الجدول فوق — قايمتها الكاملة اتبعتت كـCSV مع التقرير.
