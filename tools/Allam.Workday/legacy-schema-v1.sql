CREATE TABLE "AccountMappings" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_AccountMappings" PRIMARY KEY AUTOINCREMENT,
    "MappingKey" TEXT NOT NULL,
    "AccountCode" TEXT NOT NULL,
    "Description" TEXT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "Accounts" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Accounts" PRIMARY KEY AUTOINCREMENT,
    "Code" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "AccountType" TEXT NOT NULL,
    "ParentId" INTEGER NULL,
    "NormalSide" TEXT NOT NULL,
    "IsHeader" INTEGER NOT NULL,
    "IsActive" INTEGER NOT NULL,
    "Balance" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "AlertAcknowledgements" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_AlertAcknowledgements" PRIMARY KEY AUTOINCREMENT,
    "AlertKey" TEXT NOT NULL,
    "AcknowledgedAt" TEXT NOT NULL,
    "UserId" INTEGER NULL
);
CREATE TABLE "AppErrorLogs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_AppErrorLogs" PRIMARY KEY AUTOINCREMENT,
    "At" TEXT NOT NULL,
    "Screen" TEXT NULL,
    "Message" TEXT NOT NULL,
    "Detail" TEXT NULL,
    "UserName" TEXT NULL,
    "MachineName" TEXT NULL
);
CREATE TABLE "AppSettings" (
    "Key" TEXT NOT NULL CONSTRAINT "PK_AppSettings" PRIMARY KEY,
    "Value" TEXT NOT NULL,
    "DataType" TEXT NOT NULL,
    "MinValue" TEXT NULL,
    "MaxValue" TEXT NULL
);
CREATE TABLE "ApprovalRecords" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ApprovalRecords" PRIMARY KEY AUTOINCREMENT,
    "Scope" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "EntityType" TEXT NOT NULL,
    "EntityId" INTEGER NOT NULL,
    "Amount" TEXT NULL,
    "Pct" TEXT NULL,
    "Reason" TEXT NULL,
    "RequestedByUserId" INTEGER NULL,
    "RequestedByName" TEXT NULL,
    "ApprovedByName" TEXT NOT NULL,
    "ApprovedByUserId" INTEGER NULL,
    "ApprovedAt" TEXT NOT NULL
);
CREATE TABLE "ApprovalRequests" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ApprovalRequests" PRIMARY KEY AUTOINCREMENT,
    "ActionKey" TEXT NOT NULL,
    "EntityName" TEXT NOT NULL,
    "EntityId" TEXT NULL,
    "PayloadJson" TEXT NULL,
    "Status" TEXT NOT NULL,
    "Note" TEXT NULL,
    "RequestedByUserId" INTEGER NULL,
    "RequestedAt" TEXT NOT NULL,
    "DecidedByUserId" INTEGER NULL,
    "DecidedAt" TEXT NULL
);
CREATE TABLE "Attendance" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Attendance" PRIMARY KEY AUTOINCREMENT,
    "EmployeeId" INTEGER NOT NULL,
    "WorkDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "CheckIn" TEXT NULL,
    "CheckOut" TEXT NULL,
    "LateMinutes" INTEGER NOT NULL,
    "OvertimeHours" TEXT NOT NULL,
    "DeductionAmount" TEXT NOT NULL,
    "Note" TEXT NULL
);
CREATE TABLE "AuditLogs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_AuditLogs" PRIMARY KEY AUTOINCREMENT,
    "UserId" INTEGER NULL,
    "Action" TEXT NOT NULL,
    "EntityName" TEXT NOT NULL,
    "EntityId" TEXT NULL,
    "OldValueJson" TEXT NULL,
    "NewValueJson" TEXT NULL,
    "At" TEXT NOT NULL,
    "Reason" TEXT NULL,
    "MachineName" TEXT NULL
);
CREATE TABLE "BackupLogs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_BackupLogs" PRIMARY KEY AUTOINCREMENT,
    "FilePath" TEXT NOT NULL,
    "TriggerType" TEXT NOT NULL,
    "SizeBytes" INTEGER NOT NULL,
    "IntegrityOk" INTEGER NOT NULL,
    "At" TEXT NOT NULL,
    "Note" TEXT NULL
);
CREATE TABLE "BankReconciliations" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_BankReconciliations" PRIMARY KEY AUTOINCREMENT,
    "BankAccountCode" TEXT NOT NULL,
    "StatementDate" TEXT NOT NULL,
    "StatementClosing" TEXT NOT NULL,
    "LedgerBalance" TEXT NOT NULL,
    "Difference" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL
);
CREATE TABLE "BankStatementLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_BankStatementLines" PRIMARY KEY AUTOINCREMENT,
    "ReconciliationId" INTEGER NOT NULL,
    "TxDate" TEXT NOT NULL,
    "Reference" TEXT NULL,
    "Description" TEXT NULL,
    "Amount" TEXT NOT NULL,
    "MatchedJournalEntryId" INTEGER NULL,
    "IsCleared" INTEGER NOT NULL,
    "MatchType" TEXT NULL,
    CONSTRAINT "FK_BankStatementLines_BankReconciliations_ReconciliationId" FOREIGN KEY ("ReconciliationId") REFERENCES "BankReconciliations" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "CashBoxes" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_CashBoxes" PRIMARY KEY AUTOINCREMENT,
    "Code" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "BoxType" TEXT NOT NULL,
    "AccountCode" TEXT NOT NULL,
    "Balance" TEXT NOT NULL,
    "Custodian" TEXT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "ChangeLogEntries" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ChangeLogEntries" PRIMARY KEY AUTOINCREMENT,
    "EntityType" TEXT NOT NULL,
    "EntityId" INTEGER NOT NULL,
    "FieldName" TEXT NOT NULL,
    "OldValue" TEXT NULL,
    "NewValue" TEXT NULL,
    "Reason" TEXT NULL,
    "ApprovalId" INTEGER NULL,
    "ChangedByUserId" INTEGER NULL,
    "ChangedByName" TEXT NULL,
    "ChangedAt" TEXT NOT NULL
);
CREATE TABLE "Cheques" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Cheques" PRIMARY KEY AUTOINCREMENT,
    "ChequeNumber" TEXT NOT NULL,
    "Direction" TEXT NOT NULL,
    "BankName" TEXT NULL,
    "DueDate" TEXT NOT NULL,
    "Amount" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "BounceFee" TEXT NOT NULL,
    "BankAccountCode" TEXT NULL,
    "JournalEntryId" INTEGER NULL,
    "PartyType" TEXT NULL,
    "PartyId" INTEGER NULL,
    "CashBoxId" INTEGER NULL,
    "Notes" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL
);
CREATE TABLE "CostCenters" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_CostCenters" PRIMARY KEY AUTOINCREMENT,
    "Code" TEXT NOT NULL,
    "NameAr" TEXT NOT NULL,
    "IsActive" INTEGER NOT NULL
);
CREATE TABLE "CostLayers" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_CostLayers" PRIMARY KEY AUTOINCREMENT,
    "ItemId" INTEGER NOT NULL,
    "SourceType" TEXT NOT NULL,
    "SourceMovementId" INTEGER NULL,
    "QtyIn" TEXT NOT NULL,
    "QtyRemaining" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    CONSTRAINT "CK_CostLayers_QtyRemaining" CHECK (CAST([QtyRemaining] AS REAL) >= 0)
);
CREATE TABLE "CreditNoteLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_CreditNoteLines" PRIMARY KEY AUTOINCREMENT,
    "CreditNoteId" INTEGER NOT NULL,
    "Description" TEXT NULL,
    "Amount" TEXT NOT NULL,
    "ItemId" INTEGER NULL,
    "Qty" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    CONSTRAINT "FK_CreditNoteLines_CreditNotes_CreditNoteId" FOREIGN KEY ("CreditNoteId") REFERENCES "CreditNotes" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "CreditNotes" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_CreditNotes" PRIMARY KEY AUTOINCREMENT,
    "NoteNumber" TEXT NOT NULL,
    "InvoiceId" INTEGER NOT NULL,
    "CustomerId" INTEGER NOT NULL,
    "IssueDate" TEXT NOT NULL,
    "Reason" TEXT NULL,
    "Subtotal" TEXT NOT NULL,
    "VatAmount" TEXT NOT NULL,
    "Total" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL,
    "StockReturned" INTEGER NOT NULL,
    "WarehouseId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "Customers" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Customers" PRIMARY KEY AUTOINCREMENT,
    "Code" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Phone" TEXT NULL,
    "TaxRegNo" TEXT NULL,
    "CommRegNo" TEXT NULL,
    "Address" TEXT NULL,
    "PaymentTermsDays" INTEGER NOT NULL,
    "CreditLimit" TEXT NOT NULL,
    "CreditWarningPct" TEXT NOT NULL,
    "Category" TEXT NOT NULL,
    "PaymentTermsText" TEXT NULL,
    "DeliveryAddress" TEXT NULL,
    "DeliveryContactName" TEXT NULL,
    "DeliveryContactPhone" TEXT NULL,
    "Notes" TEXT NULL,
    "OpeningBalance" TEXT NOT NULL,
    "Balance" TEXT NOT NULL,
    "CreditBalance" TEXT NOT NULL,
    "DefaultVatTreatment" TEXT NOT NULL,
    "IsDeleted" INTEGER NOT NULL,
    "DeletedAt" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "DashboardCardPreferences" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_DashboardCardPreferences" PRIMARY KEY AUTOINCREMENT,
    "UserId" INTEGER NOT NULL,
    "CardKey" TEXT NOT NULL,
    "SortOrder" INTEGER NOT NULL,
    "IsHidden" INTEGER NOT NULL
);
CREATE TABLE "DeliveryNotes" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_DeliveryNotes" PRIMARY KEY AUTOINCREMENT,
    "DeliveryNumber" TEXT NOT NULL,
    "ProductionOrderId" INTEGER NOT NULL,
    "DeliveryDate" TEXT NOT NULL,
    "Qty" INTEGER NOT NULL,
    "Notes" TEXT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "DepreciationEntries" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_DepreciationEntries" PRIMARY KEY AUTOINCREMENT,
    "AssetId" INTEGER NOT NULL,
    "Month" TEXT NOT NULL,
    "Amount" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL,
    "At" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL
);
CREATE TABLE "DocSequences" (
    "DocType" TEXT NOT NULL,
    "Year" INTEGER NOT NULL,
    "LastSeq" INTEGER NOT NULL,
    CONSTRAINT "PK_DocSequences" PRIMARY KEY ("DocType", "Year")
);
CREATE TABLE "DocumentNumberRules" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_DocumentNumberRules" PRIMARY KEY AUTOINCREMENT,
    "DocType" TEXT NOT NULL,
    "Prefix" TEXT NOT NULL,
    "StartNumber" INTEGER NOT NULL,
    "Padding" INTEGER NOT NULL,
    "ResetYearly" INTEGER NOT NULL,
    "IsActive" INTEGER NOT NULL
);
CREATE TABLE "EmployeeAdjustments" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_EmployeeAdjustments" PRIMARY KEY AUTOINCREMENT,
    "EmployeeId" INTEGER NOT NULL,
    "Kind" TEXT NOT NULL,
    "Amount" TEXT NOT NULL,
    "Reason" TEXT NOT NULL,
    "EffectiveDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "ApprovedByUserId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "EmployeeDocuments" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_EmployeeDocuments" PRIMARY KEY AUTOINCREMENT,
    "EmployeeId" INTEGER NOT NULL,
    "Kind" TEXT NOT NULL,
    "Title" TEXT NOT NULL,
    "FilePath" TEXT NULL,
    "Note" TEXT NULL,
    "IssuedOn" TEXT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "EmployeeJobHistory" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_EmployeeJobHistory" PRIMARY KEY AUTOINCREMENT,
    "EmployeeId" INTEGER NOT NULL,
    "EventKind" TEXT NOT NULL,
    "EventDate" TEXT NOT NULL,
    "Title" TEXT NULL,
    "Department" TEXT NULL,
    "Note" TEXT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "EmployeeStageRates" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_EmployeeStageRates" PRIMARY KEY AUTOINCREMENT,
    "EmployeeId" INTEGER NOT NULL,
    "StageId" INTEGER NOT NULL,
    "PieceRate" TEXT NOT NULL
);
CREATE TABLE "Employees" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Employees" PRIMARY KEY AUTOINCREMENT,
    "Code" TEXT NOT NULL,
    "FullName" TEXT NOT NULL,
    "Department" TEXT NOT NULL,
    "JobTitle" TEXT NOT NULL,
    "Phone" TEXT NULL,
    "NationalId" TEXT NULL,
    "PayType" TEXT NOT NULL,
    "BaseSalaryOrRate" TEXT NOT NULL,
    "ShiftId" INTEGER NULL,
    "FixedAllowance" TEXT NOT NULL,
    "HireDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "IsDeleted" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "ExpensePayments" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ExpensePayments" PRIMARY KEY AUTOINCREMENT,
    "ExpenseId" INTEGER NOT NULL,
    "PaymentDate" TEXT NOT NULL,
    "Amount" TEXT NOT NULL,
    "Method" TEXT NOT NULL,
    "CashBoxId" INTEGER NULL
);
CREATE TABLE "Expenses" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Expenses" PRIMARY KEY AUTOINCREMENT,
    "Title" TEXT NOT NULL,
    "Category" TEXT NOT NULL,
    "ExpenseDate" TEXT NOT NULL,
    "Amount" TEXT NOT NULL,
    "VatTreatment" TEXT NOT NULL,
    "VatAmount" TEXT NOT NULL,
    "CostCenterId" INTEGER NULL,
    "CashBoxId" INTEGER NULL,
    "Status" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL,
    "AttachmentPath" TEXT NULL,
    "IsDeleted" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "FiscalPeriods" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_FiscalPeriods" PRIMARY KEY AUTOINCREMENT,
    "FiscalYearId" INTEGER NOT NULL,
    "PeriodNo" INTEGER NOT NULL,
    "NameAr" TEXT NOT NULL,
    "StartDate" TEXT NOT NULL,
    "EndDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "ReopenReason" TEXT NULL,
    "RowVersion" BLOB NOT NULL,
    CONSTRAINT "FK_FiscalPeriods_FiscalYears_FiscalYearId" FOREIGN KEY ("FiscalYearId") REFERENCES "FiscalYears" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "FiscalYears" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_FiscalYears" PRIMARY KEY AUTOINCREMENT,
    "YearCode" INTEGER NOT NULL,
    "StartDate" TEXT NOT NULL,
    "EndDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "FixedAssets" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_FixedAssets" PRIMARY KEY AUTOINCREMENT,
    "AssetCode" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Category" TEXT NULL,
    "Cost" TEXT NOT NULL,
    "ResidualValue" TEXT NOT NULL,
    "UsefulLifeMonths" INTEGER NOT NULL,
    "AccumDepreciation" TEXT NOT NULL,
    "PurchaseDate" TEXT NOT NULL,
    "AssetAccountCode" TEXT NOT NULL,
    "AccumAccountCode" TEXT NOT NULL,
    "DeprExpenseAccountCode" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "CostCenterId" INTEGER NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "GoodsReceiptLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_GoodsReceiptLines" PRIMARY KEY AUTOINCREMENT,
    "ReceiptId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "ReceivedQty" TEXT NOT NULL,
    "AcceptedQty" TEXT NOT NULL,
    "RejectedQty" TEXT NOT NULL,
    "RejectReason" TEXT NULL,
    "UnitPrice" TEXT NOT NULL,
    "AllocatedLandedCost" TEXT NOT NULL,
    "LotNo" TEXT NULL,
    "ExpiryDate" TEXT NULL,
    CONSTRAINT "FK_GoodsReceiptLines_GoodsReceipts_ReceiptId" FOREIGN KEY ("ReceiptId") REFERENCES "GoodsReceipts" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "GoodsReceipts" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_GoodsReceipts" PRIMARY KEY AUTOINCREMENT,
    "ReceiptNumber" TEXT NOT NULL,
    "PoId" INTEGER NULL,
    "SupplierId" INTEGER NOT NULL,
    "ReceiptDate" TEXT NOT NULL,
    "LandedCostTotal" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "ImportBatches" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ImportBatches" PRIMARY KEY AUTOINCREMENT,
    "Kind" TEXT NOT NULL,
    "FileName" TEXT NOT NULL,
    "RowCount" INTEGER NOT NULL,
    "CreatedCount" INTEGER NOT NULL,
    "ErrorCount" INTEGER NOT NULL,
    "Status" TEXT NULL,
    "At" TEXT NOT NULL,
    "UserId" INTEGER NULL
);
CREATE TABLE "InvoiceLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_InvoiceLines" PRIMARY KEY AUTOINCREMENT,
    "InvoiceId" INTEGER NOT NULL,
    "LineNo" INTEGER NOT NULL,
    "ItemId" INTEGER NULL,
    "Description" TEXT NULL,
    "Qty" TEXT NOT NULL,
    "UnitPrice" TEXT NOT NULL,
    "Discount" TEXT NOT NULL,
    "Net" TEXT NOT NULL,
    "VatRatePct" TEXT NOT NULL,
    "Vat" TEXT NOT NULL,
    "Total" TEXT NOT NULL,
    "PrintingJobId" INTEGER NULL,
    "ProductionOrderId" INTEGER NULL,
    "DeliveredQty" TEXT NOT NULL,
    CONSTRAINT "FK_InvoiceLines_Invoices_InvoiceId" FOREIGN KEY ("InvoiceId") REFERENCES "Invoices" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "InvoicePayments" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_InvoicePayments" PRIMARY KEY AUTOINCREMENT,
    "InvoiceId" INTEGER NOT NULL,
    "PaymentDate" TEXT NOT NULL,
    "Amount" TEXT NOT NULL,
    "Method" TEXT NOT NULL,
    "CashBoxId" INTEGER NULL,
    "Reference" TEXT NULL,
    "Notes" TEXT NULL,
    "ChequeId" INTEGER NULL,
    "JournalEntryId" INTEGER NULL,
    "VoucherId" INTEGER NULL,
    CONSTRAINT "FK_InvoicePayments_Invoices_InvoiceId" FOREIGN KEY ("InvoiceId") REFERENCES "Invoices" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "Invoices" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Invoices" PRIMARY KEY AUTOINCREMENT,
    "InvoiceNumber" TEXT NOT NULL,
    "CustomerId" INTEGER NOT NULL,
    "ProductionOrderId" INTEGER NULL,
    "PrintingJobId" INTEGER NULL,
    "SourceQuoteId" INTEGER NULL,
    "InvoiceDate" TEXT NOT NULL,
    "DueDate" TEXT NULL,
    "Status" TEXT NOT NULL,
    "Subtotal" TEXT NOT NULL,
    "DiscountKind" TEXT NOT NULL,
    "DiscountValue" TEXT NOT NULL,
    "DiscountAmount" TEXT NOT NULL,
    "AdditionAmount" TEXT NOT NULL,
    "AdditionNote" TEXT NULL,
    "VatAmount" TEXT NOT NULL,
    "VatRatePct" TEXT NOT NULL,
    "Total" TEXT NOT NULL,
    "PaidAmount" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL,
    "DiscountApprovalId" INTEGER NULL,
    "CreditLimitApprovalId" INTEGER NULL,
    "IsDeleted" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL,
    "RowVersion" BLOB NOT NULL,
    CONSTRAINT "CK_Invoices_Total" CHECK (CAST([Total] AS REAL) = CAST([Subtotal] AS REAL) + CAST([AdditionAmount] AS REAL) + CAST([VatAmount] AS REAL))
);
CREATE TABLE "ItemBatches" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ItemBatches" PRIMARY KEY AUTOINCREMENT,
    "ItemId" INTEGER NOT NULL,
    "WarehouseId" INTEGER NOT NULL,
    "LotNo" TEXT NOT NULL,
    "ExpiryDate" TEXT NULL,
    "QtyReceived" TEXT NOT NULL,
    "QtyRemaining" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    "SupplierId" INTEGER NULL,
    "GoodsReceiptLineId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "ItemCategories" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ItemCategories" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "ParentId" INTEGER NULL,
    "IsDeleted" INTEGER NOT NULL
);
CREATE TABLE "Items" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Items" PRIMARY KEY AUTOINCREMENT,
    "Sku" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "CategoryId" INTEGER NULL,
    "BaseUnit" TEXT NULL,
    "SalePrice" TEXT NOT NULL,
    "MinQty" TEXT NOT NULL,
    "AvgCost" TEXT NOT NULL,
    "MaterialKind" TEXT NULL,
    "IsActive" INTEGER NOT NULL,
    "IsDeleted" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "JournalEntries" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_JournalEntries" PRIMARY KEY AUTOINCREMENT,
    "EntryNumber" TEXT NOT NULL,
    "JournalType" TEXT NOT NULL,
    "FiscalYear" INTEGER NOT NULL,
    "PeriodId" INTEGER NULL,
    "EntryDate" TEXT NOT NULL,
    "Description" TEXT NULL,
    "ReferenceType" TEXT NULL,
    "ReferenceId" INTEGER NULL,
    "IsPosted" INTEGER NOT NULL,
    "ReversedEntryId" INTEGER NULL,
    "AttachmentPath" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "JournalLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_JournalLines" PRIMARY KEY AUTOINCREMENT,
    "JournalEntryId" INTEGER NOT NULL,
    "AccountId" INTEGER NOT NULL,
    "Debit" TEXT NOT NULL,
    "Credit" TEXT NOT NULL,
    "CostCenterId" INTEGER NULL,
    "Description" TEXT NULL,
    CONSTRAINT "CK_JournalLines_DebitCredit" CHECK (CAST([Debit] AS REAL) >= 0 AND CAST([Credit] AS REAL) >= 0 AND ((CAST([Debit] AS REAL) > 0 AND CAST([Credit] AS REAL) = 0) OR (CAST([Credit] AS REAL) > 0 AND CAST([Debit] AS REAL) = 0))),
    CONSTRAINT "FK_JournalLines_JournalEntries_JournalEntryId" FOREIGN KEY ("JournalEntryId") REFERENCES "JournalEntries" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "LeaveRequests" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LeaveRequests" PRIMARY KEY AUTOINCREMENT,
    "EmployeeId" INTEGER NOT NULL,
    "LeaveType" TEXT NOT NULL,
    "FromDate" TEXT NOT NULL,
    "ToDate" TEXT NOT NULL,
    "Days" INTEGER NOT NULL,
    "Status" TEXT NOT NULL,
    "ApprovedByUserId" INTEGER NULL
);
CREATE TABLE "Licenses" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Licenses" PRIMARY KEY AUTOINCREMENT,
    "LicenseKey" TEXT NOT NULL,
    "CustomerName" TEXT NULL,
    "MachineId" TEXT NOT NULL,
    "IssuedAt" TEXT NOT NULL,
    "ExpiresAt" TEXT NOT NULL,
    "Features" TEXT NULL,
    "Status" TEXT NOT NULL
);
CREATE TABLE "Loans" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Loans" PRIMARY KEY AUTOINCREMENT,
    "EmployeeId" INTEGER NOT NULL,
    "Amount" TEXT NOT NULL,
    "InstallmentCount" INTEGER NOT NULL,
    "InstallmentAmount" TEXT NOT NULL,
    "Remaining" TEXT NOT NULL,
    "StartMonth" TEXT NOT NULL,
    "CashBoxId" INTEGER NULL,
    "JournalEntryId" INTEGER NULL,
    "Status" TEXT NOT NULL
);
CREATE TABLE "LoginAttempts" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LoginAttempts" PRIMARY KEY AUTOINCREMENT,
    "UserName" TEXT NOT NULL,
    "At" TEXT NOT NULL,
    "Success" INTEGER NOT NULL,
    "Method" TEXT NOT NULL,
    "Reason" TEXT NULL,
    "MachineName" TEXT NULL
);
CREATE TABLE "MaterialIssueLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_MaterialIssueLines" PRIMARY KEY AUTOINCREMENT,
    "IssueId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "Qty" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    "TotalCost" TEXT NOT NULL,
    "Note" TEXT NULL,
    CONSTRAINT "FK_MaterialIssueLines_MaterialIssues_IssueId" FOREIGN KEY ("IssueId") REFERENCES "MaterialIssues" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "MaterialIssues" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_MaterialIssues" PRIMARY KEY AUTOINCREMENT,
    "IssueNumber" TEXT NOT NULL,
    "ProductionOrderId" INTEGER NOT NULL,
    "IssueDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL,
    "PrintingJobId" INTEGER NULL,
    "WarehouseId" INTEGER NULL,
    "PostedAt" TEXT NULL,
    "CancelReason" TEXT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "MonthlyGoals" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_MonthlyGoals" PRIMARY KEY AUTOINCREMENT,
    "Year" INTEGER NOT NULL,
    "Month" INTEGER NOT NULL,
    "SalesTarget" TEXT NOT NULL,
    "ProductionTarget" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "UpdatedByUserId" INTEGER NULL
);
CREATE TABLE "OrderCostLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_OrderCostLines" PRIMARY KEY AUTOINCREMENT,
    "ProductionOrderId" INTEGER NOT NULL,
    "Category" TEXT NOT NULL,
    "Description" TEXT NULL,
    "ItemId" INTEGER NULL,
    "Qty" TEXT NOT NULL,
    "Estimated" TEXT NOT NULL,
    "Actual" TEXT NOT NULL,
    CONSTRAINT "FK_OrderCostLines_ProductionOrders_ProductionOrderId" FOREIGN KEY ("ProductionOrderId") REFERENCES "ProductionOrders" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "OrderStageProgress" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_OrderStageProgress" PRIMARY KEY AUTOINCREMENT,
    "ProductionOrderId" INTEGER NOT NULL,
    "StageId" INTEGER NOT NULL,
    "QtyCompleted" INTEGER NOT NULL,
    "Status" TEXT NOT NULL,
    "StartDate" TEXT NULL,
    "EndDate" TEXT NULL,
    "RowVersion" BLOB NOT NULL,
    CONSTRAINT "FK_OrderStageProgress_ProductionOrders_ProductionOrderId" FOREIGN KEY ("ProductionOrderId") REFERENCES "ProductionOrders" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_OrderStageProgress_ProductionStages_StageId" FOREIGN KEY ("StageId") REFERENCES "ProductionStages" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PartyContacts" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PartyContacts" PRIMARY KEY AUTOINCREMENT,
    "PartyType" TEXT NOT NULL,
    "PartyId" INTEGER NOT NULL,
    "Name" TEXT NOT NULL,
    "Role" TEXT NULL,
    "Phone" TEXT NULL,
    "Email" TEXT NULL,
    "IsPrimary" INTEGER NOT NULL
);
CREATE TABLE "PartyFollowUps" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PartyFollowUps" PRIMARY KEY AUTOINCREMENT,
    "PartyType" TEXT NOT NULL,
    "PartyId" INTEGER NOT NULL,
    "ContactDate" TEXT NOT NULL,
    "NextDate" TEXT NULL,
    "Channel" TEXT NOT NULL,
    "Result" TEXT NULL,
    "Notes" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL
);
CREATE TABLE "PartyTaxProfiles" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PartyTaxProfiles" PRIMARY KEY AUTOINCREMENT,
    "PartyType" TEXT NOT NULL,
    "PartyId" INTEGER NOT NULL,
    "TaxType" TEXT NOT NULL,
    "TaxNo" TEXT NULL
);
CREATE TABLE "PasswordHistories" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PasswordHistories" PRIMARY KEY AUTOINCREMENT,
    "UserId" INTEGER NOT NULL,
    "PasswordHash" TEXT NOT NULL,
    "ChangedAt" TEXT NOT NULL
);
CREATE TABLE "PaymentMethods" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PaymentMethods" PRIMARY KEY AUTOINCREMENT,
    "NameAr" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "DefaultCashBoxId" INTEGER NULL,
    "IsActive" INTEGER NOT NULL,
    "SortOrder" INTEGER NOT NULL
);
CREATE TABLE "PayrollLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PayrollLines" PRIMARY KEY AUTOINCREMENT,
    "PayrollRunId" INTEGER NOT NULL,
    "EmployeeId" INTEGER NOT NULL,
    "BaseAmount" TEXT NOT NULL,
    "PieceworkAmount" TEXT NOT NULL,
    "OvertimeAmount" TEXT NOT NULL,
    "AllowanceAmount" TEXT NOT NULL,
    "BonusAmount" TEXT NOT NULL,
    "LoanDeduction" TEXT NOT NULL,
    "AbsenceDeduction" TEXT NOT NULL,
    "OtherDeductions" TEXT NOT NULL,
    "NetPay" TEXT NOT NULL,
    "DisbursedAmount" TEXT NOT NULL,
    "DisbursedAt" TEXT NULL,
    "CashBoxId" INTEGER NULL,
    CONSTRAINT "FK_PayrollLines_PayrollRuns_PayrollRunId" FOREIGN KEY ("PayrollRunId") REFERENCES "PayrollRuns" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PayrollRuns" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PayrollRuns" PRIMARY KEY AUTOINCREMENT,
    "Month" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "TotalNet" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL,
    "LockedAt" TEXT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "PrintTemplates" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintTemplates" PRIMARY KEY AUTOINCREMENT,
    "DocType" TEXT NOT NULL,
    "Title" TEXT NULL,
    "HeaderLine" TEXT NULL,
    "FooterLine" TEXT NULL,
    "LogoPath" TEXT NULL,
    "Signature1" TEXT NULL,
    "Signature2" TEXT NULL,
    "Signature3" TEXT NULL,
    "ShowLogo" INTEGER NOT NULL,
    "ShowSignatures" INTEGER NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "UpdatedByUserId" INTEGER NULL
);
CREATE TABLE "PrintingCostLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingCostLines" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "Category" TEXT NOT NULL,
    "Description" TEXT NULL,
    "IsFixed" INTEGER NOT NULL,
    "Amount" TEXT NOT NULL,
    "Basis" TEXT NULL,
    CONSTRAINT "FK_PrintingCostLines_PrintingJobs_JobId" FOREIGN KEY ("JobId") REFERENCES "PrintingJobs" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingFabricColorLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingFabricColorLines" PRIMARY KEY AUTOINCREMENT,
    "FabricColorId" INTEGER NOT NULL,
    "ColorNo" INTEGER NOT NULL,
    "ColorName" TEXT NOT NULL,
    "ScreenNo" TEXT NULL,
    CONSTRAINT "FK_PrintingFabricColorLines_PrintingFabricColors_FabricColorId" FOREIGN KEY ("FabricColorId") REFERENCES "PrintingFabricColors" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingFabricColors" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingFabricColors" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "FabricColorName" TEXT NOT NULL,
    "PrintOrder" INTEGER NOT NULL,
    "Notes" TEXT NULL,
    CONSTRAINT "FK_PrintingFabricColors_PrintingJobs_JobId" FOREIGN KEY ("JobId") REFERENCES "PrintingJobs" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingJobColors" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingJobColors" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "ColorNo" INTEGER NOT NULL,
    "ColorName" TEXT NOT NULL,
    "InkType" TEXT NULL,
    "ScreenNo" TEXT NULL,
    "PrintOrder" INTEGER NOT NULL,
    "InkGramsPerPiece" TEXT NOT NULL,
    "PrintAreaCm2" TEXT NOT NULL,
    "CoveragePct" TEXT NOT NULL,
    "GramsPerCm2" TEXT NOT NULL,
    "InkPricePerKg" TEXT NOT NULL,
    "DirectGramsPer1000Pieces" TEXT NULL,
    CONSTRAINT "FK_PrintingJobColors_PrintingJobs_JobId" FOREIGN KEY ("JobId") REFERENCES "PrintingJobs" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingJobSizes" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingJobSizes" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "SizeName" TEXT NOT NULL,
    "QtyRequired" INTEGER NOT NULL,
    "QtyPrinted" INTEGER NOT NULL,
    "DefectQty" INTEGER NOT NULL,
    "DropNeckCm" TEXT NOT NULL,
    "DropSleeveCm" TEXT NOT NULL,
    "DropWidthCm" TEXT NOT NULL,
    CONSTRAINT "FK_PrintingJobSizes_PrintingJobs_JobId" FOREIGN KEY ("JobId") REFERENCES "PrintingJobs" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingJobs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingJobs" PRIMARY KEY AUTOINCREMENT,
    "JobNumber" TEXT NOT NULL,
    "ProductionOrderId" INTEGER NULL,
    "CustomerId" INTEGER NOT NULL,
    "DesignName" TEXT NULL,
    "ArtworkPath" TEXT NULL,
    "QtyRequired" INTEGER NOT NULL,
    "QtyPrinted" INTEGER NOT NULL,
    "DefectQty" INTEGER NOT NULL,
    "BlanksSource" TEXT NOT NULL,
    "ColorsCount" INTEGER NOT NULL,
    "ScreensCount" INTEGER NOT NULL,
    "InkType" TEXT NULL,
    "PrintLocation" TEXT NULL,
    "MeshCount" INTEGER NULL,
    "DryerTemp" INTEGER NULL,
    "Status" TEXT NOT NULL,
    "DesignImage" TEXT NULL,
    "FilmReady" INTEGER NOT NULL,
    "ScreensReady" INTEGER NOT NULL,
    "Notes" TEXT NULL,
    "CostPerPiece" TEXT NOT NULL,
    "SalePricePerPiece" TEXT NOT NULL,
    "IsSettled" INTEGER NOT NULL,
    "SettledAmount" TEXT NULL,
    "SettledDate" TEXT NULL,
    "MaterialActualCost" TEXT NOT NULL,
    "ClosedAt" TEXT NULL,
    "ClosedByUserId" INTEGER NULL,
    "ClosedByName" TEXT NULL,
    "SettlementDiscount" TEXT NOT NULL,
    "SettlementDifference" TEXT NOT NULL,
    "CloseNotes" TEXT NULL,
    "LastEditApprovalId" INTEGER NULL,
    "IsDeleted" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "PrintingMaterialIssueLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingMaterialIssueLines" PRIMARY KEY AUTOINCREMENT,
    "IssueId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "Qty" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    "TotalCost" TEXT NOT NULL,
    "StockMovementId" INTEGER NULL,
    CONSTRAINT "FK_PrintingMaterialIssueLines_PrintingMaterialIssues_IssueId" FOREIGN KEY ("IssueId") REFERENCES "PrintingMaterialIssues" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingMaterialIssues" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingMaterialIssues" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "IssueNumber" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "WarehouseId" INTEGER NOT NULL,
    "IssueDate" TEXT NOT NULL,
    "TotalCost" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "JournalEntryId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL,
    CONSTRAINT "FK_PrintingMaterialIssues_PrintingJobs_JobId" FOREIGN KEY ("JobId") REFERENCES "PrintingJobs" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingOrderPayments" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingOrderPayments" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "Amount" TEXT NOT NULL,
    "PaymentDate" TEXT NOT NULL,
    "Method" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "JournalEntryId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL,
    CONSTRAINT "FK_PrintingOrderPayments_PrintingJobs_JobId" FOREIGN KEY ("JobId") REFERENCES "PrintingJobs" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingQualityIssues" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingQualityIssues" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "IssueDate" TEXT NOT NULL,
    "IssueType" TEXT NOT NULL,
    "Qty" INTEGER NOT NULL,
    "ReprintQty" INTEGER NOT NULL,
    "Reason" TEXT NULL,
    "Action" TEXT NULL,
    "Cost" TEXT NOT NULL,
    "ReprintCost" TEXT NOT NULL,
    "PrintingJobId" INTEGER NULL,
    CONSTRAINT "FK_PrintingQualityIssues_PrintingJobs_PrintingJobId" FOREIGN KEY ("PrintingJobId") REFERENCES "PrintingJobs" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingSettlements" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingSettlements" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "SettleDate" TEXT NOT NULL,
    "AmountDue" TEXT NOT NULL,
    "Collected" TEXT NOT NULL,
    "Discount" TEXT NOT NULL,
    "Difference" TEXT NOT NULL,
    "Method" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "ApprovalId" INTEGER NULL,
    "ClosedByUserId" INTEGER NULL,
    "ClosedByName" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    CONSTRAINT "FK_PrintingSettlements_PrintingJobs_JobId" FOREIGN KEY ("JobId") REFERENCES "PrintingJobs" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PrintingStageLogs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrintingStageLogs" PRIMARY KEY AUTOINCREMENT,
    "JobId" INTEGER NOT NULL,
    "Stage" TEXT NOT NULL,
    "WorkDate" TEXT NOT NULL,
    "QtyIn" INTEGER NOT NULL,
    "QtyOut" INTEGER NOT NULL,
    "QtyDefect" INTEGER NOT NULL,
    "EmployeeId" INTEGER NULL,
    "MinutesWorked" INTEGER NOT NULL,
    "PieceRate" TEXT NOT NULL,
    "Wage" TEXT NOT NULL,
    "PayrollLineId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "ProductionLogs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ProductionLogs" PRIMARY KEY AUTOINCREMENT,
    "ProductionOrderId" INTEGER NOT NULL,
    "StageId" INTEGER NULL,
    "EmployeeId" INTEGER NULL,
    "WorkDate" TEXT NOT NULL,
    "QtyGood" INTEGER NOT NULL,
    "QtyDefect" INTEGER NOT NULL,
    "QtyRework" INTEGER NOT NULL,
    "DefectReason" TEXT NULL,
    "MinutesWorked" INTEGER NOT NULL,
    "PieceRate" TEXT NOT NULL,
    "Wage" TEXT NOT NULL,
    "PayrollLineId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL
);
CREATE TABLE "ProductionOrders" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ProductionOrders" PRIMARY KEY AUTOINCREMENT,
    "OrderNumber" TEXT NOT NULL,
    "CustomerId" INTEGER NOT NULL,
    "Department" TEXT NOT NULL,
    "ProductionMode" TEXT NOT NULL,
    "TargetMarginPct" TEXT NOT NULL,
    "ProductName" TEXT NULL,
    "PaymentTermsNote" TEXT NULL,
    "Status" TEXT NOT NULL,
    "OrderDate" TEXT NOT NULL,
    "DueDate" TEXT NOT NULL,
    "DeliveryDate" TEXT NULL,
    "Qty" INTEGER NOT NULL,
    "SalePrice" TEXT NOT NULL,
    "PrintingCostPerPiece" TEXT NOT NULL,
    "EstimatedCost" TEXT NOT NULL,
    "ActualCost" TEXT NOT NULL,
    "Variance" TEXT NOT NULL,
    "VariancePct" TEXT NOT NULL,
    "Profit" TEXT NOT NULL,
    "MarginPct" TEXT NOT NULL,
    "IsDeleted" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "ProductionStages" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ProductionStages" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "SortOrder" INTEGER NOT NULL,
    "IsActive" INTEGER NOT NULL
);
CREATE TABLE "PurchaseOrderLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PurchaseOrderLines" PRIMARY KEY AUTOINCREMENT,
    "PoId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "Qty" TEXT NOT NULL,
    "UnitPrice" TEXT NOT NULL,
    "VatRatePct" TEXT NOT NULL,
    "ReceivedQty" TEXT NOT NULL,
    CONSTRAINT "FK_PurchaseOrderLines_PurchaseOrders_PoId" FOREIGN KEY ("PoId") REFERENCES "PurchaseOrders" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PurchaseOrders" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PurchaseOrders" PRIMARY KEY AUTOINCREMENT,
    "PoNumber" TEXT NOT NULL,
    "SupplierId" INTEGER NOT NULL,
    "OrderDate" TEXT NOT NULL,
    "ExpectedDate" TEXT NULL,
    "Status" TEXT NOT NULL,
    "ProductionOrderId" INTEGER NULL,
    "FollowUpOwner" TEXT NULL,
    "Subtotal" TEXT NOT NULL,
    "VatAmount" TEXT NOT NULL,
    "Total" TEXT NOT NULL,
    "IsDeleted" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "PurchaseRequestLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PurchaseRequestLines" PRIMARY KEY AUTOINCREMENT,
    "RequestId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "Qty" TEXT NOT NULL,
    "Notes" TEXT NULL,
    CONSTRAINT "FK_PurchaseRequestLines_PurchaseRequests_RequestId" FOREIGN KEY ("RequestId") REFERENCES "PurchaseRequests" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "PurchaseRequests" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_PurchaseRequests" PRIMARY KEY AUTOINCREMENT,
    "RequestNumber" TEXT NOT NULL,
    "RequesterName" TEXT NOT NULL,
    "Department" TEXT NOT NULL,
    "RequestDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "ApprovedByUserId" INTEGER NULL,
    "ApprovedAt" TEXT NULL,
    "PurchaseOrderId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "QuoteLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_QuoteLines" PRIMARY KEY AUTOINCREMENT,
    "QuoteId" INTEGER NOT NULL,
    "LineNo" INTEGER NOT NULL,
    "ItemId" INTEGER NULL,
    "Description" TEXT NULL,
    "Qty" TEXT NOT NULL,
    "UnitPrice" TEXT NOT NULL,
    "Discount" TEXT NOT NULL,
    "Net" TEXT NOT NULL,
    "VatRatePct" TEXT NOT NULL,
    "Vat" TEXT NOT NULL,
    "Total" TEXT NOT NULL,
    CONSTRAINT "FK_QuoteLines_Quotes_QuoteId" FOREIGN KEY ("QuoteId") REFERENCES "Quotes" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "Quotes" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Quotes" PRIMARY KEY AUTOINCREMENT,
    "QuoteNumber" TEXT NOT NULL,
    "CustomerId" INTEGER NOT NULL,
    "QuoteDate" TEXT NOT NULL,
    "ValidUntil" TEXT NULL,
    "Status" TEXT NOT NULL,
    "Subtotal" TEXT NOT NULL,
    "DiscountKind" TEXT NOT NULL,
    "DiscountValue" TEXT NOT NULL,
    "DiscountAmount" TEXT NOT NULL,
    "AdditionAmount" TEXT NOT NULL,
    "AdditionNote" TEXT NULL,
    "VatAmount" TEXT NOT NULL,
    "VatRatePct" TEXT NOT NULL,
    "Total" TEXT NOT NULL,
    "IsDeleted" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "RecurringExpenses" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_RecurringExpenses" PRIMARY KEY AUTOINCREMENT,
    "Title" TEXT NOT NULL,
    "Category" TEXT NOT NULL,
    "Amount" TEXT NOT NULL,
    "VatTreatment" TEXT NOT NULL,
    "CostCenterId" INTEGER NULL,
    "CashBoxId" INTEGER NULL,
    "DayOfMonth" INTEGER NOT NULL,
    "StartDate" TEXT NOT NULL,
    "EndDate" TEXT NULL,
    "LastPostedMonth" TEXT NULL,
    "IsActive" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "ReportRuns" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ReportRuns" PRIMARY KEY AUTOINCREMENT,
    "ReportKey" TEXT NOT NULL,
    "Title" TEXT NOT NULL,
    "Format" TEXT NOT NULL,
    "FilePath" TEXT NULL,
    "PeriodLabel" TEXT NOT NULL,
    "GeneratedAt" TEXT NOT NULL,
    "GeneratedByUserId" INTEGER NULL,
    "TriggerType" TEXT NOT NULL
);
CREATE TABLE "RolePermissions" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_RolePermissions" PRIMARY KEY AUTOINCREMENT,
    "RoleId" INTEGER NOT NULL,
    "ModuleKey" TEXT NOT NULL,
    "CanView" INTEGER NOT NULL,
    "CanCreate" INTEGER NOT NULL,
    "CanEdit" INTEGER NOT NULL,
    "CanDelete" INTEGER NOT NULL,
    CONSTRAINT "FK_RolePermissions_Roles_RoleId" FOREIGN KEY ("RoleId") REFERENCES "Roles" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "Roles" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Roles" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "NameAr" TEXT NOT NULL,
    "CanViewCost" INTEGER NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "SalesDiscountRules" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_SalesDiscountRules" PRIMARY KEY AUTOINCREMENT,
    "RoleName" TEXT NOT NULL,
    "MaxDiscountPct" TEXT NOT NULL,
    "IsActive" INTEGER NOT NULL
);
CREATE TABLE "ScheduledReports" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ScheduledReports" PRIMARY KEY AUTOINCREMENT,
    "ReportKey" TEXT NOT NULL,
    "Title" TEXT NOT NULL,
    "Frequency" TEXT NOT NULL,
    "Format" TEXT NOT NULL,
    "IsActive" INTEGER NOT NULL,
    "LastRunAt" TEXT NULL,
    "NextRunAt" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL
);
CREATE TABLE "Shifts" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Shifts" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "StartTime" TEXT NOT NULL,
    "EndTime" TEXT NOT NULL,
    "GraceMinutes" INTEGER NOT NULL,
    "LateDeductionPerMin" TEXT NOT NULL,
    "IsDefault" INTEGER NOT NULL
);
CREATE TABLE "StagePieceRates" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_StagePieceRates" PRIMARY KEY AUTOINCREMENT,
    "EmployeeId" INTEGER NOT NULL,
    "StageId" INTEGER NOT NULL,
    "PieceRate" TEXT NOT NULL,
    "EffectiveFrom" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "StockBalances" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_StockBalances" PRIMARY KEY AUTOINCREMENT,
    "ItemId" INTEGER NOT NULL,
    "WarehouseId" INTEGER NOT NULL,
    "Qty" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "StockCountLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_StockCountLines" PRIMARY KEY AUTOINCREMENT,
    "SessionId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "SystemQty" TEXT NOT NULL,
    "CountedQty" TEXT NOT NULL,
    "VarianceQty" TEXT NOT NULL,
    "VarianceReason" TEXT NULL,
    CONSTRAINT "FK_StockCountLines_StockCounts_SessionId" FOREIGN KEY ("SessionId") REFERENCES "StockCounts" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "StockCounts" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_StockCounts" PRIMARY KEY AUTOINCREMENT,
    "SessionNumber" TEXT NOT NULL,
    "WarehouseId" INTEGER NOT NULL,
    "CountDate" TEXT NOT NULL,
    "IsBlind" INTEGER NOT NULL,
    "Status" TEXT NOT NULL,
    "ApprovedByUserId" INTEGER NULL,
    "ApprovedAt" TEXT NULL
);
CREATE TABLE "StockMovements" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_StockMovements" PRIMARY KEY AUTOINCREMENT,
    "ItemId" INTEGER NOT NULL,
    "WarehouseId" INTEGER NOT NULL,
    "ToWarehouseId" INTEGER NULL,
    "MovementType" TEXT NOT NULL,
    "BatchId" INTEGER NULL,
    "Qty" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    "TotalCost" TEXT NOT NULL,
    "ProductionOrderId" INTEGER NULL,
    "PrintingJobId" INTEGER NULL,
    "ReferenceType" TEXT NULL,
    "ReferenceId" INTEGER NULL,
    "Reason" TEXT NULL,
    "CostCenterId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL,
    CONSTRAINT "CK_StockMovements_Qty" CHECK (CAST([Qty] AS REAL) <> 0)
);
CREATE TABLE "StockTransferLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_StockTransferLines" PRIMARY KEY AUTOINCREMENT,
    "TransferId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "Qty" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    CONSTRAINT "FK_StockTransferLines_StockTransfers_TransferId" FOREIGN KEY ("TransferId") REFERENCES "StockTransfers" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "StockTransfers" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_StockTransfers" PRIMARY KEY AUTOINCREMENT,
    "TransferNumber" TEXT NOT NULL,
    "FromWarehouseId" INTEGER NOT NULL,
    "ToWarehouseId" INTEGER NOT NULL,
    "TransferDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "CreatedByUserId" INTEGER NULL,
    "ApprovedByUserId" INTEGER NULL,
    "ApprovedAt" TEXT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "SupplierBills" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_SupplierBills" PRIMARY KEY AUTOINCREMENT,
    "BillNumber" TEXT NOT NULL,
    "SupplierId" INTEGER NOT NULL,
    "BillDate" TEXT NOT NULL,
    "DueDate" TEXT NULL,
    "Subtotal" TEXT NOT NULL,
    "VatAmount" TEXT NOT NULL,
    "VatTreatment" TEXT NOT NULL,
    "Total" TEXT NOT NULL,
    "PaidAmount" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "SupplierItems" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_SupplierItems" PRIMARY KEY AUTOINCREMENT,
    "SupplierId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "LeadTimeDays" INTEGER NULL,
    "LastPrice" TEXT NULL,
    "PaymentTermsText" TEXT NULL,
    "IsPreferred" INTEGER NOT NULL,
    CONSTRAINT "FK_SupplierItems_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES "Suppliers" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "SupplierReturns" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_SupplierReturns" PRIMARY KEY AUTOINCREMENT,
    "ReturnNumber" TEXT NOT NULL,
    "ReceiptId" INTEGER NOT NULL,
    "SupplierId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "Qty" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    "Reason" TEXT NULL,
    "ReturnDate" TEXT NOT NULL,
    "JournalEntryId" INTEGER NULL
);
CREATE TABLE "Suppliers" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Suppliers" PRIMARY KEY AUTOINCREMENT,
    "Code" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Phone" TEXT NULL,
    "TaxRegNo" TEXT NULL,
    "CommRegNo" TEXT NULL,
    "Address" TEXT NULL,
    "PaymentTermsDays" INTEGER NOT NULL,
    "Balance" TEXT NOT NULL,
    "LastPurchasePrice" TEXT NULL,
    "LeadTimeDays" INTEGER NULL,
    "Rating" INTEGER NULL,
    "PaymentTermsText" TEXT NULL,
    "Category" TEXT NULL,
    "Notes" TEXT NULL,
    "IsDeleted" INTEGER NOT NULL,
    "DeletedAt" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "RowVersion" BLOB NOT NULL
);
CREATE TABLE "TaxRates" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_TaxRates" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "RatePct" TEXT NOT NULL,
    "IsDefault" INTEGER NOT NULL,
    "IsExempt" INTEGER NOT NULL,
    "AppliesTo" TEXT NOT NULL,
    "IsActive" INTEGER NOT NULL
);
CREATE TABLE "Users" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY AUTOINCREMENT,
    "UserName" TEXT NOT NULL,
    "FullName" TEXT NOT NULL,
    "RoleId" INTEGER NOT NULL,
    "PasswordHash" TEXT NOT NULL,
    "MustChangePassword" INTEGER NOT NULL,
    "IsActive" INTEGER NOT NULL,
    "FailedAttempts" INTEGER NOT NULL,
    "LockedUntil" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "LastLoginAt" TEXT NULL,
    "EmployeeId" INTEGER NULL,
    "PinHash" TEXT NULL,
    "PinSetAt" TEXT NULL,
    "LastPasswordChangeAt" TEXT NULL,
    "PrinterA4" TEXT NULL,
    "PrinterReceipt" TEXT NULL,
    "RowVersion" BLOB NOT NULL,
    CONSTRAINT "FK_Users_Roles_RoleId" FOREIGN KEY ("RoleId") REFERENCES "Roles" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "VoucherAllocations" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_VoucherAllocations" PRIMARY KEY AUTOINCREMENT,
    "VoucherId" INTEGER NOT NULL,
    "TargetType" TEXT NOT NULL,
    "TargetId" INTEGER NOT NULL,
    "Amount" TEXT NOT NULL,
    CONSTRAINT "FK_VoucherAllocations_Vouchers_VoucherId" FOREIGN KEY ("VoucherId") REFERENCES "Vouchers" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "Vouchers" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Vouchers" PRIMARY KEY AUTOINCREMENT,
    "VoucherNumber" TEXT NOT NULL,
    "VoucherType" TEXT NOT NULL,
    "CashBoxId" INTEGER NOT NULL,
    "ToCashBoxId" INTEGER NULL,
    "PartyType" TEXT NULL,
    "PartyId" INTEGER NULL,
    "Amount" TEXT NOT NULL,
    "WhtAmount" TEXT NOT NULL,
    "WhtCertNo" TEXT NULL,
    "PaymentMethod" TEXT NOT NULL,
    "VoucherDate" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "JournalEntryId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL,
    "CreatedByUserId" INTEGER NULL
);
CREATE TABLE "Warehouses" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Warehouses" PRIMARY KEY AUTOINCREMENT,
    "Code" TEXT NOT NULL,
    "NameAr" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "IsDeleted" INTEGER NOT NULL
);
CREATE TABLE "WasteLogs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_WasteLogs" PRIMARY KEY AUTOINCREMENT,
    "ProductionOrderId" INTEGER NULL,
    "StageId" INTEGER NULL,
    "WorkDate" TEXT NOT NULL,
    "Qty" INTEGER NOT NULL,
    "Reason" TEXT NULL,
    "CostValue" TEXT NOT NULL,
    "PrintingJobId" INTEGER NULL
);
CREATE TABLE "WorkshopCustodies" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_WorkshopCustodies" PRIMARY KEY AUTOINCREMENT,
    "CustodyNumber" TEXT NOT NULL,
    "WarehouseId" INTEGER NOT NULL,
    "CustodianName" TEXT NOT NULL,
    "IssueDate" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "CreatedByUserId" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE "WorkshopCustodyLines" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_WorkshopCustodyLines" PRIMARY KEY AUTOINCREMENT,
    "CustodyId" INTEGER NOT NULL,
    "ItemId" INTEGER NOT NULL,
    "Qty" TEXT NOT NULL,
    "ReturnedQty" TEXT NOT NULL,
    "ConsumedQty" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    CONSTRAINT "FK_WorkshopCustodyLines_WorkshopCustodies_CustodyId" FOREIGN KEY ("CustodyId") REFERENCES "WorkshopCustodies" ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_AccountMappings_MappingKey" ON "AccountMappings" ("MappingKey");
CREATE UNIQUE INDEX "IX_Accounts_Code" ON "Accounts" ("Code");
CREATE UNIQUE INDEX "IX_Attendance_EmployeeId_WorkDate" ON "Attendance" ("EmployeeId", "WorkDate");
CREATE INDEX "IX_BankStatementLines_ReconciliationId_IsCleared" ON "BankStatementLines" ("ReconciliationId", "IsCleared");
CREATE UNIQUE INDEX "IX_CashBoxes_Code" ON "CashBoxes" ("Code");
CREATE UNIQUE INDEX "IX_CostCenters_Code" ON "CostCenters" ("Code");
CREATE INDEX "IX_CreditNoteLines_CreditNoteId" ON "CreditNoteLines" ("CreditNoteId");
CREATE UNIQUE INDEX "IX_CreditNotes_NoteNumber" ON "CreditNotes" ("NoteNumber");
CREATE UNIQUE INDEX "IX_Customers_Code" ON "Customers" ("Code");
CREATE UNIQUE INDEX "IX_DeliveryNotes_DeliveryNumber" ON "DeliveryNotes" ("DeliveryNumber");
CREATE UNIQUE INDEX "IX_EmployeeStageRates_EmployeeId_StageId" ON "EmployeeStageRates" ("EmployeeId", "StageId");
CREATE UNIQUE INDEX "IX_Employees_Code" ON "Employees" ("Code");
CREATE INDEX "IX_Expenses_ExpenseDate" ON "Expenses" ("ExpenseDate");
CREATE UNIQUE INDEX "IX_FiscalPeriods_FiscalYearId_PeriodNo" ON "FiscalPeriods" ("FiscalYearId", "PeriodNo");
CREATE UNIQUE INDEX "IX_FiscalYears_YearCode" ON "FiscalYears" ("YearCode");
CREATE UNIQUE INDEX "IX_FixedAssets_AssetCode" ON "FixedAssets" ("AssetCode");
CREATE INDEX "IX_GoodsReceiptLines_ReceiptId" ON "GoodsReceiptLines" ("ReceiptId");
CREATE UNIQUE INDEX "IX_GoodsReceipts_ReceiptNumber" ON "GoodsReceipts" ("ReceiptNumber");
CREATE INDEX "IX_InvoiceLines_InvoiceId" ON "InvoiceLines" ("InvoiceId");
CREATE INDEX "IX_InvoicePayments_InvoiceId" ON "InvoicePayments" ("InvoiceId");
CREATE INDEX "IX_Invoices_CustomerId_InvoiceDate" ON "Invoices" ("CustomerId", "InvoiceDate");
CREATE UNIQUE INDEX "IX_Invoices_InvoiceNumber" ON "Invoices" ("InvoiceNumber");
CREATE UNIQUE INDEX "IX_Items_Sku" ON "Items" ("Sku");
CREATE INDEX "IX_JournalEntries_EntryDate" ON "JournalEntries" ("EntryDate");
CREATE UNIQUE INDEX "IX_JournalEntries_EntryNumber" ON "JournalEntries" ("EntryNumber");
CREATE INDEX "IX_JournalEntries_ReferenceType_ReferenceId" ON "JournalEntries" ("ReferenceType", "ReferenceId");
CREATE UNIQUE INDEX "IX_JournalLines_JournalEntryId_AccountId_CostCenterId" ON "JournalLines" ("JournalEntryId", "AccountId", "CostCenterId");
CREATE UNIQUE INDEX "IX_Licenses_LicenseKey" ON "Licenses" ("LicenseKey");
CREATE INDEX "IX_MaterialIssueLines_IssueId" ON "MaterialIssueLines" ("IssueId");
CREATE UNIQUE INDEX "IX_MaterialIssues_IssueNumber" ON "MaterialIssues" ("IssueNumber");
CREATE INDEX "IX_OrderCostLines_ProductionOrderId" ON "OrderCostLines" ("ProductionOrderId");
CREATE UNIQUE INDEX "IX_OrderStageProgress_ProductionOrderId_StageId" ON "OrderStageProgress" ("ProductionOrderId", "StageId");
CREATE INDEX "IX_OrderStageProgress_StageId" ON "OrderStageProgress" ("StageId");
CREATE UNIQUE INDEX "IX_PayrollLines_PayrollRunId_EmployeeId" ON "PayrollLines" ("PayrollRunId", "EmployeeId");
CREATE UNIQUE INDEX "IX_PayrollRuns_Month" ON "PayrollRuns" ("Month");
CREATE INDEX "IX_PrintingCostLines_JobId" ON "PrintingCostLines" ("JobId");
CREATE INDEX "IX_PrintingFabricColorLines_FabricColorId" ON "PrintingFabricColorLines" ("FabricColorId");
CREATE INDEX "IX_PrintingFabricColors_JobId" ON "PrintingFabricColors" ("JobId");
CREATE INDEX "IX_PrintingJobColors_JobId" ON "PrintingJobColors" ("JobId");
CREATE INDEX "IX_PrintingJobSizes_JobId" ON "PrintingJobSizes" ("JobId");
CREATE UNIQUE INDEX "IX_PrintingJobs_JobNumber" ON "PrintingJobs" ("JobNumber");
CREATE INDEX "IX_PrintingMaterialIssueLines_IssueId" ON "PrintingMaterialIssueLines" ("IssueId");
CREATE INDEX "IX_PrintingMaterialIssues_JobId" ON "PrintingMaterialIssues" ("JobId");
CREATE INDEX "IX_PrintingOrderPayments_JobId" ON "PrintingOrderPayments" ("JobId");
CREATE INDEX "IX_PrintingQualityIssues_PrintingJobId" ON "PrintingQualityIssues" ("PrintingJobId");
CREATE INDEX "IX_PrintingSettlements_JobId" ON "PrintingSettlements" ("JobId");
CREATE INDEX "IX_ProductionLogs_ProductionOrderId_WorkDate" ON "ProductionLogs" ("ProductionOrderId", "WorkDate");
CREATE UNIQUE INDEX "IX_ProductionOrders_OrderNumber" ON "ProductionOrders" ("OrderNumber");
CREATE INDEX "IX_ProductionOrders_Status_DueDate" ON "ProductionOrders" ("Status", "DueDate");
CREATE INDEX "IX_PurchaseOrderLines_PoId" ON "PurchaseOrderLines" ("PoId");
CREATE UNIQUE INDEX "IX_PurchaseOrders_PoNumber" ON "PurchaseOrders" ("PoNumber");
CREATE INDEX "IX_PurchaseRequestLines_RequestId" ON "PurchaseRequestLines" ("RequestId");
CREATE INDEX "IX_QuoteLines_QuoteId" ON "QuoteLines" ("QuoteId");
CREATE UNIQUE INDEX "IX_Quotes_QuoteNumber" ON "Quotes" ("QuoteNumber");
CREATE UNIQUE INDEX "IX_RolePermissions_RoleId_ModuleKey" ON "RolePermissions" ("RoleId", "ModuleKey");
CREATE UNIQUE INDEX "IX_Roles_Name" ON "Roles" ("Name");
CREATE UNIQUE INDEX "IX_StockBalances_ItemId_WarehouseId" ON "StockBalances" ("ItemId", "WarehouseId");
CREATE INDEX "IX_StockCountLines_SessionId" ON "StockCountLines" ("SessionId");
CREATE UNIQUE INDEX "IX_StockCounts_SessionNumber" ON "StockCounts" ("SessionNumber");
CREATE INDEX "IX_StockMovements_ItemId_CreatedAt" ON "StockMovements" ("ItemId", "CreatedAt");
CREATE INDEX "IX_StockTransferLines_TransferId" ON "StockTransferLines" ("TransferId");
CREATE UNIQUE INDEX "IX_SupplierBills_BillNumber" ON "SupplierBills" ("BillNumber");
CREATE INDEX "IX_SupplierItems_SupplierId" ON "SupplierItems" ("SupplierId");
CREATE UNIQUE INDEX "IX_SupplierReturns_ReturnNumber" ON "SupplierReturns" ("ReturnNumber");
CREATE UNIQUE INDEX "IX_Suppliers_Code" ON "Suppliers" ("Code");
CREATE INDEX "IX_Users_RoleId" ON "Users" ("RoleId");
CREATE UNIQUE INDEX "IX_Users_UserName" ON "Users" ("UserName");
CREATE INDEX "IX_VoucherAllocations_VoucherId" ON "VoucherAllocations" ("VoucherId");
CREATE UNIQUE INDEX "IX_Vouchers_VoucherNumber" ON "Vouchers" ("VoucherNumber");
CREATE UNIQUE INDEX "IX_Warehouses_Code" ON "Warehouses" ("Code");
CREATE INDEX "IX_WorkshopCustodyLines_CustodyId" ON "WorkshopCustodyLines" ("CustodyId");
