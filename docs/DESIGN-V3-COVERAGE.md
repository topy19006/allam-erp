# تغطية التصميم v3 — جرد الشاشات

> جرد آلي على `main` عند الكوميت `ee39715` (2026-12-28 22:10). **الملف ده جرد فقط — مفيش أي شاشة اتعدّلت فيه.**
> الدمج شغال على main دلوقتي، فأي رقم هنا لحظة الكوميت ده.

## ١. طريقة القياس

كل رقم هنا مقروء من الملفات نفسها بأوامر على الشجرة، مش تقدير:

```bash
find src/AllamErp.Wpf/Views -name "*.xaml" | sort            # كل ملفات الـXAML
grep -cE '#[0-9A-Fa-f]{3,8}' <file>                        # ألوان hex مكتوبة بالإيد
grep -cE 'FontSize="[[:space:]]*[0-9]' <file>               # أحجام خط رقمية
grep -oE 'StaticResource (PageTitle|KpiNumber|TableCell|MoneyText|...) ' <file>   # ستايلات Typography.xaml
```

**معيار «متحوّلة لـv3»:** الملف بيستخدم ستايل نص من `Theme/Typography.xaml` **معرّف في الثيم، مش محليًا جوه الملف**، + صفر ألوان hex، + صفر `FontSize` رقمي.

> ⚠️ **أهم حاجة في الجرد:** فحص «مفيش hex ومفيش FontSize رقمي» لوحده **مش كفاية**. فيه **66 ملف** نضيف من الاتنين وبرضه على شكل v2 — بيستخدموا `ScreenTitle` / `SectionTitle` / `Caption` / `NumericCell` القديمة ومش أي ستايل من `Typography.xaml`. اللي بيراقب الألوان بس هيعدّيهم كلهم. العلامة الحقيقية هي ستايلات `Typography.xaml`، وخصوصًا `PageTitle` (اتولد مع v3 في كوميت `386ecff`).

## ٢. الملخص

| البند | العدد |
| --- | --- |
| إجمالي ملفات XAML تحت `Views/` | **191** |
| ملفات شاشات (`Views/Screens/`) | 170 (منها 168 مسجّلة في `Navigation/Registrations`) |
| نوافذ/حوارات/مكوّنات | 21 |
| مفاتيح شاشات مسجّلة | 171 مفتاح (155 ظاهرين في القائمة الجانبية + 16 شاشة فرعية/محاور) |
| **متحوّلة لـv3** | **25** (شاشات: 24 · نوافذ: 1) |
| **لسه قديمة** | **166** (شاشات: 146 · نوافذ: 20) |
| فيها ستايلات v3 بس لسه فيها مخالفات (قيد التحويل) | 1 |
| فيها ألوان hex مكتوبة بالإيد | 8 |
| «نضيفة» من hex والخطوط لكن لسه v2 | 66 |

## ٣. المتحوّلة لـv3 — 25 ملف

| الشاشة | الملف | الأسطر | الموديول | دليل التحويل |
| --- | --- | --- | --- | --- |
| DtfCalculatorView | `Views/Screens/DtfCalculatorView.xaml` | 342 | DTF | `CardDescription`, `Hint`, `KpiLabel`, `KpiNumber`, `Label` |
| DtfOrderView | `Views/Screens/DtfOrderView.xaml` | 421 | DTF | `CardDescription`, `InvoiceTotal`, `KpiLabel`, `KpiNumber`, `Label` |
| DtfSheetsView | `Views/Screens/DtfSheetsView.xaml` | 309 | DTF | `CardDescription`, `Label`, `MoneyText`, `PageTitle`, `TableCellStrong` |
| DtfView | `Views/Screens/DtfView.xaml` | 510 | DTF | `CardDescription`, `Display`, `KpiLabel`, `KpiNumber`, `Meta` |
| DepartmentOrdersView | `Views/Screens/DepartmentOrdersView.xaml` | 562 | DTF · الخياطة · السلك سكرين · السبليميشن | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label`, `MoneyText` |
| DashboardView | `Views/Screens/DashboardView.xaml` | 1003 | الرئيسية | `CardDescription`, `ChipText`, `HeroValue`, `Hint`, `KpiLabel` |
| SublimationCalculatorView | `Views/Screens/SublimationCalculatorView.xaml` | 397 | السبليميشن | `CardDescription`, `Hint`, `KpiLabel`, `KpiNumber`, `Label` |
| SublimationOrderView | `Views/Screens/SublimationOrderView.xaml` | 472 | السبليميشن | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label`, `MoneyText` |
| SublimationRollsView | `Views/Screens/SublimationRollsView.xaml` | 324 | السبليميشن | `CardDescription`, `Label`, `PageTitle` |
| SublimationView | `Views/Screens/SublimationView.xaml` | 621 | السبليميشن | `CardDescription`, `Display`, `KpiLabel`, `KpiNumber`, `Label` |
| SilkCalculatorView | `Views/Screens/SilkCalculatorView.xaml` | 391 | السلك سكرين | `CardDescription`, `HeroValue`, `Hint`, `KpiLabel`, `Label` |
| SilkOrderFormView | `Views/Screens/SilkOrderFormView.xaml` | 611 | السلك سكرين | `CardDescription`, `Hint`, `InvoiceTotal`, `KpiLabel`, `Label` |
| SilkScreensView | `Views/Screens/SilkScreensView.xaml` | 210 | السلك سكرين | `CardDescription`, `KpiLabel`, `KpiNumber`, `Label`, `Meta` |
| CustomerFabricCustodyView | `Views/Screens/CustomerFabricCustodyView.xaml` | 353 | المخزون | `CardDescription`, `ChipText`, `Hint`, `KpiLabel`, `KpiNumber` |
| ItemsView | `Views/Screens/ItemsView.xaml` | 329 | المخزون | `CardDescription`, `ChipText`, `Hint`, `KpiLabel`, `KpiNumber` |
| ReportStockAgingView | `Views/Screens/ReportStockAgingView.xaml` | 188 | المخزون | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber`, `MoneyText` |
| StockCountView | `Views/Screens/StockCountView.xaml` | 251 | المخزون | `CardDescription`, `ChipText`, `Hint`, `KpiLabel`, `KpiNumber` |
| StockReportsView | `Views/Screens/StockReportsView.xaml` | 191 | المخزون | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber`, `MoneyText` |
| StockTransferView | `Views/Screens/StockTransferView.xaml` | 299 | المخزون | `CardDescription`, `ChipText`, `Hint`, `KpiLabel`, `KpiNumber` |
| WarehouseTreeSetupView | `Views/Screens/WarehouseTreeSetupView.xaml` | 128 | المخزون | `CardDescription`, `ChipText`, `Hint`, `KpiLabel`, `MoneyText` |
| WorkshopCustodyView | `Views/Screens/WorkshopCustodyView.xaml` | 303 | المخزون | `CardDescription`, `ChipText`, `KpiLabel`, `KpiNumber`, `Label` |
| PurchaseMatchView | `Views/Screens/PurchaseMatchView.xaml` | 152 | المشتريات | `KpiLabel`, `KpiNumber` |
| PurchasesView | `Views/Screens/PurchasesView.xaml` | 325 | المشتريات | `KpiLabel`, `KpiNumber` |
| PaperCenterView | `Views/Screens/PaperCenterView.xaml` | 189 | الورق المطبوع | `CardDescription`, `ChipText`, `Hint`, `PageTitle`, `TableCellStrong` |
| FilmPrintWindow | `Views/FilmPrintWindow.xaml` | 100 | نوافذ وحوارات | `CardDescription`, `PageTitle` |

## ٤. لسه قديمة — 166 ملف

مرتّبة بالموديول. عمود «المخالفات» بيقول إيه اللي مانع التصنيف كـv3.

### أوامر التشغيل — 1 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| ProductionView | `Views/Screens/ProductionView.xaml` | 263 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ScreenTitle, SectionTitle) |

### الإعدادات — 11 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| AdminSettingsView | `Views/Screens/AdminSettingsView.xaml` | 299 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| ApprovalsView | `Views/Screens/ApprovalsView.xaml` | 148 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, PillText, ScreenTitle, SectionTitle) |
| AuditLogView | `Views/Screens/AuditLogView.xaml` | 175 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| BranchesView | `Views/Screens/BranchesView.xaml` | 255 | شاشة | 6 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| DeviceSettingsView | `Views/Screens/DeviceSettingsView.xaml` | 86 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| FirstRunImportView | `Views/Screens/FirstRunImportView.xaml` | 97 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, PillText, ScreenTitle, SectionTitle) |
| PermissionsView | `Views/Screens/PermissionsView.xaml` | 213 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, ColumnHeader, ScreenTitle, SectionTitle) |
| SettingsView | `Views/Screens/SettingsView.xaml` | 270 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ScreenTitle, SectionTitle) |
| SystemStatusView | `Views/Screens/SystemStatusView.xaml` | 127 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, ScreenTitle, SectionTitle) |
| ToolsView | `Views/Screens/ToolsView.xaml` | 342 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| UsersView | `Views/Screens/UsersView.xaml` | 382 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |

### التقارير — 7 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| ReportComparisonView | `Views/Screens/ReportComparisonView.xaml` | 201 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ReportIdleStockView | `Views/Screens/ReportIdleStockView.xaml` | 261 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ReportProductivityView | `Views/Screens/ReportProductivityView.xaml` | 206 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ReportProfitabilityView | `Views/Screens/ReportProfitabilityView.xaml` | 283 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ReportQualityView | `Views/Screens/ReportQualityView.xaml` | 212 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ReportWasteView | `Views/Screens/ReportWasteView.xaml` | 237 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| ReportsView | `Views/Screens/ReportsView.xaml` | 258 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, ScreenTitle, SectionTitle) |

### الحسابات — 15 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| AccountingReportsView | `Views/Screens/AccountingReportsView.xaml` | 271 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardNumber, NumericCell, ScreenTitle, SectionTitle) |
| AccountingStatementsView | `Views/Screens/AccountingStatementsView.xaml` | 484 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardNumber, NumericCell, ScreenTitle, SectionTitle) |
| AccountingView | `Views/Screens/AccountingView.xaml` | 334 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| AssetsView | `Views/Screens/AssetsView.xaml` | 195 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| BankReconciliationView | `Views/Screens/BankReconciliationView.xaml` | 218 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| CashBoxesView | `Views/Screens/CashBoxesView.xaml` | 208 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| CashCountView | `Views/Screens/CashCountView.xaml` | 131 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| ChequesView | `Views/Screens/ChequesView.xaml` | 235 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| FinancialReportView | `Views/Screens/FinancialReportView.xaml` | 167 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardNumber, CardTitle, ScreenTitle, SectionTitle) |
| JournalEntryView | `Views/Screens/JournalEntryView.xaml` | 195 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| ManualJournalsView | `Views/Screens/ManualJournalsView.xaml` | 141 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| OpeningBalancesView | `Views/Screens/OpeningBalancesView.xaml` | 189 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, ColumnHeader, ScreenTitle, SectionTitle) |
| PeriodCloseView | `Views/Screens/PeriodCloseView.xaml` | 117 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, ScreenTitle, SectionTitle) |
| StatementsView | `Views/Screens/StatementsView.xaml` | 195 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| VouchersView | `Views/Screens/VouchersView.xaml` | 216 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |

### الحسابات · الإعدادات — 1 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| ExpensesView | `Views/Screens/ExpensesView.xaml` | 239 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |

### الخياطة — 12 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| ProductionCapacityView | `Views/Screens/ProductionCapacityView.xaml` | 223 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ProductionDailyEntryView | `Views/Screens/ProductionDailyEntryView.xaml` | 262 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| ProductionDeliveryView | `Views/Screens/ProductionDeliveryView.xaml` | 140 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| ProductionDistributionView | `Views/Screens/ProductionDistributionView.xaml` | 194 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| ProductionLogView | `Views/Screens/ProductionLogView.xaml` | 406 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ProductionOrderSheetView | `Views/Screens/ProductionOrderSheetView.xaml` | 353 | شاشة | 1 لون hex · 7 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ProductionReopenView | `Views/Screens/ProductionReopenView.xaml` | 122 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, ScreenTitle, SectionTitle) |
| ProductionScheduleView | `Views/Screens/ProductionScheduleView.xaml` | 277 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| ProductionStagesView | `Views/Screens/ProductionStagesView.xaml` | 293 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ColumnHeader, NumericCell, PillText, ScreenTitle) |
| ProductionVarianceView | `Views/Screens/ProductionVarianceView.xaml` | 191 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| ProductionWasteView | `Views/Screens/ProductionWasteView.xaml` | 160 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardNumber, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| StagePaymentsView | `Views/Screens/StagePaymentsView.xaml` | 179 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |

### الرئيسية · الإعدادات — 1 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| HomeAlertsView | `Views/Screens/HomeAlertsView.xaml` | 202 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardNumber, ScreenTitle, SectionTitle) |

### السلك سكرين — 12 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| DesignsView | `Views/Screens/DesignsView.xaml` | 141 | شاشة | 7 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| PrintingView | `Views/Screens/PrintingView.xaml` | 250 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle) |
| SeparationWorkspaceView | `Views/Screens/SeparationWorkspaceView.xaml` | 737 | شاشة | 25 لون hex · 34 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| SilkChangeLogView | `Views/Screens/SilkChangeLogView.xaml` | 164 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| SilkJobFormView | `Views/Screens/SilkJobFormView.xaml` | 1009 | شاشة | 94 لون hex · 36 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle) |
| SilkMaterialsView | `Views/Screens/SilkMaterialsView.xaml` | 251 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| SilkProfitView | `Views/Screens/SilkProfitView.xaml` | 242 | شاشة | 9 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| SilkQualityView | `Views/Screens/SilkQualityView.xaml` | 290 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SilkReceiptView | `Views/Screens/SilkReceiptView.xaml` | 180 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, SectionTitle) |
| SilkScreenView | `Views/Screens/SilkScreenView.xaml` | 483 | شاشة | 6 لون hex · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| SilkTechView | `Views/Screens/SilkTechView.xaml` | 496 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| SilkTicketView | `Views/Screens/SilkTicketView.xaml` | 415 | شاشة | 63 لون hex · 15 FontSize رقمي · فيه 4 ستايل Typography بس لسه ناقص |

### العملاء والموردون — 4 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| PartiesView | `Views/Screens/PartiesView.xaml` | 274 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| PartyDuplicatesView | `Views/Screens/PartyDuplicatesView.xaml` | 168 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| PartyMergeView | `Views/Screens/PartyMergeView.xaml` | 109 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, ScreenTitle, SectionTitle) |
| PartyProfileView | `Views/Screens/PartyProfileView.xaml` | 326 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |

### المبيعات — 18 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| CollectionsView | `Views/Screens/CollectionsView.xaml` | 246 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| CreditNotesView | `Views/Screens/CreditNotesView.xaml` | 175 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| CustomerStatementView | `Views/Screens/CustomerStatementView.xaml` | 199 | شاشة | 8 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| InvoiceEditorView | `Views/Screens/InvoiceEditorView.xaml` | 487 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, ScreenTitle, SectionTitle) |
| InvoiceView | `Views/Screens/InvoiceView.xaml` | 437 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| PartyAgingView | `Views/Screens/PartyAgingView.xaml` | 294 | شاشة | 6 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| PartyStatementView | `Views/Screens/PartyStatementView.xaml` | 225 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| QuotesView | `Views/Screens/QuotesView.xaml` | 279 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| SalesAnalysisView | `Views/Screens/SalesAnalysisView.xaml` | 192 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesCreditView | `Views/Screens/SalesCreditView.xaml` | 266 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesFieldCollectionsView | `Views/Screens/SalesFieldCollectionsView.xaml` | 150 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesInstallmentsView | `Views/Screens/SalesInstallmentsView.xaml` | 220 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesProfitLostView | `Views/Screens/SalesProfitLostView.xaml` | 189 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesQuoteFollowUpView | `Views/Screens/SalesQuoteFollowUpView.xaml` | 180 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesRepsView | `Views/Screens/SalesRepsView.xaml` | 216 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesReturnsQualityView | `Views/Screens/SalesReturnsQualityView.xaml` | 160 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| SalesView | `Views/Screens/SalesView.xaml` | 322 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| TopCustomersView | `Views/Screens/TopCustomersView.xaml` | 173 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |

### المخزون — 4 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| ItemCardView | `Views/Screens/ItemCardView.xaml` | 296 | شاشة | 5 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, ScreenTitle, SectionTitle) |
| PriceChangeView | `Views/Screens/PriceChangeView.xaml` | 220 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| StockView | `Views/Screens/StockView.xaml` | 376 | شاشة | 5 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| WarehousesView | `Views/Screens/WarehousesView.xaml` | 587 | شاشة | 21 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, ColumnHeader, NumericCell, ScreenTitle) |

### المشتريات — 7 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| GoodsReceiptEntryView | `Views/Screens/GoodsReceiptEntryView.xaml` | 198 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| PrintingMaterialsView | `Views/Screens/PrintingMaterialsView.xaml` | 201 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| PurchaseOrderEditorView | `Views/Screens/PurchaseOrderEditorView.xaml` | 259 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| PurchaseReportsView | `Views/Screens/PurchaseReportsView.xaml` | 175 | شاشة | 5 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| PurchaseRequestView | `Views/Screens/PurchaseRequestView.xaml` | 278 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| SupplierInvoiceView | `Views/Screens/SupplierInvoiceView.xaml` | 265 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| SupplierReturnView | `Views/Screens/SupplierReturnView.xaml` | 182 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |

### الموظفون — 24 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| AdjustmentsView | `Views/Screens/AdjustmentsView.xaml` | 165 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| AttendanceView | `Views/Screens/AttendanceView.xaml` | 514 | شاشة | 9 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| EmployeeEditorView | `Views/Screens/EmployeeEditorView.xaml` | 157 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardTitle, ScreenTitle, SectionTitle) |
| EmployeeFileView | `Views/Screens/EmployeeFileView.xaml` | 412 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| EmployeesView | `Views/Screens/EmployeesView.xaml` | 239 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| HrAdjustmentRulesView | `Views/Screens/HrAdjustmentRulesView.xaml` | 129 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| HrBadgeAttendanceView | `Views/Screens/HrBadgeAttendanceView.xaml` | 201 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| HrContractsView | `Views/Screens/HrContractsView.xaml` | 172 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| HrDailyAlertsView | `Views/Screens/HrDailyAlertsView.xaml` | 261 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ScreenTitle, SectionTitle) |
| HrEvaluationsView | `Views/Screens/HrEvaluationsView.xaml` | 132 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| HrLeavesView | `Views/Screens/HrLeavesView.xaml` | 186 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| HrLoansView | `Views/Screens/HrLoansView.xaml` | 114 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| HrPayslipsView | `Views/Screens/HrPayslipsView.xaml` | 134 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle) |
| HrSettlementCalcView | `Views/Screens/HrSettlementCalcView.xaml` | 118 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| HrTimelineView | `Views/Screens/HrTimelineView.xaml` | 88 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| HrTurnoverView | `Views/Screens/HrTurnoverView.xaml` | 96 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| LabourCostView | `Views/Screens/LabourCostView.xaml` | 160 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| LeavesView | `Views/Screens/LeavesView.xaml` | 452 | شاشة | 2 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| LoansView | `Views/Screens/LoansView.xaml` | 245 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| PayrollRunView | `Views/Screens/PayrollRunView.xaml` | 452 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, PillText, ScreenTitle, SectionTitle) |
| PayrollView | `Views/Screens/PayrollView.xaml` | 358 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, PillText, ScreenTitle, SectionTitle) |
| PieceRatesView | `Views/Screens/PieceRatesView.xaml` | 177 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| SettlementView | `Views/Screens/SettlementView.xaml` | 179 | شاشة | 10 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, NumericCell, ScreenTitle, SectionTitle) |
| WorkerDuesView | `Views/Screens/WorkerDuesView.xaml` | 193 | شاشة | 4 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |

### تحليلات المالك — 21 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| DataExchangeView | `Views/Screens/DataExchangeView.xaml` | 279 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| DepartmentProfitsView | `Views/Screens/DepartmentProfitsView.xaml` | 443 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, PillText, ScreenTitle, SectionTitle) |
| EtaInvoicingView | `Views/Screens/EtaInvoicingView.xaml` | 410 | شاشة | 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, NumericCell, ScreenTitle, SectionTitle) |
| IntegrationsView | `Views/Screens/IntegrationsView.xaml` | 304 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, ScreenTitle, SectionTitle) |
| MarginLadderView | `Views/Screens/MarginLadderView.xaml` | 21 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle) |
| OperationModesView | `Views/Screens/OperationModesView.xaml` | 295 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| OwnerDashboardView | `Views/Screens/OwnerDashboardView.xaml` | 137 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportCashForecastView | `Views/Screens/ReportCashForecastView.xaml` | 137 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportDailyOpsView | `Views/Screens/ReportDailyOpsView.xaml` | 137 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportDeliveriesView | `Views/Screens/ReportDeliveriesView.xaml` | 133 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, NumericCell, ScreenTitle, SectionTitle) |
| ReportDepartmentsView | `Views/Screens/ReportDepartmentsView.xaml` | 114 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportLostSalesView | `Views/Screens/ReportLostSalesView.xaml` | 100 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportManagementView | `Views/Screens/ReportManagementView.xaml` | 101 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportMaterialUseView | `Views/Screens/ReportMaterialUseView.xaml` | 114 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportOnTimeDeliveryView | `Views/Screens/ReportOnTimeDeliveryView.xaml` | 137 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportOrderActualCostView | `Views/Screens/ReportOrderActualCostView.xaml` | 137 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportPlanVsActualView | `Views/Screens/ReportPlanVsActualView.xaml` | 114 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportPurchaseUseView | `Views/Screens/ReportPurchaseUseView.xaml` | 100 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportSupplierAgingView | `Views/Screens/ReportSupplierAgingView.xaml` | 137 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportTopItemsView | `Views/Screens/ReportTopItemsView.xaml` | 100 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ReportYearOverYearView | `Views/Screens/ReportYearOverYearView.xaml` | 100 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |

### شاشات فرعية ومحاور (مش في القائمة) — 8 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| AccountingHubView | `Views/Screens/AccountingHubView.xaml` | 226 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardNumber, CardTitle, ScreenTitle, SectionTitle) |
| ChartOfAccountsView | `Views/Screens/ChartOfAccountsView.xaml` | 188 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardNumber, ColumnHeader, NumericCell, ScreenTitle, SectionTitle) |
| DebtAgingView | `Views/Screens/DebtAgingView.xaml` | 100 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardNumber, ScreenTitle) |
| GeneralLedgerView | `Views/Screens/GeneralLedgerView.xaml` | 106 | شاشة | مفيش ستايل Typography (بيستخدم: Caption, CardNumber, ScreenTitle) |
| NotAllowedView | `Views/Screens/NotAllowedView.xaml` | 24 | شاشة | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: مفيش) |
| SeparationRecoveryView | `Views/Screens/SeparationRecoveryView.xaml` | 118 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, PillText, ScreenTitle) |
| SewingOrderFormView | `Views/Screens/SewingOrderFormView.xaml` | 320 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, SectionTitle) |
| VatReturnView | `Views/Screens/VatReturnView.xaml` | 111 | شاشة | مفيش ستايل Typography (بيستخدم: Body, Caption, CardNumber, ScreenTitle) |

### نوافذ وحوارات — 20 ملف

| الشاشة | الملف | الأسطر | النوع | المخالفات |
| --- | --- | --- | --- | --- |
| AboutSeparationWindow | `Views/AboutSeparationWindow.xaml` | 118 | نافذة/حوار | 6 لون hex · 7 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ActivationWindow | `Views/ActivationWindow.xaml` | 125 | نافذة/حوار | مفيش ستايل Typography (بيستخدم: Body, Caption, CardTitle, ScreenTitle, SectionTitle) |
| ChangePasswordWindow | `Views/ChangePasswordWindow.xaml` | 28 | نافذة/حوار | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| CommandPaletteWindow | `Views/CommandPaletteWindow.xaml` | 118 | نافذة/حوار | 2 لون hex · 8 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption) |
| ConfirmDialog | `Views/ConfirmDialog.xaml` | 30 | نافذة/حوار | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: مفيش) |
| DatabasePasswordWindow | `Views/DatabasePasswordWindow.xaml` | 160 | نافذة/حوار | 7 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, ScreenTitle) |
| DesignPreviewWindow | `Views/DesignPreviewWindow.xaml` | 47 | نافذة/حوار | مفيش ستايل Typography (بيستخدم: Caption, SectionTitle) |
| ItemEditorWindow | `Views/ItemEditorWindow.xaml` | 114 | نافذة/حوار | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| LockWindow | `Views/LockWindow.xaml` | 33 | نافذة/حوار | مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| LoginWindow | `Views/LoginWindow.xaml` | 113 | نافذة/حوار | 2 لون hex · 3 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| MarginLadderPanel | `Views/Controls/MarginLadderPanel.xaml` | 139 | مكوّن | مفيش ستايل Typography (بيستخدم: Caption, SectionTitle) |
| PasswordPromptWindow | `Views/PasswordPromptWindow.xaml` | 22 | نافذة/حوار | مفيش ستايل Typography (بيستخدم: Caption, SectionTitle) |
| PricingWindow | `Views/PricingWindow.xaml` | 91 | نافذة/حوار | 5 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption, CardNumber, CardTitle, ScreenTitle, SectionTitle) |
| RegistrationMarkersWindow | `Views/RegistrationMarkersWindow.xaml` | 92 | نافذة/حوار | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| SeparationPreferencesWindow | `Views/SeparationPreferencesWindow.xaml` | 145 | نافذة/حوار | مفيش ستايل Typography (بيستخدم: Caption, ScreenTitle, SectionTitle) |
| ShellWindow | `Views/ShellWindow.xaml` | 481 | نافذة/حوار | 5 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Caption) |
| StageEditorWindow | `Views/StageEditorWindow.xaml` | 49 | نافذة/حوار | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| SupplierEditorWindow | `Views/SupplierEditorWindow.xaml` | 94 | نافذة/حوار | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |
| SupportWindow | `Views/SupportWindow.xaml` | 61 | نافذة/حوار | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, Caption, ColumnHeader, ScreenTitle, SectionTitle) |
| WarehouseEditorWindow | `Views/WarehouseEditorWindow.xaml` | 57 | نافذة/حوار | 1 FontSize رقمي · مفيش ستايل Typography (بيستخدم: Body, ColumnHeader, ScreenTitle) |

## ٥. ألوان مكتوبة بالإيد — أولوية قصوى

| الملف | hex | FontSize رقمي | الأسطر | ملاحظة |
| --- | --- | --- | --- | --- |
| `Views/Screens/SilkJobFormView.xaml` | 94 | 36 | 1009 | شاشة أوامر الطباعة — لسه على ألوانها القديمة |
| `Views/Screens/SilkTicketView.xaml` | 63 | 15 | 415 | كارت تشغيل ورشة مطبوع (ألوان ورق) — اتلمس في كوميت السلك #119 وباقي فيه hex |
| `Views/Screens/SeparationWorkspaceView.xaml` | 25 | 34 | 737 | كانفس فصل التصميمات — ألوان الكانفس |
| `Views/AboutSeparationWindow.xaml` | 6 | 7 | 118 | نافذة تعريفية |
| `Views/Screens/SilkScreenView.xaml` | 6 | 0 | 483 | لوحة السلك |
| `Views/CommandPaletteWindow.xaml` | 2 | 8 | 118 | لوحة الأوامر |
| `Views/LoginWindow.xaml` | 2 | 3 | 113 | شاشة الدخول |
| `Views/Screens/ProductionOrderSheetView.xaml` | 1 | 7 | 353 | ورقة تشغيل مطبوعة |

## ٦. ملاحظات على الجرد

1. **25 ملف بس على v3** على main لحد `ee39715` — التوزيع: المخزون (8) · DTF (4) · السبليميشن (4) · السلك سكرين (3) · المشتريات (2) · نوافذ وحوارات (1) · الرئيسية (1) · DTF · الخياطة · السلك سكرين · السبليميشن (1) · الورق المطبوع (1). الباقي كله لسه على v2 أو v1.
2. **دفعات اسمها «حوّلت الشاشات» وفيها شاشات لسه مش مطابقة للمعيار:**
   - **#121 شاشات المشتريات:** اتلمس فيها ٥ ملفات، **٢ بس** اللي مطابقين (`PurchasesView`، `PurchaseMatchView`). `PurchaseOrderEditorView` و`SupplierInvoiceView` و`SupplierReturnView` لسه على `ScreenTitle`/`SectionTitle`/`NumericCell` من غير أي ستايل v3.
   - **#119 شاشات السلك سكرين:** `SilkTicketView` دخل في الدفعة ولسه فيه **٦٣ لون hex و١٥ حجم خط** — كارت التشغيل المطبوع.
   - ده بالظبط النوع اللي يعدّي من غير ما حد ياخد باله: الكوميت بيقول «الدفعة خلصت» والجرد بيقول لأ.
3. **شاشة واحدة بتخدم أربع مفاتيح:** `DepartmentOrdersView` = `SewingOrders` + `SilkOrders` + `DtfOrders` + `SubOrders`. تحويلها مرة واحدة بيغطي أربع شاشات في القائمة، بس المحتوى بيتغيّر بالدور فمحتاجة مراجعة الأربع حالات.
4. **الشاشات الفرعية والمحاور مش في القائمة الجانبية** (`ItemsView`, `AccountingHubView`, `PurchasesView`, `SalesView` …) — بتتفتح من مجموعاتها، ومحسوبة في الجرد لأنها ملفات شاشات مسجّلة في `Navigation/Registrations`.
5. أرقام الأسطر من `wc -l` على الملف الحالي. أكبر الملفات: `SilkJobFormView` (١٠٠٩ سطر)، `DashboardView` (٨٧٠)، `SeparationWorkspaceView` (٧٣٧)، `SilkOrderFormView` (٦١١).
6. الجرد على **main** بس. فروع الوكلاء اللي لسه ما اندمجتش مش محسوبة، فأرقام «فاضل» بتنقص مع كل دمج — والأرقام هنا لحظة الكوميت المكتوب فوق.

## ٧. إعادة التوليد

المصادر: `src/AllamErp.Wpf/Views/**/*.xaml`، `Theme/Typography.xaml`، وخريطة الموديولات من `ShellViewModel.BuildSidebar()` + `NavigationService.ScreenModules`. بعد أي دفعة دمج، أعِد تشغيل نفس الأوامر على main المحدّث.
