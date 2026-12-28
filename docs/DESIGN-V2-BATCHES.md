# توزيع الـ158 شاشة على ١٠ دفعات

كل وكيل يشتغل على فرعه من `ui/design-v2-foundation`، ويتبع `docs/DESIGN-V2-PLAYBOOK.md` حرفيًا.
الأقسام الكبيرة (الموظفين/التحليلات/المبيعات/الحسابات/السلك/الخياطة) مقسومة على أكتر من دفعة، وكل دفعة متماسكة في القالب.

## دفعة 1 — 18 شاشة
- **Employees** (6): `EmployeeEditor`، `WorkerDues`، `Attendance`، `PayrollRun`، `Payroll`، `PieceRates`
- **Accounting** (6): `BankReconciliation`، `Statements`، `FinancialReport`، `CashCount`، `ManualJournals`، `OpeningBalances`
- **Reports** (6): `ReportProfitability`، `ReportProductivity`، `ReportWaste`، `ReportIdleStock`، `ReportQuality`، `ReportComparison`

## دفعة 2 — 15 شاشة
- **Employees** (6): `LabourCost`، `Loans`، `Leaves`، `HrLeaves`، `HrBadgeAttendance`، `HrContracts`
- **Accounting** (3): `PeriodClose`، `AccountingStatements`، `AccountingReports`
- **Settings** (4): `DeviceSettings`، `FirstRunImport`، `SystemStatus`، `Tools`
- **Separation** (2): `SeparationPreferences`، `SeparationRecovery`

## دفعة 3 — 17 شاشة
- **Employees** (6): `HrLoans`، `HrAdjustmentRules`، `HrEvaluations`، `HrPayslips`، `HrTurnover`، `HrSettlementCalc`
- **Silk** (6): `Printing`، `SilkOrders`، `SilkJob`، `SilkTicket`، `SilkReceipt`، `SilkCalculator`
- **DtfGroup** (5): `DtfOrders`، `Dtf`، `DtfOrder`، `DtfSheets`، `DtfCalculator`

## دفعة 4 — 19 شاشة
- **Employees** (5): `HrTimeline`، `HrDailyAlerts`، `Adjustments`، `EmployeeFile`، `Settlement`
- **Accounting** (6): `Vouchers`، `JournalEntry`، `CashBoxes`، `Cheques`، `Expenses`، `Assets`
- **Purchases** (8): `PurchaseOrderEditor`، `GoodsReceiptEntry`، `SupplierInvoice`، `SupplierReturn`، `PurchaseRequest`، `PurchaseReports`، `PurchaseMatch`، `PrintingMaterials`

## دفعة 5 — 17 شاشة
- **Insights** (6): `OwnerDashboard`، `ReportDailyOps`، `ReportCashForecast`، `ReportSupplierAging`، `ReportOrderActualCost`، `ReportOnTimeDelivery`
- **Silk** (6): `SilkTech`، `SilkMaterials`، `SilkQuality`، `SilkProfit`، `SilkScreens`، `SeparationWorkspace`
- **Sublimation** (5): `SubOrders`، `SublimationBoard`، `SublimationOrder`، `SublimationCalculator`، `SublimationRolls`

## دفعة 6 — 15 شاشة
- **Insights** (6): `ReportMaterialUse`، `ReportPlanVsActual`، `ReportDepartments`، `DepartmentProfits`، `OperationModes`، `MarginLadder`
- **Silk** (2): `SilkChangeLog`، `DesignLibrary`
- **Items** (5): `StockCount`، `StockTransfer`، `WorkshopCustody`، `StockReports`، `ReportStockAging`
- **Dashboard** (1): `HomeAlerts`
- **Paper** (1): `PaperCenter`

## دفعة 7 — 15 شاشة
- **Insights** (6): `ReportTopItems`، `ReportLostSales`، `ReportPurchaseUse`، `ReportYearOverYear`، `ReportManagement`، `ReportDeliveries`
- **Sewing** (6): `SewingOrders`، `ProductionOrderSheet`، `ProductionDailyEntry`، `ProductionLog`، `ProductionSchedule`، `ProductionStages`
- **Parties** (3): `PartyProfile`، `PartyMerge`، `PartyDuplicates`

## دفعة 8 — 14 شاشة
- **Insights** (3): `Integrations`، `EtaInvoicing`، `DataExchange`
- **Sales** (5): `SalesProfitLost`، `SalesReturnsQuality`، `SalesQuoteFollowUp`، `SalesAnalysis`، `TopCustomers`
- **Settings** (6): `Users`، `Permissions`، `AuditLog`، `Approvals`، `AdminSettings`، `Branches`

## دفعة 9 — 14 شاشة
- **Sales** (6): `Invoice`، `InvoiceEditor`، `Quotes`، `CreditNotes`، `Collections`، `CustomerStatement`
- **Sewing** (6): `ProductionCapacity`، `ProductionDistribution`، `ProductionDelivery`، `ProductionWaste`، `ProductionVariance`، `ProductionReopen`
- **License** (2): `Activation`، `RegistrationMarkers`

## دفعة 10 — 14 شاشة
- **Sales** (6): `PartyStatement`، `PartyAging`، `SalesCredit`، `SalesReps`، `SalesFieldCollections`، `SalesInstallments`
- **Sewing** (1): `StagePayments`
- **Items** (6): `ItemCard`، `PriceChange`، `Warehouses`، `CustomerFabricCustody`، `WarehouseTreeSetup`، `Stock`
- **Production** (1): `Production`
