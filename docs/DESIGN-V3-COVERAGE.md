# تغطية التصميم v3 — جرد الشاشات

> جرد آلي على `main` عند الكوميت `5fac65bd` (2026-12-29 09:05). **جرد فقط — مفيش أي شاشة اتعدّلت في الملف ده.**
> الدمج شغال على main، فالرقم بيتحرك؛ سطر الأوامر في آخر الملف يعيد التوليد في أي وقت.

## ١. طريقة القياس

كل رقم مقروء من الملفات نفسها، مش تقدير. المعيار **صارم** وبيغطي كل أشكال القيم:

```bash
# كل ملفات الـXAML
find src/AllamErp.Wpf/Views -name "*.xaml" | sort

# ١) أي لون hex في أي مكان: خاصية، Setter، Trigger، DataTrigger، ConverterParameter، GradientStop
grep -nE '#[0-9A-Fa-f]{3,8}' <file>

# ٢) أي حجم خط رقمي — الشكلين
grep -nE 'FontSize="[[:space:]]*[0-9]' <file>              # على العنصر
grep -nE 'Property="FontSize"[[:space:]]+Value="[[:space:]]*[0-9]' <file>   # جوه Setter

# ٣) ستايلات Typography.xaml (اللي مش معرّفة محليًا جوه نفس الملف)
grep -oE 'StaticResource (PageTitle|Display|InvoiceTotal|KpiNumber|KpiLabel|Meta|Label|CardTitle|CardDescription|Body|Caption|Hint|ChipText|TableCell|TableCellStrong|MoneyText|HeroValue|NavGroupTitle|NavItemText)' <file>
```

**متحوّلة لـv3** = (١) بتستخدم ستايل نص من `Theme/Typography.xaml` معرّف في الثيم مش محليًا، **و**(٢) صفر لون hex في أي مكان، **و**(٣) صفر حجم خط رقمي في أي شكل.

> **نتيجة مهمة:** مفيش ولا لون hex واحد في `Views` كلها على `5fac65bd` — صفر. اللي فاضل هو **الخطوط**: 6 ملف لسه فيهم أحجام خطوط رقمية أو مش بيستخدموا ستايلات `Typography.xaml` خالص.

## ٢. الملخص

| البند | العدد |
| --- | --- |
| إجمالي ملفات XAML تحت `Views/` | **191** |
| شاشات (`Views/Screens/`) | 170 |
| نوافذ/حوارات/مكوّنات | 21 |
| مفاتيح شاشات مسجّلة | 171 مفتاح (155 في القائمة الجانبية + 16 شاشة فرعية/محاور) |
| **متحوّلة لـv3** | **185** |
| **لسه قديمة** | **6** |
| ملفات فيها ألوان hex | 0 |
| ملفات فيها أحجام خطوط رقمية | 2 |
| ملفات من غير أي ستايل من `Typography.xaml` | 6 |

**تفصيل الـ6 الفاضلة:**

| الحالة | العدد |
| --- | --- |
| فيها أحجام خطوط رقمية **و**مفيش ستايلات v3 | 2 |
| مفيش فيها أحجام رقمية ولا ستايلات v3 (نضيفة من الاتنين بس لسه على الستايلات القديمة) | 4 |
| فيها ستايلات v3 بس لسه فيها أحجام رقمية | 0 |

## ٣. بالموديول (مالك الشاشة)

| المالك | الإجمالي | متحوّل | فاضل |
| --- | --- | --- | --- |
| السلك | 19 | 16 | **3** |
| الشِل | 10 | 8 | **2** |
| لوحة التحكم · الإعدادات | 1 | 0 | **1** |
| الإعدادات | 13 | 13 | **0** |
| التقارير | 29 | 29 | **0** |
| المستندات | 3 | 3 | **0** |
| المخازن | 14 | 14 | **0** |
| الحسابات | 24 | 24 | **0** |
| HR | 24 | 24 | **0** |
| المبيعات | 18 | 18 | **0** |
| لوحة التحكم | 1 | 1 | **0** |
| DTF · الخياطة · السلك | 1 | 1 | **0** |
| DTF | 8 | 8 | **0** |
| الحسابات · الإعدادات | 1 | 1 | **0** |
| المشتريات | 10 | 10 | **0** |
| الخياطة | 15 | 15 | **0** |
| **الإجمالي** | **191** | **185** | **6** |

## ٤. المتحوّلة لـv3 — 185 ملف

مجموعة بالمالك، وكل شاشة جنبها عدد الأسطر وستايلاتها.

### DTF — 8

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| DtfCalculatorView | `Views/Screens/DtfCalculatorView.xaml` | 342 | `CardDescription`, `Hint`, `KpiLabel`, `KpiNumber` |
| DtfOrderView | `Views/Screens/DtfOrderView.xaml` | 421 | `CardDescription`, `InvoiceTotal`, `KpiLabel`, `KpiNumber` |
| DtfSheetsView | `Views/Screens/DtfSheetsView.xaml` | 310 | `CardDescription`, `Label`, `MoneyText`, `PageTitle` |
| DtfView | `Views/Screens/DtfView.xaml` | 530 | `CardDescription`, `Display`, `KpiLabel`, `KpiNumber` |
| SublimationCalculatorView | `Views/Screens/SublimationCalculatorView.xaml` | 405 | `CardDescription`, `Hint`, `KpiLabel`, `KpiNumber` |
| SublimationOrderView | `Views/Screens/SublimationOrderView.xaml` | 483 | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label` |
| SublimationRollsView | `Views/Screens/SublimationRollsView.xaml` | 324 | `CardDescription`, `Label`, `PageTitle` |
| SublimationView | `Views/Screens/SublimationView.xaml` | 641 | `CardDescription`, `Display`, `KpiLabel`, `KpiNumber` |

### DTF · الخياطة · السلك — 1

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| DepartmentOrdersView | `Views/Screens/DepartmentOrdersView.xaml` | 588 | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label` |

### HR — 24

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| AdjustmentsView | `Views/Screens/AdjustmentsView.xaml` | 165 | `CardDescription`, `KpiNumber`, `PageTitle` |
| AttendanceView | `Views/Screens/AttendanceView.xaml` | 513 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| EmployeeEditorView | `Views/Screens/EmployeeEditorView.xaml` | 157 | `CardDescription`, `PageTitle` |
| EmployeeFileView | `Views/Screens/EmployeeFileView.xaml` | 415 | `CardDescription`, `PageTitle` |
| EmployeesView | `Views/Screens/EmployeesView.xaml` | 239 | `CardDescription`, `PageTitle` |
| HrAdjustmentRulesView | `Views/Screens/HrAdjustmentRulesView.xaml` | 128 | `CardDescription`, `PageTitle` |
| HrBadgeAttendanceView | `Views/Screens/HrBadgeAttendanceView.xaml` | 200 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrContractsView | `Views/Screens/HrContractsView.xaml` | 171 | `CardDescription`, `PageTitle` |
| HrDailyAlertsView | `Views/Screens/HrDailyAlertsView.xaml` | 260 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrEvaluationsView | `Views/Screens/HrEvaluationsView.xaml` | 131 | `CardDescription`, `PageTitle` |
| HrLeavesView | `Views/Screens/HrLeavesView.xaml` | 185 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrLoansView | `Views/Screens/HrLoansView.xaml` | 113 | `CardDescription`, `PageTitle` |
| HrPayslipsView | `Views/Screens/HrPayslipsView.xaml` | 132 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrSettlementCalcView | `Views/Screens/HrSettlementCalcView.xaml` | 117 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrTimelineView | `Views/Screens/HrTimelineView.xaml` | 89 | `CardDescription`, `KpiNumber`, `PageTitle` |
| HrTurnoverView | `Views/Screens/HrTurnoverView.xaml` | 95 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| LabourCostView | `Views/Screens/LabourCostView.xaml` | 159 | `CardDescription`, `KpiNumber`, `PageTitle` |
| LeavesView | `Views/Screens/LeavesView.xaml` | 451 | `CardDescription`, `PageTitle` |
| LoansView | `Views/Screens/LoansView.xaml` | 244 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| PayrollRunView | `Views/Screens/PayrollRunView.xaml` | 451 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| PayrollView | `Views/Screens/PayrollView.xaml` | 357 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| PieceRatesView | `Views/Screens/PieceRatesView.xaml` | 175 | `CardDescription`, `PageTitle` |
| SettlementView | `Views/Screens/SettlementView.xaml` | 177 | `CardDescription`, `InvoiceTotal`, `KpiNumber`, `PageTitle` |
| WorkerDuesView | `Views/Screens/WorkerDuesView.xaml` | 194 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |

### الإعدادات — 13

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| ActivationWindow | `Views/ActivationWindow.xaml` | 125 | `CardDescription`, `Hint`, `Label`, `PageTitle` |
| AdminSettingsView | `Views/Screens/AdminSettingsView.xaml` | 369 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| ApprovalsView | `Views/Screens/ApprovalsView.xaml` | 157 | `CardDescription`, `PageTitle` |
| AuditLogView | `Views/Screens/AuditLogView.xaml` | 184 | `CardDescription`, `PageTitle` |
| BranchesView | `Views/Screens/BranchesView.xaml` | 264 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| DeviceSettingsView | `Views/Screens/DeviceSettingsView.xaml` | 117 | `CardDescription`, `ChipText`, `PageTitle` |
| FirstRunImportView | `Views/Screens/FirstRunImportView.xaml` | 105 | `CardDescription`, `PageTitle` |
| PermissionsView | `Views/Screens/PermissionsView.xaml` | 238 | `CardDescription`, `ChipText`, `Meta`, `PageTitle` |
| PricingWindow | `Views/PricingWindow.xaml` | 91 | `CardDescription`, `KpiNumber`, `PageTitle` |
| SettingsView | `Views/Screens/SettingsView.xaml` | 491 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| SystemStatusView | `Views/Screens/SystemStatusView.xaml` | 135 | `CardDescription`, `Meta`, `PageTitle` |
| ToolsView | `Views/Screens/ToolsView.xaml` | 349 | `CardDescription`, `PageTitle` |
| UsersView | `Views/Screens/UsersView.xaml` | 431 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |

### التقارير — 29

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| DataExchangeView | `Views/Screens/DataExchangeView.xaml` | 279 | `CardDescription`, `Meta`, `PageTitle` |
| DepartmentProfitsView | `Views/Screens/DepartmentProfitsView.xaml` | 443 | `CardDescription`, `ChipText`, `PageTitle` |
| EtaInvoicingView | `Views/Screens/EtaInvoicingView.xaml` | 410 | `CardDescription`, `Meta`, `PageTitle` |
| IntegrationsView | `Views/Screens/IntegrationsView.xaml` | 422 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| MarginLadderPanel | `Views/Controls/MarginLadderPanel.xaml` | 139 | `CardDescription`, `Label` |
| MarginLadderView | `Views/Screens/MarginLadderView.xaml` | 21 | `CardDescription`, `PageTitle` |
| OperationModesView | `Views/Screens/OperationModesView.xaml` | 295 | `CardDescription`, `PageTitle` |
| OwnerDashboardView | `Views/Screens/OwnerDashboardView.xaml` | 137 | `PageTitle` |
| ReportCashForecastView | `Views/Screens/ReportCashForecastView.xaml` | 137 | `PageTitle` |
| ReportComparisonView | `Views/Screens/ReportComparisonView.xaml` | 201 | `CardDescription`, `PageTitle` |
| ReportDailyOpsView | `Views/Screens/ReportDailyOpsView.xaml` | 137 | `PageTitle` |
| ReportDeliveriesView | `Views/Screens/ReportDeliveriesView.xaml` | 133 | `Meta`, `PageTitle` |
| ReportDepartmentsView | `Views/Screens/ReportDepartmentsView.xaml` | 114 | `CardDescription`, `Meta`, `PageTitle` |
| ReportIdleStockView | `Views/Screens/ReportIdleStockView.xaml` | 249 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| ReportLostSalesView | `Views/Screens/ReportLostSalesView.xaml` | 100 | `Meta`, `PageTitle` |
| ReportManagementView | `Views/Screens/ReportManagementView.xaml` | 101 | `Meta`, `PageTitle` |
| ReportMaterialUseView | `Views/Screens/ReportMaterialUseView.xaml` | 114 | `CardDescription`, `Meta`, `PageTitle` |
| ReportOnTimeDeliveryView | `Views/Screens/ReportOnTimeDeliveryView.xaml` | 137 | `PageTitle` |
| ReportOrderActualCostView | `Views/Screens/ReportOrderActualCostView.xaml` | 137 | `PageTitle` |
| ReportPlanVsActualView | `Views/Screens/ReportPlanVsActualView.xaml` | 114 | `CardDescription`, `Meta`, `PageTitle` |
| ReportProductivityView | `Views/Screens/ReportProductivityView.xaml` | 206 | `CardDescription`, `PageTitle` |
| ReportProfitabilityView | `Views/Screens/ReportProfitabilityView.xaml` | 283 | `CardDescription`, `PageTitle` |
| ReportPurchaseUseView | `Views/Screens/ReportPurchaseUseView.xaml` | 100 | `Meta`, `PageTitle` |
| ReportQualityView | `Views/Screens/ReportQualityView.xaml` | 212 | `CardDescription`, `PageTitle` |
| ReportSupplierAgingView | `Views/Screens/ReportSupplierAgingView.xaml` | 137 | `PageTitle` |
| ReportTopItemsView | `Views/Screens/ReportTopItemsView.xaml` | 101 | `CardDescription`, `Hint`, `KpiLabel`, `KpiNumber` |
| ReportWasteView | `Views/Screens/ReportWasteView.xaml` | 237 | `CardDescription`, `PageTitle` |
| ReportYearOverYearView | `Views/Screens/ReportYearOverYearView.xaml` | 100 | `Meta`, `PageTitle` |
| ReportsView | `Views/Screens/ReportsView.xaml` | 258 | `CardDescription`, `PageTitle` |

### الحسابات — 24

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| AccountingHubView | `Views/Screens/AccountingHubView.xaml` | 231 | `Meta`, `PageTitle` |
| AccountingReportsView | `Views/Screens/AccountingReportsView.xaml` | 269 | `CardDescription`, `Label`, `MoneyText`, `PageTitle` |
| AccountingStatementsView | `Views/Screens/AccountingStatementsView.xaml` | 483 | `CardDescription`, `PageTitle` |
| AccountingView | `Views/Screens/AccountingView.xaml` | 415 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| AssetsView | `Views/Screens/AssetsView.xaml` | 195 | `CardDescription`, `PageTitle` |
| BankReconciliationView | `Views/Screens/BankReconciliationView.xaml` | 218 | `CardDescription`, `PageTitle` |
| CashBoxesView | `Views/Screens/CashBoxesView.xaml` | 208 | `CardDescription`, `PageTitle` |
| CashCountView | `Views/Screens/CashCountView.xaml` | 131 | `CardDescription`, `PageTitle` |
| ChartOfAccountsView | `Views/Screens/ChartOfAccountsView.xaml` | 188 | `Meta`, `PageTitle` |
| ChequesView | `Views/Screens/ChequesView.xaml` | 235 | `CardDescription`, `PageTitle` |
| DebtAgingView | `Views/Screens/DebtAgingView.xaml` | 100 | `Meta`, `PageTitle` |
| FinancialReportView | `Views/Screens/FinancialReportView.xaml` | 163 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| GeneralLedgerView | `Views/Screens/GeneralLedgerView.xaml` | 137 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| JournalEntryView | `Views/Screens/JournalEntryView.xaml` | 196 | `CardDescription`, `ChipText`, `Hint`, `Label` |
| ManualJournalsView | `Views/Screens/ManualJournalsView.xaml` | 141 | `CardDescription`, `PageTitle` |
| OpeningBalancesView | `Views/Screens/OpeningBalancesView.xaml` | 189 | `CardDescription`, `PageTitle` |
| PartiesView | `Views/Screens/PartiesView.xaml` | 273 | `CardDescription`, `PageTitle` |
| PartyDuplicatesView | `Views/Screens/PartyDuplicatesView.xaml` | 171 | `CardDescription`, `PageTitle` |
| PartyMergeView | `Views/Screens/PartyMergeView.xaml` | 108 | `CardDescription`, `PageTitle` |
| PartyProfileView | `Views/Screens/PartyProfileView.xaml` | 333 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| PeriodCloseView | `Views/Screens/PeriodCloseView.xaml` | 117 | `CardDescription`, `PageTitle` |
| StatementsView | `Views/Screens/StatementsView.xaml` | 208 | `CardDescription`, `Label`, `MoneyText`, `PageTitle` |
| VatReturnView | `Views/Screens/VatReturnView.xaml` | 111 | `Meta`, `PageTitle` |
| VouchersView | `Views/Screens/VouchersView.xaml` | 228 | `CardDescription`, `PageTitle` |

### الحسابات · الإعدادات — 1

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| ExpensesView | `Views/Screens/ExpensesView.xaml` | 239 | `CardDescription`, `PageTitle` |

### الخياطة — 15

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| ProductionCapacityView | `Views/Screens/ProductionCapacityView.xaml` | 223 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionDailyEntryView | `Views/Screens/ProductionDailyEntryView.xaml` | 276 | `CardDescription`, `PageTitle` |
| ProductionDeliveryView | `Views/Screens/ProductionDeliveryView.xaml` | 140 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionDistributionView | `Views/Screens/ProductionDistributionView.xaml` | 203 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionLogView | `Views/Screens/ProductionLogView.xaml` | 412 | `CardDescription`, `PageTitle` |
| ProductionOrderSheetView | `Views/Screens/ProductionOrderSheetView.xaml` | 353 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionReopenView | `Views/Screens/ProductionReopenView.xaml` | 136 | `CardDescription`, `PageTitle` |
| ProductionScheduleView | `Views/Screens/ProductionScheduleView.xaml` | 282 | `CardDescription`, `PageTitle` |
| ProductionStagesView | `Views/Screens/ProductionStagesView.xaml` | 298 | `CardDescription`, `PageTitle` |
| ProductionVarianceView | `Views/Screens/ProductionVarianceView.xaml` | 204 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionView | `Views/Screens/ProductionView.xaml` | 278 | `CardDescription`, `PageTitle` |
| ProductionWasteView | `Views/Screens/ProductionWasteView.xaml` | 160 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| SewingOrderFormView | `Views/Screens/SewingOrderFormView.xaml` | 333 | `CardDescription`, `KpiLabel`, `KpiNumber`, `MoneyText` |
| StageEditorWindow | `Views/StageEditorWindow.xaml` | 49 | `CardDescription`, `Label`, `PageTitle` |
| StagePaymentsView | `Views/Screens/StagePaymentsView.xaml` | 199 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |

### السلك — 16

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| AboutSeparationWindow | `Views/AboutSeparationWindow.xaml` | 118 | `PageTitle` |
| DesignPreviewWindow | `Views/DesignPreviewWindow.xaml` | 47 | `CardDescription` |
| SeparationPreferencesWindow | `Views/SeparationPreferencesWindow.xaml` | 145 | `PageTitle` |
| SeparationRecoveryView | `Views/Screens/SeparationRecoveryView.xaml` | 118 | `PageTitle` |
| SeparationWorkspaceView | `Views/Screens/SeparationWorkspaceView.xaml` | 737 | `CardDescription`, `PageTitle` |
| SilkCalculatorView | `Views/Screens/SilkCalculatorView.xaml` | 397 | `CardDescription`, `HeroValue`, `Hint`, `KpiLabel` |
| SilkChangeLogView | `Views/Screens/SilkChangeLogView.xaml` | 164 | `PageTitle` |
| SilkJobFormView | `Views/Screens/SilkJobFormView.xaml` | 1013 | `CardDescription`, `PageTitle` |
| SilkMaterialsView | `Views/Screens/SilkMaterialsView.xaml` | 251 | `PageTitle` |
| SilkOrderFormView | `Views/Screens/SilkOrderFormView.xaml` | 611 | `CardDescription`, `Hint`, `InvoiceTotal`, `KpiLabel` |
| SilkProfitView | `Views/Screens/SilkProfitView.xaml` | 241 | `PageTitle` |
| SilkQualityView | `Views/Screens/SilkQualityView.xaml` | 290 | `PageTitle` |
| SilkScreenView | `Views/Screens/SilkScreenView.xaml` | 483 | `CardDescription`, `PageTitle` |
| SilkScreensView | `Views/Screens/SilkScreensView.xaml` | 210 | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label` |
| SilkTechView | `Views/Screens/SilkTechView.xaml` | 514 | `PageTitle` |
| SilkTicketView | `Views/Screens/SilkTicketView.xaml` | 421 | `CardDescription`, `Hint`, `MoneyText`, `PageTitle` |

### الشِل — 8

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| ChangePasswordWindow | `Views/ChangePasswordWindow.xaml` | 28 | `CardDescription`, `Hint`, `Label` |
| CommandPaletteWindow | `Views/CommandPaletteWindow.xaml` | 118 | `Hint` |
| ConfirmDialog | `Views/ConfirmDialog.xaml` | 36 | `CardDescription` |
| DatabasePasswordWindow | `Views/DatabasePasswordWindow.xaml` | 164 | `CardDescription`, `PageTitle` |
| LockWindow | `Views/LockWindow.xaml` | 33 | `CardDescription`, `Hint`, `Label`, `PageTitle` |
| LoginWindow | `Views/LoginWindow.xaml` | 113 | `CardDescription`, `Hint`, `Label` |
| PasswordPromptWindow | `Views/PasswordPromptWindow.xaml` | 23 | `CardDescription`, `Label` |
| SupportWindow | `Views/SupportWindow.xaml` | 61 | `CardDescription`, `Hint`, `Label`, `PageTitle` |

### المبيعات — 18

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| CollectionsView | `Views/Screens/CollectionsView.xaml` | 246 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| CreditNotesView | `Views/Screens/CreditNotesView.xaml` | 176 | `CardDescription`, `PageTitle` |
| CustomerStatementView | `Views/Screens/CustomerStatementView.xaml` | 199 | `KpiLabel`, `KpiNumber`, `Meta`, `PageTitle` |
| InvoiceEditorView | `Views/Screens/InvoiceEditorView.xaml` | 658 | `CardDescription`, `ChipText`, `Hint`, `InvoiceTotal` |
| InvoiceView | `Views/Screens/InvoiceView.xaml` | 489 | `InvoiceTotal`, `PageTitle` |
| PartyAgingView | `Views/Screens/PartyAgingView.xaml` | 294 | `KpiLabel`, `Label`, `Meta`, `PageTitle` |
| PartyStatementView | `Views/Screens/PartyStatementView.xaml` | 225 | `KpiLabel`, `KpiNumber`, `Label`, `PageTitle` |
| QuotesView | `Views/Screens/QuotesView.xaml` | 279 | `PageTitle` |
| SalesAnalysisView | `Views/Screens/SalesAnalysisView.xaml` | 197 | `Label`, `PageTitle` |
| SalesCreditView | `Views/Screens/SalesCreditView.xaml` | 266 | `KpiLabel`, `KpiNumber`, `Label`, `PageTitle` |
| SalesFieldCollectionsView | `Views/Screens/SalesFieldCollectionsView.xaml` | 150 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| SalesInstallmentsView | `Views/Screens/SalesInstallmentsView.xaml` | 220 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| SalesProfitLostView | `Views/Screens/SalesProfitLostView.xaml` | 194 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| SalesQuoteFollowUpView | `Views/Screens/SalesQuoteFollowUpView.xaml` | 185 | `Label`, `PageTitle` |
| SalesRepsView | `Views/Screens/SalesRepsView.xaml` | 216 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| SalesReturnsQualityView | `Views/Screens/SalesReturnsQualityView.xaml` | 164 | `KpiLabel`, `KpiNumber`, `Label`, `PageTitle` |
| SalesView | `Views/Screens/SalesView.xaml` | 326 | `PageTitle` |
| TopCustomersView | `Views/Screens/TopCustomersView.xaml` | 178 | `Label`, `PageTitle` |

### المخازن — 14

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| CustomerFabricCustodyView | `Views/Screens/CustomerFabricCustodyView.xaml` | 353 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| ItemCardView | `Views/Screens/ItemCardView.xaml` | 300 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| ItemEditorWindow | `Views/ItemEditorWindow.xaml` | 130 | `CardDescription`, `Label`, `PageTitle` |
| ItemsView | `Views/Screens/ItemsView.xaml` | 329 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| PriceChangeView | `Views/Screens/PriceChangeView.xaml` | 219 | `CardDescription`, `ChipText`, `Label`, `Meta` |
| ReportStockAgingView | `Views/Screens/ReportStockAgingView.xaml` | 188 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| StockCountView | `Views/Screens/StockCountView.xaml` | 251 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| StockReportsView | `Views/Screens/StockReportsView.xaml` | 191 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| StockTransferView | `Views/Screens/StockTransferView.xaml` | 299 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| StockView | `Views/Screens/StockView.xaml` | 391 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| WarehouseEditorWindow | `Views/WarehouseEditorWindow.xaml` | 66 | `CardDescription`, `Label`, `PageTitle` |
| WarehouseTreeSetupView | `Views/Screens/WarehouseTreeSetupView.xaml` | 128 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| WarehousesView | `Views/Screens/WarehousesView.xaml` | 632 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| WorkshopCustodyView | `Views/Screens/WorkshopCustodyView.xaml` | 303 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |

### المستندات — 3

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| FilmPrintWindow | `Views/FilmPrintWindow.xaml` | 100 | `CardDescription`, `PageTitle` |
| PaperCenterView | `Views/Screens/PaperCenterView.xaml` | 192 | `CardDescription`, `ChipText`, `Hint`, `PageTitle` |
| RegistrationMarkersWindow | `Views/RegistrationMarkersWindow.xaml` | 92 | `CardDescription`, `Label`, `PageTitle` |

### المشتريات — 10

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| GoodsReceiptEntryView | `Views/Screens/GoodsReceiptEntryView.xaml` | 194 | `CardDescription`, `ChipText`, `Label`, `Meta` |
| PrintingMaterialsView | `Views/Screens/PrintingMaterialsView.xaml` | 201 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| PurchaseMatchView | `Views/Screens/PurchaseMatchView.xaml` | 157 | `KpiLabel`, `KpiNumber` |
| PurchaseOrderEditorView | `Views/Screens/PurchaseOrderEditorView.xaml` | 259 | `PageTitle` |
| PurchaseReportsView | `Views/Screens/PurchaseReportsView.xaml` | 175 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| PurchaseRequestView | `Views/Screens/PurchaseRequestView.xaml` | 278 | `PageTitle` |
| PurchasesView | `Views/Screens/PurchasesView.xaml` | 325 | `KpiLabel`, `KpiNumber` |
| SupplierEditorWindow | `Views/SupplierEditorWindow.xaml` | 94 | `CardDescription`, `Label`, `PageTitle` |
| SupplierInvoiceView | `Views/Screens/SupplierInvoiceView.xaml` | 265 | `PageTitle` |
| SupplierReturnView | `Views/Screens/SupplierReturnView.xaml` | 182 | `PageTitle` |

### لوحة التحكم — 1

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| DashboardView | `Views/Screens/DashboardView.xaml` | 1035 | `CardDescription`, `ChipText`, `HeroValue`, `Hint` |

## ٥. لسه قديمة — 6 ملف

| الشاشة | الملف | الأسطر | النوع | المالك | المخالفات |
| --- | --- | --- | --- | --- | --- |
| **السلك** | | | | | |
| DesignsView | `Views/Screens/DesignsView.xaml` | 141 | شاشة | السلك | 7 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| PrintingView | `Views/Screens/PrintingView.xaml` | 250 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle) |
| SilkReceiptView | `Views/Screens/SilkReceiptView.xaml` | 180 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, CardTitle) |
| **الشِل** | | | | | |
| NotAllowedView | `Views/Screens/NotAllowedView.xaml` | 24 | شاشة | الشِل | 1 حجم خط رقمي · مفيش ستايل Typography |
| ShellWindow | `Views/ShellWindow.xaml` | 637 | نافذة/حوار | الشِل | مفيش ستايل Typography (بيستخدم: Caption) |
| **لوحة التحكم · الإعدادات** | | | | | |
| HomeAlertsView | `Views/Screens/HomeAlertsView.xaml` | 202 | شاشة | لوحة التحكم · الإعدادات | مفيش ستايل Typography (بيستخدم: Caption, CardNumber, ScreenTitle, SectionTitle) |

## ٦. ملاحظات

1. **الألوان خلصت:** صفر hex في `Views` كلها. اللي فاضل كله خطوط — 6 ملف من غير أي ستايل من `Typography.xaml`، و2 ملف فيه أحجام رقمية.
2. **`SewingOrderFormView`** هو الفورم اللي `DepartmentOrdersView` بتستضيفه لكل الأقسام (خياطة/سلك/DTF/سبليميشن)، ولسه من غير ستايلات v3 — يعني أربع شاشات في القائمة بتورّي فورم قديم جوه شاشة v3. مالكه: الخياطة.
3. **شاشة واحدة بأربع مفاتيح:** `DepartmentOrdersView` = `SewingOrders` + `SilkOrders` + `DtfOrders` + `SubOrders`.
4. **الشاشات الفرعية والمحاور** (`ItemsView`, `AccountingHubView`, `PurchasesView`, `SalesView` …) مش في القائمة الجانبية بس محسوبة هنا لأنها ملفات شاشات مسجّلة.
5. **ليه ملف «نضيف» من الألوان والأحجام بيتحسب قديم؟** لأنه بيستخدم `ScreenTitle` / `SectionTitle` / `Caption` / `Body` (من `Controls.xaml`) ومش أي ستايل من `Typography.xaml` — وهوية v3 في العنوان والأرقام هي `PageTitle` / `KpiNumber` / `Display` / `TableCell` … اللي اتولدوا مع v3. الملفات دي شكلها متظبط بس لسه على هرم النصوص القديم.
6. **نوافذ وحوارات** (تسجيل دخول، شِل، لوحة أوامر، نوافذ تحرير) مش شاشات عمل، لكنها داخلة في العدّ لأنها ملفات XAML في `Views`.
7. أرقام الأسطر من `wc -l` على الملف الحالي.

## ٧. إعادة التوليد

المصادر: `src/AllamErp.Wpf/Views/**/*.xaml`، `Theme/Typography.xaml`، وخريطة المالك من `ShellViewModel.BuildSidebar()` + `NavigationService.ScreenModules`. شغّل نفس أوامر §١ على main المحدّث بعد أي دفعة دمج.
