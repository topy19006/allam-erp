# الأعمدة اللي لسه من غير مفتاح أجنبي

مقروءة من قاعدة SQLite مبنية من الموديل نفسه (`EnsureCreated`) ثم `sqlite_master` و`PRAGMA foreign_key_list` — مش من تحليل نص.

الإجمالي: **337** عمود في **144** جدول، مقابل **46** مفتاح أجنبي في الموديل كله.

- مراجع لجدول واحد: **243**
- أعمدة مستخدم/تدقيق (`*ByUserId`): **76**
- متعددة الأهداف بطبيعتها (`ReferenceId`, `EntityId`, `SourceId`, `PartyId`, `ParentId`...): **18**

## المقيَّد في هذه الجولة (حماية الأرصدة والفلوس)

| الجدول | العمود |
| --- | --- |
| StockMovements | ItemId |
| StockMovements | WarehouseId |
| StockMovements | ToWarehouseId |
| StockBalances | ItemId |
| StockBalances | WarehouseId |
| CostLayers | ItemId |
| StockReservations | ItemId |
| StockReservations | WarehouseId |
| StockAdjustments | ItemId |
| StockAdjustments | WarehouseId |
| JournalLines | AccountId |
| InvoicePayments | CashBoxId |
| InvoicePayments | ChequeId |
| InvoicePayments | JournalEntryId |
| InvoicePayments | VoucherId |
| InvoiceLines | ItemId |
| PurchaseOrderLines | ItemId |
| GoodsReceiptLines | ItemId |
| SupplierBillLines | ItemId |
| PayrollLines | EmployeeId |

## الباقي (مستند، مش migration)

| الجدول | العمود | السبب |
| --- | --- | --- |
| Accounts | ParentId | polymorphic |
| AlertAcknowledgements | UserId | audit |
| ApiKeys | CreatedByUserId | audit |
| ApprovalRecords | ApprovedByUserId | audit |
| ApprovalRecords | EntityId | polymorphic |
| ApprovalRecords | RequestedByUserId | audit |
| ApprovalRequests | DecidedByUserId | audit |
| ApprovalRequests | EntityId | polymorphic |
| ApprovalRequests | RequestedByUserId | audit |
| Attendance | EmployeeId | reference |
| AuditLogs | EntityId | polymorphic |
| AuditLogs | UserId | audit |
| BankReconciliations | CreatedByUserId | audit |
| BankStatementLines | MatchedJournalEntryId | reference |
| CashBoxes | BranchId | reference |
| CashCounts | CashBoxId | reference |
| CashCounts | CreatedByUserId | audit |
| CashCounts | JournalEntryId | reference |
| ChangeLogEntries | ApprovalId | reference |
| ChangeLogEntries | ChangedByUserId | audit |
| ChangeLogEntries | EntityId | polymorphic |
| Cheques | CashBoxId | reference |
| Cheques | CreatedByUserId | audit |
| Cheques | JournalEntryId | reference |
| Cheques | PartyId | polymorphic |
| CostLayers | SourceMovementId | reference |
| CreditNoteLines | ItemId | reference |
| CreditNoteLines | ReworkOrderId | reference |
| CreditNotes | CustomerId | reference |
| CreditNotes | InvoiceId | reference |
| CreditNotes | JournalEntryId | reference |
| CreditNotes | WarehouseId | reference |
| CustomerCustodies | CustomerId | reference |
| CustomerCustodies | ProductionOrderId | reference |
| CustomerCustodies | WarehouseId | reference |
| CustomerCustodyCountLines | CustodyId | reference |
| CustomerCustodyCountLines | VoucherId | reference |
| CustomerCustodyCounts | ApprovedByUserId | audit |
| CustomerCustodyCounts | CustomerId | reference |
| CustomerCustodyVouchers | CountSessionId | reference |
| CustomerCustodyVouchers | CreatedByUserId | audit |
| CustomerCustodyVouchers | CustodyId | reference |
| CustomerCustodyVouchers | CustomerId | reference |
| CustomerCustodyVouchers | ProductionOrderId | reference |
| DashboardCardPreferences | UserId | audit |
| DeliveryNotes | ProductionOrderId | reference |
| DepartmentTransfers | CreatedByUserId | audit |
| DepartmentTransfers | StockTransferId | reference |
| DepreciationEntries | AssetId | reference |
| DepreciationEntries | CreatedByUserId | audit |
| DepreciationEntries | JournalEntryId | reference |
| DesignSeparations | CreatedByUserId | audit |
| DesignSeparations | PrintingJobId | reference |
| DesignSeparations | TrialRecordedByUserId | audit |
| DesignUsages | PrintingJobId | reference |
| DesignUsages | UsedByUserId | audit |
| Designs | CreatedByUserId | audit |
| Designs | CustomerId | reference |
| DtfConsumables | ItemId | reference |
| DtfMaintenanceLogs | PrinterId | reference |
| DtfOrders | CreatedByUserId | audit |
| DtfOrders | CustomerId | reference |
| DtfOrders | FilmConsumableId | reference |
| DtfOrders | PressProfileId | reference |
| DtfOrders | PrinterId | reference |
| DtfOrders | ProductionOrderId | reference |
| DtfSheetLogs | EmployeeId | reference |
| DtfSheetOrders | OrderId | reference |
| DtfSheets | PrinterId | reference |
| DtfStageEvents | UserId | audit |
| EmployeeAdjustments | ApprovedByUserId | audit |
| EmployeeAdjustments | EmployeeId | reference |
| EmployeeContracts | EmployeeId | reference |
| EmployeeContracts | RenewedFromContractId | reference |
| EmployeeDocuments | EmployeeId | reference |
| EmployeeEvaluations | EmployeeId | reference |
| EmployeeEvaluations | EvaluatedByUserId | audit |
| EmployeeJobHistory | EmployeeId | reference |
| EmployeeSalaryChanges | ChangedByUserId | audit |
| EmployeeSalaryChanges | EmployeeId | reference |
| EmployeeStageRates | EmployeeId | reference |
| EmployeeStageRates | StageId | reference |
| Employees | NationalId | reference |
| Employees | ShiftId | reference |
| EtaDocuments | CreatedByUserId | audit |
| EtaDocuments | CreditNoteId | reference |
| EtaDocuments | InternalId | reference |
| EtaDocuments | InvoiceId | reference |
| EtaDocuments | LongId | reference |
| EtaDocuments | SubmissionId | reference |
| EtaItemCodes | ItemId | reference |
| EtaItemCodes | UpdatedByUserId | audit |
| EtaSubmissionAttempts | CreatedByUserId | audit |
| EtaSubmissionAttempts | EtaDocumentRecordId | reference |
| EtaSubmissions | CreatedByUserId | audit |
| EtaSubmissions | InvoiceId | reference |
| ExpensePayments | CashBoxId | reference |
| ExpensePayments | ExpenseId | reference |
| Expenses | CashBoxId | reference |
| Expenses | CostCenterId | reference |
| Expenses | CreatedByUserId | audit |
| Expenses | JournalEntryId | reference |
| FavoriteReports | UserId | audit |
| FieldCollections | CashBoxId | reference |
| FieldCollections | CreatedByUserId | audit |
| FieldCollections | CustomerId | reference |
| FieldCollections | InvoiceId | reference |
| FieldCollections | JournalEntryId | reference |
| FieldCollections | SalesRepId | reference |
| FixedAssets | CostCenterId | reference |
| GoodsReceipts | JournalEntryId | reference |
| GoodsReceipts | PoId | reference |
| GoodsReceipts | SupplierId | reference |
| ImportBatches | UserId | audit |
| InvoiceAttachments | InvoiceId | reference |
| InvoiceAttachments | UploadedByUserId | audit |
| InvoiceLines | PrintingJobId | reference |
| InvoiceLines | ProductionOrderId | reference |
| Invoices | ApprovalRequestId | reference |
| Invoices | CogsJournalEntryId | reference |
| Invoices | CreatedByUserId | audit |
| Invoices | CreditHoldApprovalId | reference |
| Invoices | CreditLimitApprovalId | reference |
| Invoices | CustomerId | reference |
| Invoices | DiscountApprovalId | reference |
| Invoices | DtfOrderId | reference |
| Invoices | JournalEntryId | reference |
| Invoices | PrintingJobId | reference |
| Invoices | ProductionOrderId | reference |
| Invoices | SalesRepId | reference |
| Invoices | SourceQuoteId | reference |
| Invoices | SublimationOrderId | reference |
| ItemBarcodes | BatchId | reference |
| ItemBarcodes | ItemId | reference |
| ItemBatches | GoodsReceiptLineId | reference |
| ItemBatches | ItemId | reference |
| ItemBatches | SupplierId | reference |
| ItemBatches | WarehouseId | reference |
| ItemCategories | ParentId | polymorphic |
| ItemUnitConversions | ItemId | reference |
| Items | CategoryId | reference |
| JournalEntries | ApprovedByUserId | audit |
| JournalEntries | CreatedByUserId | audit |
| JournalEntries | PeriodId | reference |
| JournalEntries | ReferenceId | polymorphic |
| JournalEntries | ReversedEntryId | reference |
| JournalLines | CostCenterId | reference |
| LeaveBalances | EmployeeId | reference |
| LeaveRequests | ApprovedByUserId | audit |
| LeaveRequests | EmployeeId | reference |
| Licenses | MachineId | reference |
| LoanInstallments | PayrollRunId | reference |
| Loans | CashBoxId | reference |
| Loans | EmployeeId | reference |
| Loans | JournalEntryId | reference |
| Machines | StageId | reference |
| MaterialIssueLines | ItemId | reference |
| MaterialIssues | DtfOrderId | reference |
| MaterialIssues | JournalEntryId | reference |
| MaterialIssues | PrintingJobId | reference |
| MaterialIssues | ProductionOrderId | reference |
| MaterialIssues | SublimationOrderId | reference |
| MaterialIssues | WarehouseId | reference |
| MonthlyCustomerBalanceSummaries | CustomerId | reference |
| MonthlyGoals | UpdatedByUserId | audit |
| MonthlyItemFlowSummaries | ItemId | reference |
| MonthlyItemFlowSummaries | WarehouseId | reference |
| NumberGapLogs | UserId | audit |
| OrderComponents | ProductionOrderId | reference |
| OrderComponents | SourceId | polymorphic |
| OrderCostLines | ItemId | reference |
| OutboundMessages | CreatedByUserId | audit |
| OutboundMessages | PartyId | polymorphic |
| OutboundMessages | ProviderMessageId | reference |
| OutboundMessages | RelatedId | polymorphic |
| PartyContacts | PartyId | polymorphic |
| PartyFollowUps | CreatedByUserId | audit |
| PartyFollowUps | PartyId | polymorphic |
| PartyTaxProfiles | PartyId | polymorphic |
| PasswordHistories | UserId | audit |
| PaymentMethods | DefaultCashBoxId | reference |
| PayrollLines | CashBoxId | reference |
| PayrollRuns | JournalEntryId | reference |
| PriceChangeLogs | ChangedByUserId | audit |
| PriceChangeLogs | ItemId | reference |
| PrintTemplates | UpdatedByUserId | audit |
| PrintingCorrectiveActions | CreatedByUserId | audit |
| PrintingCorrectiveActions | IssueId | reference |
| PrintingCorrectiveActions | JobId | reference |
| PrintingJobs | ClosedByUserId | audit |
| PrintingJobs | CreatedByUserId | audit |
| PrintingJobs | CustomerId | reference |
| PrintingJobs | DesignId | reference |
| PrintingJobs | LastEditApprovalId | reference |
| PrintingJobs | ProductionOrderId | reference |
| PrintingMaterialIssueLines | ItemId | reference |
| PrintingMaterialIssueLines | StockMovementId | reference |
| PrintingMaterialIssues | CreatedByUserId | audit |
| PrintingMaterialIssues | JournalEntryId | reference |
| PrintingMaterialIssues | WarehouseId | reference |
| PrintingOrderPayments | JournalEntryId | reference |
| PrintingQualityIssues | JobId | reference |
| PrintingSettlements | ApprovalId | reference |
| PrintingSettlements | ClosedByUserId | audit |
| PrintingStageLogs | EmployeeId | reference |
| PrintingStageLogs | JobId | reference |
| PrintingStageLogs | PayrollLineId | reference |
| ProductionLogs | CreatedByUserId | audit |
| ProductionLogs | EmployeeId | reference |
| ProductionLogs | PayrollLineId | reference |
| ProductionLogs | ProductionOrderId | reference |
| ProductionLogs | StageId | reference |
| ProductionOrders | CustomerId | reference |
| ProductionScheduleSlots | CreatedByUserId | audit |
| ProductionScheduleSlots | MachineId | reference |
| ProductionScheduleSlots | ProductionOrderId | reference |
| ProductionScheduleSlots | StageId | reference |
| PurchaseOrders | ApprovalRequestId | reference |
| PurchaseOrders | ApprovedByUserId | audit |
| PurchaseOrders | ProductionOrderId | reference |
| PurchaseOrders | SupplierId | reference |
| PurchaseRequestLines | ItemId | reference |
| PurchaseRequests | ApprovedByUserId | audit |
| PurchaseRequests | PurchaseOrderId | reference |
| QuoteLines | ItemId | reference |
| Quotes | ConvertedOrderId | reference |
| Quotes | CreatedByUserId | audit |
| Quotes | CustomerId | reference |
| RecurringExpenses | CashBoxId | reference |
| RecurringExpenses | CostCenterId | reference |
| ReportDeliveries | CreatedByUserId | audit |
| ReportRuns | GeneratedByUserId | audit |
| RoundingEntries | JournalEntryId | reference |
| RoundingEntries | SourceId | polymorphic |
| ScheduledReports | CreatedByUserId | audit |
| SilkScreenRegistries | JobId | reference |
| StageCapacities | StageId | reference |
| StagePieceRates | EmployeeId | reference |
| StagePieceRates | StageId | reference |
| StageTimeEntries | CreatedByUserId | audit |
| StageTimeEntries | EmployeeId | reference |
| StageTimeEntries | ProductionOrderId | reference |
| StageTimeEntries | StageId | reference |
| StockAdjustments | CreatedByUserId | audit |
| StockAdjustments | JournalEntryId | reference |
| StockAdjustments | StockCountId | reference |
| StockCountLines | ItemId | reference |
| StockCountSchedules | WarehouseId | reference |
| StockCounts | ApprovedByUserId | audit |
| StockCounts | WarehouseId | reference |
| StockMovements | BatchId | reference |
| StockMovements | CostCenterId | reference |
| StockMovements | CreatedByUserId | audit |
| StockMovements | DtfOrderId | reference |
| StockMovements | PrintingJobId | reference |
| StockMovements | ProductionOrderId | reference |
| StockMovements | ReferenceId | polymorphic |
| StockReservations | CreatedByUserId | audit |
| StockReservations | MaterialIssueId | reference |
| StockReservations | SourceId | polymorphic |
| StockTransferLines | ItemId | reference |
| StockTransfers | ApprovedByUserId | audit |
| StockTransfers | CreatedByUserId | audit |
| StockTransfers | FromWarehouseId | reference |
| StockTransfers | ReceivedByUserId | audit |
| StockTransfers | SentByUserId | audit |
| StockTransfers | ToWarehouseId | reference |
| SublimationOrders | CreatedByUserId | audit |
| SublimationOrders | CustomerCustodyId | reference |
| SublimationOrders | CustomerId | reference |
| SublimationOrders | FabricItemId | reference |
| SublimationOrders | ProductionOrderId | reference |
| SublimationRolls | ItemId | reference |
| SublimationRolls | WarehouseId | reference |
| SublimationStageLogs | EmployeeId | reference |
| SupplierBillLines | BillId | reference |
| SupplierBillLines | PoLineId | reference |
| SupplierBillMatches | BillId | reference |
| SupplierBillMatches | MatchedByUserId | audit |
| SupplierBillMatches | PoId | reference |
| SupplierBills | JournalEntryId | reference |
| SupplierBills | SupplierId | reference |
| SupplierItemLastPrices | ItemId | reference |
| SupplierItemLastPrices | LastPoLineId | reference |
| SupplierItemLastPrices | SupplierId | reference |
| SupplierItemPrices | ItemId | reference |
| SupplierItemPrices | SupplierId | reference |
| SupplierItemPrices | UpdatedByUserId | audit |
| SupplierItems | ItemId | reference |
| SupplierReturns | ItemId | reference |
| SupplierReturns | JournalEntryId | reference |
| SupplierReturns | ReceiptId | reference |
| SupplierReturns | SupplierId | reference |
| UserNotifications | CreatedByUserId | audit |
| UserNotifications | UserId | audit |
| UserSessions | UserId | audit |
| Users | EmployeeId | reference |
| VoucherAllocations | TargetId | reference |
| Vouchers | CashBoxId | reference |
| Vouchers | CreatedByUserId | audit |
| Vouchers | JournalEntryId | reference |
| Vouchers | PartyId | polymorphic |
| Vouchers | ToCashBoxId | reference |
| Warehouses | BranchId | reference |
| Warehouses | ParentWarehouseId | reference |
| WasteLogs | PrintingJobId | reference |
| WasteLogs | ProductionOrderId | reference |
| WasteLogs | ResponsibleEmployeeId | reference |
| WasteLogs | StageId | reference |
| WhtCertificates | CreatedByUserId | audit |
| WhtCertificates | JournalEntryId | reference |
| WhtCertificates | SupplierId | reference |
| WhtCertificates | VoucherId | reference |
| WorkshopCustodies | CreatedByUserId | audit |
| WorkshopCustodies | CustodianEmployeeId | reference |
| WorkshopCustodies | WarehouseId | reference |
| WorkshopCustodyLines | ItemId | reference |
