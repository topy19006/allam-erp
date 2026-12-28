# تغطية التصميم v3 — جرد الشاشات

> جرد آلي على `main` عند الكوميت `7eb083d` (2026-12-28 22:30). **جرد فقط — مفيش أي شاشة اتعدّلت في الملف ده.**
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

> **نتيجة مهمة:** مفيش ولا لون hex واحد في `Views` كلها على `7eb083d` — صفر. اللي فاضل هو **الخطوط**: 86 ملف لسه فيهم أحجام خطوط رقمية أو مش بيستخدموا ستايلات `Typography.xaml` خالص.

## ٢. الملخص

| البند | العدد |
| --- | --- |
| إجمالي ملفات XAML تحت `Views/` | **191** |
| شاشات (`Views/Screens/`) | 170 |
| نوافذ/حوارات/مكوّنات | 21 |
| مفاتيح شاشات مسجّلة | 171 مفتاح (155 في القائمة الجانبية + 16 شاشة فرعية/محاور) |
| **متحوّلة لـv3** | **105** |
| **لسه قديمة** | **86** |
| ملفات فيها ألوان hex | 0 |
| ملفات فيها أحجام خطوط رقمية | 52 |
| ملفات من غير أي ستايل من `Typography.xaml` | 79 |

**تفصيل الـ86 الفاضلة:**

| الحالة | العدد |
| --- | --- |
| فيها أحجام خطوط رقمية **و**مفيش ستايلات v3 | 45 |
| مفيش فيها أحجام رقمية ولا ستايلات v3 (نضيفة من الاتنين بس لسه على الستايلات القديمة) | 34 |
| فيها ستايلات v3 بس لسه فيها أحجام رقمية | 7 |

## ٣. بالموديول (مالك الشاشة)

| المالك | الإجمالي | متحوّل | فاضل |
| --- | --- | --- | --- |
| التقارير | 29 | 9 | **20** |
| السلك | 19 | 4 | **15** |
| المبيعات | 18 | 5 | **13** |
| الشِل | 10 | 0 | **10** |
| HR | 24 | 15 | **9** |
| الإعدادات | 13 | 5 | **8** |
| الحسابات | 24 | 20 | **4** |
| المخازن | 14 | 11 | **3** |
| المستندات | 3 | 2 | **1** |
| المشتريات | 10 | 9 | **1** |
| لوحة التحكم · الإعدادات | 1 | 0 | **1** |
| الخياطة | 15 | 14 | **1** |
| لوحة التحكم | 1 | 1 | **0** |
| DTF · الخياطة · السلك | 1 | 1 | **0** |
| DTF | 8 | 8 | **0** |
| الحسابات · الإعدادات | 1 | 1 | **0** |
| **الإجمالي** | **191** | **105** | **86** |

## ٤. المتحوّلة لـv3 — 105 ملف

مجموعة بالمالك، وكل شاشة جنبها عدد الأسطر وستايلاتها.

### DTF — 8

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| DtfCalculatorView | `Views/Screens/DtfCalculatorView.xaml` | 342 | `CardDescription`, `Hint`, `KpiLabel`, `KpiNumber` |
| DtfOrderView | `Views/Screens/DtfOrderView.xaml` | 421 | `CardDescription`, `InvoiceTotal`, `KpiLabel`, `KpiNumber` |
| DtfSheetsView | `Views/Screens/DtfSheetsView.xaml` | 309 | `CardDescription`, `Label`, `MoneyText`, `PageTitle` |
| DtfView | `Views/Screens/DtfView.xaml` | 510 | `CardDescription`, `Display`, `KpiLabel`, `KpiNumber` |
| SublimationCalculatorView | `Views/Screens/SublimationCalculatorView.xaml` | 397 | `CardDescription`, `Hint`, `KpiLabel`, `KpiNumber` |
| SublimationOrderView | `Views/Screens/SublimationOrderView.xaml` | 472 | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label` |
| SublimationRollsView | `Views/Screens/SublimationRollsView.xaml` | 324 | `CardDescription`, `Label`, `PageTitle` |
| SublimationView | `Views/Screens/SublimationView.xaml` | 621 | `CardDescription`, `Display`, `KpiLabel`, `KpiNumber` |

### DTF · الخياطة · السلك — 1

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| DepartmentOrdersView | `Views/Screens/DepartmentOrdersView.xaml` | 562 | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label` |

### HR — 15

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| EmployeeEditorView | `Views/Screens/EmployeeEditorView.xaml` | 157 | `CardDescription`, `PageTitle` |
| HrAdjustmentRulesView | `Views/Screens/HrAdjustmentRulesView.xaml` | 128 | `CardDescription`, `PageTitle` |
| HrBadgeAttendanceView | `Views/Screens/HrBadgeAttendanceView.xaml` | 200 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrContractsView | `Views/Screens/HrContractsView.xaml` | 171 | `CardDescription`, `PageTitle` |
| HrDailyAlertsView | `Views/Screens/HrDailyAlertsView.xaml` | 260 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrLeavesView | `Views/Screens/HrLeavesView.xaml` | 185 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrLoansView | `Views/Screens/HrLoansView.xaml` | 113 | `CardDescription`, `PageTitle` |
| HrPayslipsView | `Views/Screens/HrPayslipsView.xaml` | 132 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrSettlementCalcView | `Views/Screens/HrSettlementCalcView.xaml` | 117 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| HrTurnoverView | `Views/Screens/HrTurnoverView.xaml` | 95 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| LoansView | `Views/Screens/LoansView.xaml` | 244 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| PayrollRunView | `Views/Screens/PayrollRunView.xaml` | 451 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| PayrollView | `Views/Screens/PayrollView.xaml` | 357 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| PieceRatesView | `Views/Screens/PieceRatesView.xaml` | 175 | `CardDescription`, `PageTitle` |
| WorkerDuesView | `Views/Screens/WorkerDuesView.xaml` | 194 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |

### الإعدادات — 5

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| AdminSettingsView | `Views/Screens/AdminSettingsView.xaml` | 369 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| DeviceSettingsView | `Views/Screens/DeviceSettingsView.xaml` | 116 | `CardDescription`, `ChipText`, `PageTitle` |
| PermissionsView | `Views/Screens/PermissionsView.xaml` | 238 | `CardDescription`, `ChipText`, `Meta`, `PageTitle` |
| SettingsView | `Views/Screens/SettingsView.xaml` | 491 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| UsersView | `Views/Screens/UsersView.xaml` | 431 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |

### التقارير — 9

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| IntegrationsView | `Views/Screens/IntegrationsView.xaml` | 416 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| ReportComparisonView | `Views/Screens/ReportComparisonView.xaml` | 201 | `CardDescription`, `PageTitle` |
| ReportIdleStockView | `Views/Screens/ReportIdleStockView.xaml` | 249 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| ReportProductivityView | `Views/Screens/ReportProductivityView.xaml` | 206 | `CardDescription`, `PageTitle` |
| ReportProfitabilityView | `Views/Screens/ReportProfitabilityView.xaml` | 283 | `CardDescription`, `PageTitle` |
| ReportQualityView | `Views/Screens/ReportQualityView.xaml` | 212 | `CardDescription`, `PageTitle` |
| ReportTopItemsView | `Views/Screens/ReportTopItemsView.xaml` | 101 | `CardDescription`, `Hint`, `KpiLabel`, `KpiNumber` |
| ReportWasteView | `Views/Screens/ReportWasteView.xaml` | 237 | `CardDescription`, `PageTitle` |
| ReportsView | `Views/Screens/ReportsView.xaml` | 258 | `CardDescription`, `PageTitle` |

### الحسابات — 20

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| AccountingReportsView | `Views/Screens/AccountingReportsView.xaml` | 269 | `CardDescription`, `Label`, `MoneyText`, `PageTitle` |
| AccountingStatementsView | `Views/Screens/AccountingStatementsView.xaml` | 483 | `CardDescription`, `PageTitle` |
| AccountingView | `Views/Screens/AccountingView.xaml` | 385 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| AssetsView | `Views/Screens/AssetsView.xaml` | 195 | `CardDescription`, `PageTitle` |
| BankReconciliationView | `Views/Screens/BankReconciliationView.xaml` | 218 | `CardDescription`, `PageTitle` |
| CashBoxesView | `Views/Screens/CashBoxesView.xaml` | 208 | `CardDescription`, `PageTitle` |
| CashCountView | `Views/Screens/CashCountView.xaml` | 131 | `CardDescription`, `PageTitle` |
| ChequesView | `Views/Screens/ChequesView.xaml` | 235 | `CardDescription`, `PageTitle` |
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
| StatementsView | `Views/Screens/StatementsView.xaml` | 198 | `CardDescription`, `Label`, `MoneyText`, `PageTitle` |
| VouchersView | `Views/Screens/VouchersView.xaml` | 216 | `CardDescription`, `PageTitle` |

### الحسابات · الإعدادات — 1

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| ExpensesView | `Views/Screens/ExpensesView.xaml` | 239 | `CardDescription`, `PageTitle` |

### الخياطة — 14

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| ProductionCapacityView | `Views/Screens/ProductionCapacityView.xaml` | 223 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionDailyEntryView | `Views/Screens/ProductionDailyEntryView.xaml` | 276 | `CardDescription`, `PageTitle` |
| ProductionDeliveryView | `Views/Screens/ProductionDeliveryView.xaml` | 140 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionDistributionView | `Views/Screens/ProductionDistributionView.xaml` | 203 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionLogView | `Views/Screens/ProductionLogView.xaml` | 412 | `CardDescription`, `PageTitle` |
| ProductionOrderSheetView | `Views/Screens/ProductionOrderSheetView.xaml` | 353 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionReopenView | `Views/Screens/ProductionReopenView.xaml` | 136 | `CardDescription`, `PageTitle` |
| ProductionScheduleView | `Views/Screens/ProductionScheduleView.xaml` | 283 | `CardDescription`, `PageTitle` |
| ProductionStagesView | `Views/Screens/ProductionStagesView.xaml` | 298 | `CardDescription`, `PageTitle` |
| ProductionVarianceView | `Views/Screens/ProductionVarianceView.xaml` | 205 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| ProductionView | `Views/Screens/ProductionView.xaml` | 269 | `CardDescription`, `PageTitle` |
| ProductionWasteView | `Views/Screens/ProductionWasteView.xaml` | 160 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |
| SewingOrderFormView | `Views/Screens/SewingOrderFormView.xaml` | 333 | `CardDescription`, `KpiLabel`, `KpiNumber`, `MoneyText` |
| StagePaymentsView | `Views/Screens/StagePaymentsView.xaml` | 195 | `CardDescription`, `KpiLabel`, `KpiNumber`, `PageTitle` |

### السلك — 4

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| SilkCalculatorView | `Views/Screens/SilkCalculatorView.xaml` | 391 | `CardDescription`, `HeroValue`, `Hint`, `KpiLabel` |
| SilkOrderFormView | `Views/Screens/SilkOrderFormView.xaml` | 611 | `CardDescription`, `Hint`, `InvoiceTotal`, `KpiLabel` |
| SilkScreensView | `Views/Screens/SilkScreensView.xaml` | 210 | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label` |
| SilkTicketView | `Views/Screens/SilkTicketView.xaml` | 415 | `CardDescription`, `Hint`, `MoneyText`, `PageTitle` |

### المبيعات — 5

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| CollectionsView | `Views/Screens/CollectionsView.xaml` | 246 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| CreditNotesView | `Views/Screens/CreditNotesView.xaml` | 175 | `PageTitle` |
| InvoiceEditorView | `Views/Screens/InvoiceEditorView.xaml` | 641 | `CardDescription`, `ChipText`, `Hint`, `InvoiceTotal` |
| InvoiceView | `Views/Screens/InvoiceView.xaml` | 468 | `InvoiceTotal`, `PageTitle` |
| QuotesView | `Views/Screens/QuotesView.xaml` | 279 | `PageTitle` |

### المخازن — 11

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| CustomerFabricCustodyView | `Views/Screens/CustomerFabricCustodyView.xaml` | 353 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| ItemCardView | `Views/Screens/ItemCardView.xaml` | 300 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| ItemsView | `Views/Screens/ItemsView.xaml` | 329 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| ReportStockAgingView | `Views/Screens/ReportStockAgingView.xaml` | 188 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| StockCountView | `Views/Screens/StockCountView.xaml` | 251 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| StockReportsView | `Views/Screens/StockReportsView.xaml` | 191 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |
| StockTransferView | `Views/Screens/StockTransferView.xaml` | 299 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| StockView | `Views/Screens/StockView.xaml` | 391 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| WarehouseTreeSetupView | `Views/Screens/WarehouseTreeSetupView.xaml` | 128 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| WarehousesView | `Views/Screens/WarehousesView.xaml` | 632 | `CardDescription`, `ChipText`, `Hint`, `KpiLabel` |
| WorkshopCustodyView | `Views/Screens/WorkshopCustodyView.xaml` | 303 | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber` |

### المستندات — 2

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| FilmPrintWindow | `Views/FilmPrintWindow.xaml` | 100 | `CardDescription`, `PageTitle` |
| PaperCenterView | `Views/Screens/PaperCenterView.xaml` | 189 | `CardDescription`, `ChipText`, `Hint`, `PageTitle` |

### المشتريات — 9

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| GoodsReceiptEntryView | `Views/Screens/GoodsReceiptEntryView.xaml` | 194 | `CardDescription`, `ChipText`, `Label`, `Meta` |
| PrintingMaterialsView | `Views/Screens/PrintingMaterialsView.xaml` | 201 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| PurchaseMatchView | `Views/Screens/PurchaseMatchView.xaml` | 152 | `KpiLabel`, `KpiNumber` |
| PurchaseOrderEditorView | `Views/Screens/PurchaseOrderEditorView.xaml` | 259 | `PageTitle` |
| PurchaseReportsView | `Views/Screens/PurchaseReportsView.xaml` | 175 | `KpiLabel`, `KpiNumber`, `PageTitle` |
| PurchaseRequestView | `Views/Screens/PurchaseRequestView.xaml` | 278 | `PageTitle` |
| PurchasesView | `Views/Screens/PurchasesView.xaml` | 325 | `KpiLabel`, `KpiNumber` |
| SupplierInvoiceView | `Views/Screens/SupplierInvoiceView.xaml` | 265 | `PageTitle` |
| SupplierReturnView | `Views/Screens/SupplierReturnView.xaml` | 182 | `PageTitle` |

### لوحة التحكم — 1

| الشاشة | الملف | الأسطر | دليل التحويل |
| --- | --- | --- | --- |
| DashboardView | `Views/Screens/DashboardView.xaml` | 1003 | `CardDescription`, `ChipText`, `HeroValue`, `Hint` |

## ٥. لسه قديمة — 86 ملف

| الشاشة | الملف | الأسطر | النوع | المالك | المخالفات |
| --- | --- | --- | --- | --- | --- |
| **التقارير** | | | | | |
| DataExchangeView | `Views/Screens/DataExchangeView.xaml` | 279 | شاشة | التقارير | 3 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| DepartmentProfitsView | `Views/Screens/DepartmentProfitsView.xaml` | 443 | شاشة | التقارير | 1 حجم خط رقمي (1 في Setter) · مفيش ستايل Typography (بيستخدم: Body, Caption, PillText, ScreenTitle, SectionTitle) |
| EtaInvoicingView | `Views/Screens/EtaInvoicingView.xaml` | 410 | شاشة | التقارير | 3 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| MarginLadderPanel | `Views/Controls/MarginLadderPanel.xaml` | 139 | مكوّن | التقارير | 1 حجم خط رقمي (1 في Setter) · مفيش ستايل Typography (بيستخدم: Caption, SectionTitle) |
| MarginLadderView | `Views/Screens/MarginLadderView.xaml` | 21 | شاشة | التقارير | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle) |
| OperationModesView | `Views/Screens/OperationModesView.xaml` | 295 | شاشة | التقارير | 1 حجم خط رقمي (1 في Setter) · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| OwnerDashboardView | `Views/Screens/OwnerDashboardView.xaml` | 137 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportCashForecastView | `Views/Screens/ReportCashForecastView.xaml` | 137 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportDailyOpsView | `Views/Screens/ReportDailyOpsView.xaml` | 137 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportDeliveriesView | `Views/Screens/ReportDeliveriesView.xaml` | 133 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ReportDepartmentsView | `Views/Screens/ReportDepartmentsView.xaml` | 114 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportLostSalesView | `Views/Screens/ReportLostSalesView.xaml` | 100 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportManagementView | `Views/Screens/ReportManagementView.xaml` | 101 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportMaterialUseView | `Views/Screens/ReportMaterialUseView.xaml` | 114 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportOnTimeDeliveryView | `Views/Screens/ReportOnTimeDeliveryView.xaml` | 137 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportOrderActualCostView | `Views/Screens/ReportOrderActualCostView.xaml` | 137 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportPlanVsActualView | `Views/Screens/ReportPlanVsActualView.xaml` | 114 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportPurchaseUseView | `Views/Screens/ReportPurchaseUseView.xaml` | 100 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportSupplierAgingView | `Views/Screens/ReportSupplierAgingView.xaml` | 137 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportYearOverYearView | `Views/Screens/ReportYearOverYearView.xaml` | 100 | شاشة | التقارير | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| **السلك** | | | | | |
| AboutSeparationWindow | `Views/AboutSeparationWindow.xaml` | 118 | نافذة/حوار | السلك | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| DesignPreviewWindow | `Views/DesignPreviewWindow.xaml` | 47 | نافذة/حوار | السلك | مفيش ستايل Typography (بيستخدم: Caption, SectionTitle) |
| DesignsView | `Views/Screens/DesignsView.xaml` | 141 | شاشة | السلك | 7 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| PrintingView | `Views/Screens/PrintingView.xaml` | 250 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle) |
| SeparationPreferencesWindow | `Views/SeparationPreferencesWindow.xaml` | 145 | نافذة/حوار | السلك | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| SeparationRecoveryView | `Views/Screens/SeparationRecoveryView.xaml` | 118 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, PillText, ScreenTitle) |
| SeparationWorkspaceView | `Views/Screens/SeparationWorkspaceView.xaml` | 737 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| SilkChangeLogView | `Views/Screens/SilkChangeLogView.xaml` | 164 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| SilkJobFormView | `Views/Screens/SilkJobFormView.xaml` | 1009 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle) |
| SilkMaterialsView | `Views/Screens/SilkMaterialsView.xaml` | 251 | شاشة | السلك | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| SilkProfitView | `Views/Screens/SilkProfitView.xaml` | 242 | شاشة | السلك | 9 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| SilkQualityView | `Views/Screens/SilkQualityView.xaml` | 290 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SilkReceiptView | `Views/Screens/SilkReceiptView.xaml` | 180 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, SectionTitle) |
| SilkScreenView | `Views/Screens/SilkScreenView.xaml` | 483 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| SilkTechView | `Views/Screens/SilkTechView.xaml` | 496 | شاشة | السلك | مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| **المبيعات** | | | | | |
| CustomerStatementView | `Views/Screens/CustomerStatementView.xaml` | 199 | شاشة | المبيعات | 8 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| PartyAgingView | `Views/Screens/PartyAgingView.xaml` | 294 | شاشة | المبيعات | 6 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| PartyStatementView | `Views/Screens/PartyStatementView.xaml` | 225 | شاشة | المبيعات | 4 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesAnalysisView | `Views/Screens/SalesAnalysisView.xaml` | 192 | شاشة | المبيعات | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesCreditView | `Views/Screens/SalesCreditView.xaml` | 266 | شاشة | المبيعات | 4 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesFieldCollectionsView | `Views/Screens/SalesFieldCollectionsView.xaml` | 150 | شاشة | المبيعات | 3 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesInstallmentsView | `Views/Screens/SalesInstallmentsView.xaml` | 220 | شاشة | المبيعات | 2 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesProfitLostView | `Views/Screens/SalesProfitLostView.xaml` | 189 | شاشة | المبيعات | 2 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesQuoteFollowUpView | `Views/Screens/SalesQuoteFollowUpView.xaml` | 180 | شاشة | المبيعات | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesRepsView | `Views/Screens/SalesRepsView.xaml` | 216 | شاشة | المبيعات | 3 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesReturnsQualityView | `Views/Screens/SalesReturnsQualityView.xaml` | 160 | شاشة | المبيعات | 2 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesView | `Views/Screens/SalesView.xaml` | 322 | شاشة | المبيعات | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| TopCustomersView | `Views/Screens/TopCustomersView.xaml` | 173 | شاشة | المبيعات | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| **الشِل** | | | | | |
| ChangePasswordWindow | `Views/ChangePasswordWindow.xaml` | 28 | نافذة/حوار | الشِل | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| CommandPaletteWindow | `Views/CommandPaletteWindow.xaml` | 116 | نافذة/حوار | الشِل | مفيش ستايل Typography (بيستخدم: Caption) |
| ConfirmDialog | `Views/ConfirmDialog.xaml` | 30 | نافذة/حوار | الشِل | 1 حجم خط رقمي · مفيش ستايل Typography |
| DatabasePasswordWindow | `Views/DatabasePasswordWindow.xaml` | 160 | نافذة/حوار | الشِل | 7 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, ScreenTitle) |
| LockWindow | `Views/LockWindow.xaml` | 33 | نافذة/حوار | الشِل | مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| LoginWindow | `Views/LoginWindow.xaml` | 113 | نافذة/حوار | الشِل | مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| NotAllowedView | `Views/Screens/NotAllowedView.xaml` | 24 | شاشة | الشِل | 1 حجم خط رقمي · مفيش ستايل Typography |
| PasswordPromptWindow | `Views/PasswordPromptWindow.xaml` | 22 | نافذة/حوار | الشِل | مفيش ستايل Typography (بيستخدم: Caption, SectionTitle) |
| ShellWindow | `Views/ShellWindow.xaml` | 634 | نافذة/حوار | الشِل | مفيش ستايل Typography (بيستخدم: Caption) |
| SupportWindow | `Views/SupportWindow.xaml` | 61 | نافذة/حوار | الشِل | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, ScreenTitle, SectionTitle) |
| **HR** | | | | | |
| AdjustmentsView | `Views/Screens/AdjustmentsView.xaml` | 165 | شاشة | HR | 3 حجم خط رقمي · فيه 2 ستايل Typography بس الخطوط لسه رقمية |
| AttendanceView | `Views/Screens/AttendanceView.xaml` | 513 | شاشة | HR | 5 حجم خط رقمي · فيه 14 ستايل Typography بس الخطوط لسه رقمية |
| EmployeeFileView | `Views/Screens/EmployeeFileView.xaml` | 415 | شاشة | HR | 1 حجم خط رقمي · فيه 2 ستايل Typography بس الخطوط لسه رقمية |
| EmployeesView | `Views/Screens/EmployeesView.xaml` | 239 | شاشة | HR | 1 حجم خط رقمي · فيه 2 ستايل Typography بس الخطوط لسه رقمية |
| HrEvaluationsView | `Views/Screens/HrEvaluationsView.xaml` | 131 | شاشة | HR | 4 حجم خط رقمي · فيه 2 ستايل Typography بس الخطوط لسه رقمية |
| HrTimelineView | `Views/Screens/HrTimelineView.xaml` | 89 | شاشة | HR | 1 حجم خط رقمي · فيه 2 ستايل Typography بس الخطوط لسه رقمية |
| LabourCostView | `Views/Screens/LabourCostView.xaml` | 160 | شاشة | HR | 4 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| LeavesView | `Views/Screens/LeavesView.xaml` | 451 | شاشة | HR | 2 حجم خط رقمي · فيه 3 ستايل Typography بس الخطوط لسه رقمية |
| SettlementView | `Views/Screens/SettlementView.xaml` | 179 | شاشة | HR | 10 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| **الإعدادات** | | | | | |
| ActivationWindow | `Views/ActivationWindow.xaml` | 125 | نافذة/حوار | الإعدادات | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, ScreenTitle, SectionTitle) |
| ApprovalsView | `Views/Screens/ApprovalsView.xaml` | 148 | شاشة | الإعدادات | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, PillText, ScreenTitle, SectionTitle) |
| AuditLogView | `Views/Screens/AuditLogView.xaml` | 175 | شاشة | الإعدادات | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| BranchesView | `Views/Screens/BranchesView.xaml` | 255 | شاشة | الإعدادات | 6 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| FirstRunImportView | `Views/Screens/FirstRunImportView.xaml` | 97 | شاشة | الإعدادات | مفيش ستايل Typography (بيستخدم: Caption, PillText, ScreenTitle, SectionTitle) |
| PricingWindow | `Views/PricingWindow.xaml` | 91 | نافذة/حوار | الإعدادات | 5 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardNumber, CardTitle, ScreenTitle, SectionTitle) |
| SystemStatusView | `Views/Screens/SystemStatusView.xaml` | 127 | شاشة | الإعدادات | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, ScreenTitle, SectionTitle) |
| ToolsView | `Views/Screens/ToolsView.xaml` | 342 | شاشة | الإعدادات | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| **الحسابات** | | | | | |
| AccountingHubView | `Views/Screens/AccountingHubView.xaml` | 226 | شاشة | الحسابات | مفيش ستايل Typography (بيستخدم: Body, Caption, CardNumber, CardTitle, ScreenTitle, SectionTitle) |
| ChartOfAccountsView | `Views/Screens/ChartOfAccountsView.xaml` | 188 | شاشة | الحسابات | مفيش ستايل Typography (بيستخدم: Body, Caption, CardNumber, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| DebtAgingView | `Views/Screens/DebtAgingView.xaml` | 100 | شاشة | الحسابات | مفيش ستايل Typography (بيستخدم: Caption, CardNumber, ScreenTitle) |
| VatReturnView | `Views/Screens/VatReturnView.xaml` | 111 | شاشة | الحسابات | مفيش ستايل Typography (بيستخدم: Body, Caption, CardNumber, ScreenTitle) |
| **المخازن** | | | | | |
| ItemEditorWindow | `Views/ItemEditorWindow.xaml` | 114 | نافذة/حوار | المخازن | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| PriceChangeView | `Views/Screens/PriceChangeView.xaml` | 220 | شاشة | المخازن | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| WarehouseEditorWindow | `Views/WarehouseEditorWindow.xaml` | 57 | نافذة/حوار | المخازن | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| **المستندات** | | | | | |
| RegistrationMarkersWindow | `Views/RegistrationMarkersWindow.xaml` | 92 | نافذة/حوار | المستندات | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| **المشتريات** | | | | | |
| SupplierEditorWindow | `Views/SupplierEditorWindow.xaml` | 94 | نافذة/حوار | المشتريات | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| **لوحة التحكم · الإعدادات** | | | | | |
| HomeAlertsView | `Views/Screens/HomeAlertsView.xaml` | 202 | شاشة | لوحة التحكم · الإعدادات | مفيش ستايل Typography (بيستخدم: Caption, CardNumber, ScreenTitle, SectionTitle) |
| **الخياطة** | | | | | |
| StageEditorWindow | `Views/StageEditorWindow.xaml` | 49 | نافذة/حوار | الخياطة | 1 حجم خط رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |

## ٦. ملاحظات

1. **الألوان خلصت:** صفر hex في `Views` كلها. اللي فاضل كله خطوط — 79 ملف من غير أي ستايل من `Typography.xaml`، و52 ملف فيه أحجام رقمية.
2. **`SewingOrderFormView`** هو الفورم اللي `DepartmentOrdersView` بتستضيفه لكل الأقسام (خياطة/سلك/DTF/سبليميشن)، ولسه من غير ستايلات v3 — يعني أربع شاشات في القائمة بتورّي فورم قديم جوه شاشة v3. مالكه: الخياطة.
3. **شاشة واحدة بأربع مفاتيح:** `DepartmentOrdersView` = `SewingOrders` + `SilkOrders` + `DtfOrders` + `SubOrders`.
4. **الشاشات الفرعية والمحاور** (`ItemsView`, `AccountingHubView`, `PurchasesView`, `SalesView` …) مش في القائمة الجانبية بس محسوبة هنا لأنها ملفات شاشات مسجّلة.
5. **ليه ملف «نضيف» من الألوان والأحجام بيتحسب قديم؟** لأنه بيستخدم `ScreenTitle` / `SectionTitle` / `Caption` / `Body` (من `Controls.xaml`) ومش أي ستايل من `Typography.xaml` — وهوية v3 في العنوان والأرقام هي `PageTitle` / `KpiNumber` / `Display` / `TableCell` … اللي اتولدوا مع v3. الملفات دي شكلها متظبط بس لسه على هرم النصوص القديم.
6. **نوافذ وحوارات** (تسجيل دخول، شِل، لوحة أوامر، نوافذ تحرير) مش شاشات عمل، لكنها داخلة في العدّ لأنها ملفات XAML في `Views`.
7. أرقام الأسطر من `wc -l` على الملف الحالي.

## ٧. إعادة التوليد

المصادر: `src/AllamErp.Wpf/Views/**/*.xaml`، `Theme/Typography.xaml`، وخريطة المالك من `ShellViewModel.BuildSidebar()` + `NavigationService.ScreenModules`. شغّل نفس أوامر §١ على main المحدّث بعد أي دفعة دمج.
