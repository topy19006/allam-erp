# استيراد بيانات البرنامج القديم إلى ALLAM ERP

> **الخلاصة:** أداة `Allam.OldImport` بتقرأ قاعدة البرنامج القديم (Electron + Drizzle + SQLite)
> وبتنقل منها: دليل الحسابات، المخازن، العملاء والموردين، الأصناف، أرصدة المخزون، وأوامر التشغيل
> (سلك سكرين وخياطة)، بترحيل قيد افتتاحي واحد متوازن. أي صف مش مفهوم بيترفض مع سبب مكتوب
> في التقرير، ومفيش تكرار لو شغّلت الاستيراد أكتر من مرة.

---

## ١) فين قاعدة البرنامج القديم

| البرنامج | مكان الملف |
| --- | --- |
| القديم (Electron) | `%APPDATA%\allam-textile-erp\data\allam.db` |
| الجديد (WPF) | `%LOCALAPPDATA%\AllamERP\allam.db` |

الملفين اسمهم `allam.db` — **متخلطهمش**. خد نسخة من ملف القديم الأول وحطها في مكان تاني
(الأداة بتفتح القديم للقراءة فقط، بس النسخة الاحتياطية عادة أحسن).

> **مهم:** الأداة بتفتح قاعدة القديم `Mode=ReadOnly`. لو القديم شغال في نفس الوقت، اقفله الأول
> عشان ملف SQLite ما يبقاش مقفول في نص الكتابة.

## ٢) خريطة البيانات: القديم ← الجديد

القديم بيخزّن الفلوس كأعداد صحيحة بمقياس **×10000** (`*_int`)، والكميات بمقياس **×1000**
(`*_qty_int` / `qty_int`) — نفس `money.ts` في القديم. التحويل بيتم بالقسمة على 10000 و1000
بالظبط (مفيش أرقام عشرية ضايعة)، والتقريب بيتم مرة واحدة عند القيد (4 خانات للنقود، 3 للكميات).

### ٢-أ) دليل الحسابات

| القديم | الجديد | ملاحظات |
| --- | --- | --- |
| `accounts.code` | `Accounts.Code` | نفس الكود؛ لو موجود بنفس الاسم بيتعدّى |
| `accounts.name` | `Accounts.Name` | اسم مختلف بنفس الكود = **رفض** (مش كتابة فوق) |
| `accounts.account_type` | `Accounts.AccountType` | `asset / liability / equity / revenue / expense`؛ أي نوع تاني = رفض |
| `accounts.balance_int` | مش بينتقل هنا | الرصيد بيترحّل في القيد الافتتاحي |
| `account_mapping` | `AccountMappings` | بيتقرأ عشان نعرف أنهي حساب قديم هو ذمم/مخزون/خزينة |

الحساب القديم اللي له مقابل منطقي في الجديد (`cash` → `Cash`، `accounts_receivable` →
`AccountsReceivable`، `accounts_payable` → `AccountsPayable`، `inventory` → `Inventory` …)
**مش بيتكرر بكود تاني**؛ رصيده بيروح على الحساب الجديد المربوط.

### ٢-ب-١) الخزائن

| القديم (`acc_cash_boxes`) | الجديد (`CashBoxes`) | ملاحظات |
| --- | --- | --- |
| `code`, `name` | `Code`, `Name` | الكود مفتاح منع التكرار |
| `box_type` | `BoxType` | `cash` / `bank` |
| `account_code` | `AccountCode` | بيتحوّل لكود الحساب في الجديد عن طريق `account_mapping` |
| `balance_int` | `Balance` | ÷10000 |
| `custodian_name` | `Custodian` | |

**السندات (`acc_vouchers`) مش بتتنقل:** كل سند في الجديد لازم يكون له قيد محاسبي، وده معناه ترحيل
دفتر القديم كامل — مكتوب كملاحظة في التقرير.

### ٢-ب) المخازن

| القديم | الجديد |
| --- | --- |
| `stock_locations.code` | `Warehouses.Code` |
| `stock_locations.name_ar` | `Warehouses.NameAr` |
| `stock_locations.department` | `Warehouses.Kind` |
| — | `Warehouses.ParentWarehouseId` = المخزن المركزي |

`department`: فاضي/`main` → `central`، `sewing` → `garment`، `silk_screen` → `printing`،
`dtf` → `dtf`، `lc` → `sub`. أي قسم تاني = رفض.

### ٢-ج) العملاء والموردون

| القديم (`parties`) | الجديد | ملاحظات |
| --- | --- | --- |
| `party_role` | جدول `Customers` و/أو `Suppliers` | `both` بيتعمل مرتين (عميل ومورد) |
| `code`, `name`, `phone` | `Code`, `Name`, `Phone` | الكود والاسم مطلوبين |
| `tax_reg_no`, `comm_reg_no` | `TaxRegNo`, `CommRegNo` | |
| `payment_terms_days` | `PaymentTermsDays` | |
| `credit_limit_int` | `Customer.CreditLimit` | ÷10000 |
| `balance_int` | `Customer.Balance` + `OpeningBalance` / `Supplier.Balance` | ÷10000؛ لو صفر بيرجع لـ`opening_balance_int` بإشارة `opening_balance_type` |
| `status` | `IsOnHold` / `IsActive` | `on_hold` و`blocked` = موقوف |
| `party_type` | `Customer.Category` | `individual` → individual، `company` → merchant، `factory_cmt` → factory |
| `default_vat_treatment` | `DefaultVatTreatment` | `taxable / exempt / zero_rated` |
| `source_notes` | `Notes` | |
| `deleted_at` | — | المحذوف في القديم بيتعدّى (مش بينتقل) |

لو النسخة القديمة أقدم من جدول `parties` (فيها `customers` و`suppliers` بس)، الأداة بتقرا منهم.

### ٢-د) الأصناف

| القديم | الجديد |
| --- | --- |
| `items.sku` | `Items.Sku` |
| `items.name` | `Items.Name` |
| `items.unit` | `Items.BaseUnit` |
| `items.category` (نص) | `ItemCategories` (بتتعمل لو مش موجودة) + `Items.CategoryId` |
| `items.avg_cost_int` | `Items.AvgCost` ÷10000 |
| `items.min_qty_int` | `Items.MinQty` ÷1000 |
| `items.deleted_at` | المحذوف بيتعدّى |
| `inv_categories` | `ItemCategories` (مع `ParentId`) |

### ٢-هـ) أرصدة المخزون

| القديم (`stock_balances`) | الجديد (`StockBalances`) |
| --- | --- |
| `item_id` + `location_id` | `ItemId` + `WarehouseId` (بالكود، مش بالـid) |
| `qty_int` | `Qty` ÷1000 |
| `owner_type = own` | `AvgCost` بالتقييم الافتتاحي تحت |
| `owner_type = customer` | **مرفوض** — بضاعة أمانة عميل ومحتاجة رصيد أمانة بمستنداته |

#### التقييم الافتتاحي للمخزون (قاعدة صارمة)

الكميات بتتنقل دايمًا. التكلفة بتتحدد بالترتيب:

1. **آخر سعر شراء من القديم** (`price_history` لآخر تغيير سعر على الصنف) — لو موجود.
2. وإلا **متوسط تكلفة الصنف** (`items.avg_cost_int`) — لو أكبر من صفر.
3. وإلا **صفر ومعلَّم «محتاج تقييم»**.

المخزون **مايتقيّمش بصفر في السكوت**: الصنف اللي كميته موجودة وتكلفته مش معروفة بيتكتب في التقرير
تحت «الأصناف اللي محتاجة تقييم» (كود الصنف، الاسم، الكمية)، وقيمة المخزون الإجمالية **ماتتعرضش
على إنها رقم** لحد ما كل صنف يتقيّم. وبند المخزون في القيد الافتتاحي بيبقى بالتكاليف المعروفة بس،
مع تنبيه واضح إن المخزون مش داخل التقييم.

بعد ما صاحب المطبعة يدخل تكاليف الأصناف دي، بيتشغّل الاستيراد تاني (الاستيراد آمن للتكرار) فبيتقيّم
الباقي، وساعتها التقرير بيطبع **قيمة المخزون بعد التقييم** في سطر واضح.

### ٢-و) أوامر التشغيل

| القديم (`production_orders`) | الجديد | ملاحظات |
| --- | --- | --- |
| `department = silk_screen` | `PrintingJobs` | + `design_name` من `silkscreen_order_details` |
| `department = sewing*` | `ProductionOrders` | |
| `order_number` | `JobNumber` / `OrderNumber` | نفس الرقم (للرجوع للقديم) |
| `customer_id` | `CustomerId` | عن طريق `parties.legacy_customer_id` أو كود العميل القديم |
| `qty` | `QtyRequired` / `Qty` | لازم > 0 |
| `selling_price_int` | `SalePricePerPiece` (سلك) / `SalePrice` (خياطة) | ÷10000 |
| `estimated_cost_int`, `actual_cost_int` | `EstimatedCostTotal`/`EstimatedCost`، `ActualCost` | ÷10000 |
| `status` | حالة الجديد | `new` → prep/new، `in_progress` → printing/in_progress، `completed` → completed، `delivered` → completed/delivered، `cancelled` → cancelled |
| `dtf`, `lc` | **مرفوض** | أقسام مش مدعومة في الاستيراد ده |

## ٣) الترتيب وقواعد الأمان

المراحل بتنفّذ بالترتيب ده (كل مرحلة بتعتمد على اللي قبلها):

```
accounts ← warehouses ← treasury ← parties ← items ← stock ← opening ← orders
```

- **مفيش تكرار:** أي صف موجود بنفس المفتاح (كود الحساب، كود المخزن، كود الطرف، SKU، رقم الأمر)
  بيتعدّى وبيتحسب في عمود «اتعدّى (موجود)». تشغيل الأداة مرتين على نفس الملف بيدخل **صفر** صفوف جديدة.
- **مفيش كتابة فوق بيانات:** لو الكود موجود في الجديد **باسم مختلف**، الصف بيترفض بدل ما يتكتب فوقه.
- **أي صف مش مفهوم بيترفض بسببه:** نوع حساب غريب، نوع طرف غريب، مرجع (عميل/صنف/مخزن) مش موجود،
  كمية غير صالحة، قسم غير مدعوم، أو صف بضاعة أمانة عميل.
- **القيد الافتتاحي متوازن دايمًا:** بيتحسب من تفاصيل العملاء والموردين والمخزون + باقي أرصدة
  دليل الحسابات القديم، والفرق بيروح على «أرصدة افتتاحية» (حقوق ملكية). مدين = دائن بالظبط،
  وبيترحّل مرة واحدة بس (تشغيل تاني مش بيعمل قيد تاني).
- **مطابقة بالأرقام:** لو رصيد حساب الذمم/الموردين في القديم مختلف عن مجموع تفاصيل الأطراف
  المنقولة، الفرق بيظهر في «تنبيهات» التقرير بالجنيه — مش بيتخفي.
- **التراجع:** `--dry-run` بينفّذ كل حاجة ويرجعها (rollback) — مناسب للتجربة الأولى.
- **الطرف المزدوج (عميل ومورد):** له رصيد واحد في القديم، فبيتنقل على جانب العميل مرة واحدة
  والمورد بيبدأ بصفر — عشان الرصيد ما يتكررش في الذمم والدائنين، والملاحظة بتظهر في التقرير.

## ٤) التشغيل

من جوه الريبو:

```powershell
dotnet run --project tools\Allam.OldImport -c Release -- --old "<مسار allam.db القديم>" --dry-run
```

لو التجربة طلعت سليمة، شيل `--dry-run`:

```powershell
dotnet run --project tools\Allam.OldImport -c Release -- `
  --old "C:\Users\<user>\AppData\Roaming\allam-textile-erp\data\allam.db" `
  --new "C:\Users\<user>\AppData\Local\AllamERP\allam.db" `
  --report "C:\temp\allam-import"
```

| الخيار | المعنى |
| --- | --- |
| `--old <path>` | قاعدة البرنامج القديم (مطلوب) |
| `--new <path>` | قاعدة الجديد (افتراضي `%LOCALAPPDATA%\AllamERP\allam.db`) |
| `--password <value>` | كلمة سر قاعدة الجديد لو متشفرة (SQLCipher) |
| `--old-password <value>` | مفتاح قاعدة القديم لو كانت متشفرة |
| `--stages <list>` | مراحل محددة: `accounts,warehouses,parties,items,stock,opening,orders` |
| `--opening-date <yyyy-MM-dd>` | تاريخ القيد الافتتاحي (افتراضي النهارده) |
| `--no-opening` | من غير قيد افتتاحي |
| `--dry-run` | تشغيل تجريبي بيترجع كله |
| `--report <folder>` | مجلد التقرير (افتراضي `import-reports` جنب قاعدة الجديد) |

**رموز الخروج:** `0` نجاح، `1` فشل (مفيش أي كتابة — كله اترجع)، `2` خلص بس فيه صفوف مرفوضة.

> لو قاعدة الجديد مش موجودة، الأداة بتعملها وبتزرع دليل الحسابات الافتراضي (زي أول تشغيل للبرنامج).
> على قاعدة مستخدمة بالفعل، الاستيراد بيضيف بس ومش بيمسح أي حاجة.

## ٥) التقرير

كل تشغيل بيكتب ملفين في مجلد التقرير:

- `old-import-<timestamp>.md` — جدول المراحل (اتقرأ / اتستورد / اتعدّى / اترفض)، بيانات القيد
  الافتتاحي، التنبيهات، وكل صف مرفوض بسببه.
- `old-import-<timestamp>-rejected.csv` — نفس الصفوف المرفوضة بصيغة تفتح في إكسل (UTF-8 مع BOM).

وكمان بيتسجل صف في `ImportBatches` لكل مرحلة (`old-system:<stage>`) بالعدد والأخطاء والحالة.

التقرير فيه كمان قسم **«تغطية جداول القديم»**: عدد الجداول في القاعدة القديمة، المغطى منها،
وقايمة كل جدول مش مغطى بالمجموعة وسبب الاستبعاد — يعني أي جدول في قاعدة محمد بيظهر بالاسم.

## ٦) إيه اللي مش بينتقل (بشكل مقصود)

| مش بينتقل | السبب |
| --- | --- |
| القيود والفواتير التاريخية | الأرصدة بتتنقل كقيد افتتاحي واحد؛ دفتر القديم بيفضل مقروء في البرنامج القديم |
| بضاعة أمانة العملاء (`owner_type = customer`) | محتاجة رصيد أمانة بمستنداته وحيازته، مش رصيد ملك |
| أوامر DTF وLC | أقسام ليها نماذج مختلفة في الجديد؛ بتتنقل لاحقًا كمرحلة مستقلة |
| المستخدمين وكلمات السر | صلاحيات القديم مش متوافقة، والجديد بيعمل أول مستخدم بنفسه |
| المرفقات والصور (تصميمات، فيلم) | مسارات الملفات في القديم على جهاز تاني؛ تتنقل يدويًا لو محتاجة |
| إعدادات القديم (app_settings) | أرقام ضريبية وسياسات بتتظبط في إعدادات الجديد |

## ٧) التحقق بعد الاستيراد

1. **دليل الحسابات:** عدد الحسابات في الجديد ≥ القديم، والأكواد اللي اتخطّت ظاهرة في «ملاحظات المراحل».
2. **ميزان المراجعة:** قيد افتتاحي واحد، مدين = دائن، والفرق صفر.
3. **الأطراف:** `Customers.Balance` و`Suppliers.Balance` مطابقين لـ`parties.balance_int` ÷ 10000.
4. **المخزون:** مجموع (الكمية × متوسط التكلفة) = سطر المخزون في القيد الافتتاحي.
5. **الأوامر:** كل أمر قديم له نفس الرقم في الجديد بنفس الكمية.

## ٨) حدود معروفة

- الحسابات القديمة اللي بتشاور على أرصدة «ذمم» قديمة مختلفة عن مجموع تفاصيل الأطراف بتطلع تنبيه،
  مش بتتصحح تلقائيًا — القرار للمحاسب.
- أوامر الأقسام القديمة اللي عميلها محذوف بتترفض (مش بتتنسّب لعميل افتراضي).
- لو ملف القديم متشفر، لازم `--old-password`؛ من غيره الأداة بتفشل برسالة واضحة ومش بتكتب حاجة.

## ٩) الاختبارات

`tests/AllamErp.Integration.Tests/OldSystemImportTests.cs` بتبني قاعدة قديمة بنفس أعمدة القديم وتتحقق من:

- الترتيب والأعداد لكل مرحلة، ورفض الصفوف غير المفهومة بأسبابها.
- توازن القيد الافتتاحي (`مدين = دائن`) وربطه بمرجع `old_system_import`.
- إن التشغيل التاني بيدخل صفر صفوف وبيعمل صفر قيود.
- إن `--dry-run` مش بيسيب أي أثر.
- إن ملف مش بتاع القديم، أو نسخة ناقصة أعمدة، بتترفض برسالة بتقول الناقص بالظبط.

```powershell
dotnet test tests\AllamErp.Integration.Tests -c Release --filter "FullyQualifiedName~OldSystemImportTests"
```

## ١٠) تغطية جداول القديم — القايمة الكاملة

القديم فيه **١٧٨ جدول**. الاستيراد الحالي بيغطي **١١** منهم. الباقي **١٦٧** مش مغطى، وده
توزيعهم عشان القرار يبقى واضح: كل مجموعة وليه مش داخلة في النسخة دي، وهل محتاجة مرحلة جديدة.

### مغطى ✅

`accounts` · `account_mapping` · `parties` · `items` · `inv_categories` · `stock_locations` ·
`stock_balances` · `production_orders` · `silkscreen_order_details` · `acc_cash_boxes` · (وكذلك
`customers` و`suppliers` للنسخ الأقدم اللي لسه مفيهاش `parties`).

### مش مغطى — محتاج قرار (الأقرب للاستخدام اليومي)

| المجموعة | الجداول | ليه مش داخلة | محتاجة |
| --- | --- | --- | --- |
| القيود والفواتير التاريخية | `journal_entries` · `journal_lines` · `invoices` · `invoice_lines` · `invoice_payments` · `invoice_tax_details` · `credit_notes` · `credit_note_lines` · `sales_orders` · `sales_order_lines` | الأرصدة بتتنقل كقيد افتتاحي واحد؛ ترحيل دفتر كامل بيحتاج مطابقة سنة/فترة ضريبية | مرحلة «دفتر تاريخي» لو محمد عايز التقارير القديمة بالتفصيل |
| الخزينة والسندات | `acc_vouchers` · `acc_allocations` · `acc_cheques` · `acc_supplier_bills` · `acc_accruals` · `acc_recurring_templates` · `acc_wht_rates` | أرصدتها داخلة في القيد الافتتاحي على مستوى الحساب، مش على مستوى السند | مرحلة سندات لو محتاج تتبع الشيكات/الاستحقاقات |
| الأصول والبنوك والموازنات | `acc_fixed_assets` · `acc_bank_reconciliations` · `acc_bank_statement_lines` · `acc_budgets` · `acc_fiscal_years` · `acc_fiscal_periods` · `acc_cost_centers` | بيانات إدارية مش أرصدة؛ الفترات الضريبية بتتظبط في الجديد | تتنقل يدويًا أو مرحلة إعدادات |
| المخزون التفصيلي | `inv_lots` · `inv_receipts` · `inv_receipt_lines` · `inv_supplier_returns` · `inv_reservations` · `inv_purchase_orders` · `inv_bins` · `inv_count_sessions` · `inv_count_lines` · `inv_offcuts` · `inv_item_units` · `inv_cost_layers` · `stock_movements` · `fabric_rolls` | الرصيد الحالي اتنقل؛ الحركات التاريخية والفيفو مش بتتنقل | مرحلة حركات لو محتاج تاريخ الحركة |
| السلك سكرين التفصيلي | `silk_ink_types` · `silk_ink_deposits` · `silk_press_rates` · `silk_screens` · `silk_color_recipes` · `silk_color_recipe_items` · `silk_order_matrix` · `silk_order_positions` · `silk_order_colors` · `silk_order_notes` · `silk_stage_logs` · `silk_delivery_notes` · `silk_machine_stops` · `silk_quality_issues` · `silk_machine_maintenance` · `silk_ink_batches` · `silk_calibration_logs` · `silk_order_payments` · `silk_defect_reasons` · `silk_quotation_versions` | أوامر السلك اتنقلت برأسها؛ التفاصيل (مصفوفة المقاسات، الألوان، الخلطات، سجلات المراحل) لسه | مرحلة «تفاصيل السلك» — الأعلى أولوية لو محمد عايز أوامره القديمة كاملة |
| الخياطة التفصيلية | `sewing_order_details` · `sewing_order_matrix` · `sewing_order_materials` · `sewing_cutting_logs` · `sewing_cutting_details` · `sewing_defect_reasons` · `employee_stage_rates` · `sewing_operation_logs` · `sewing_packing_cartons` · `sewing_delivery_notes` · `styles` · `style_versions` · `style_bom_lines` · `sewing_operations` · `style_routing_steps` | نفس السبب — رأس الأمر بس اللي اتنقل | مرحلة «تفاصيل الخياطة» |
| DTF | `dtf_printers` · `dtf_consumables` · `dtf_consumption_rates` · `dtf_press_profiles` · `dtf_order_details` · `dtf_order_designs` · `dtf_order_garments` · `dtf_sheets` · `dtf_sheet_orders` · `dtf_sheet_logs` · `dtf_maintenance_logs` · `dtf_calibration_logs` · `dtf_pricing_tiers` · `dtf_customer_pricing_overrides` · `dtf_quotations` · `dtf_quotation_lines` | **مرفوض بالكامل حاليًا** (كل أمر DTF بيترفض بسبب مكتوب) | مرحلة DTF — مطلوبة لو عنده شغل DTF قديم |
| LC / السبليميشن | `lc_machines` · `lc_materials` · `lc_compatibility_rules` · `lc_process_params` · `lc_remnants` · `lc_finishing_rates` · `lc_order_details` · `lc_order_lines` · `lc_sheets` · `lc_sheet_shares` · `lc_shopfloor_logs` · `lc_maintenance_logs` · `lc_calibration_runs` · `lc_pricing_tiers` · `lc_customer_pricing_overrides` · `lc_quotations` · `lc_quotation_lines` | **مرفوض بالكامل حاليًا** | مرحلة LC |
| العملاء — تفاصيل | `party_contacts` · `party_addresses` · `party_specs` · `party_price_overrides` · `party_activity_logs` · `party_documents` | رأس الطرف اتنقل؛ جهات الاتصال والعناوين وتعديلات الأسعار لسه | سهلة نسبيًا — مرحلة صغيرة |
| الموارد البشرية | `employees` · `payroll_runs` · `hr_shifts` · `hr_loans` · `hr_loan_installments` · `hr_leave_requests` · `hr_bonuses_penalties` · `hr_attendance_advances` · `hr_payroll_debts` · `hr_employee_shifts` · `hr_holidays` · `hr_leave_ledger` · `hr_end_of_service` · `hr_devices` · `hr_device_users` · `hr_punches` · `hr_device_sync_log` · `hr_daily_attendance` | عقود ومرتبات وحضور — بيانات شخصية وحساسة ومحتاجة مراجعة محمد | مرحلة HR لو عايز تاريخ المرتبات |
| المصروفات | `expenses` · `expense_payments` · `exp_recurring_rules` | داخلة في القيد الافتتاحي كأرصدة حسابات بس | مرحلة مصروفات |
| المستخدمون والصلاحيات | `roles` · `role_permissions` · `users` · `approval_limits` · `doc_sequences` · `audit_log` | صلاحيات القديم مش متوافقة مع نموذج الجديد، والباسوردات مش بتتنقل | يدوي في إعدادات الجديد |
| إعدادات وملفات | `app_settings` · `form_drafts` · `backup_log` · `eta_config` · `integrity_checks` · `production_status_events` · `production_order_approvals` · `tech_pack_approvals` · `price_history` · `labor_efficiency_targets` · `machine_schedule_entries` | إعدادات/سجلات تشغيل، مالهاش مقابل مباشر | تُضبط في الجديد |
| مراكز العمل والوصفات والوحدات | `work_centers` · `work_center_rates` · `recipe_operations` · `cost_recipes` · `cost_recipe_lines` · `cost_materials` · `cost_material_links` · `cost_snapshots` · `unit_conversions` | **مستثناة بقرار محمد** (مراكز العمل، الوصفات، الوحدات المتعددة) | ولا حاجة — مش هتدخل |
| أخرى | `orders` · `order_sequences` · `production_logs` · `order_cost_lines` · `production_material_issues` · `production_material_issue_lines` · `production_time_tickets` | بقت جزء من أوامر الجديد أو مش مستخدمة في القديم | تتقرر مع مرحلة التفاصيل |

> الأرقام دي مبنية على `src/main/db/schema.ts` في `github.com/topy19006/erp` (١٧٨ جدول).
> لو محمد شاف أي جدول مهم في القايمة دي، كل مجموعة بتتحول لمرحلة مستقلة بنفس قواعد الأمان
> (تحقق، رفض بسباب، ومنع تكرار) — الأداة مصممة عشان المراحل تتضاف من غير ما تتغير.

## ١١) قاعدة قديمة تجريبية + تحقق مستقل

قبل ما نلمس بيانات محمد، الأداة نفسها بتولّد قاعدة قديمة **بنفس شكل قاعدته** (نفس أسماء الجداول
والأعمدة، فلوس ×10000، كميات ×1000، `parties`، `stock_balances`، `production_orders`،
`silkscreen_order_details`) ببيانات واقعية، وباقي جداول القديم بتتعمل فاضية عشان تقرير التغطية يقراها:

```powershell
dotnet run --project tools\Allam.OldImport -c Release -- sample --out C:\temp\old-sample.db --customers 300 --suppliers 200 --items 2000 --orders 1000
dotnet run --project tools\Allam.OldImport -c Release -- --old C:\temp\old-sample.db --new C:\temp\new.db --dry-run
dotnet run --project tools\Allam.OldImport -c Release -- --old C:\temp\old-sample.db --new C:\temp\new.db
dotnet run --project tools\Allam.OldImport -c Release -- verify --old C:\temp\old-sample.db --new C:\temp\new.db
```

`verify` بيقارن القاعدتين من الجداول نفسها (مش من التقرير) وبيطلع جدول مطابقة. نتيجة التشغيل
على القاعدة التجريبية الكبيرة (٣٠٠ عميل، ٢٠٠ مورد، ٢٠٠٠ صنف، ١٠٠٠ أمر):

| البند | القديم | الجديد | الفرق | الحالة |
| --- | ---: | ---: | ---: | --- |
| أرصدة العملاء | 18,758,867.67 | 18,758,867.67 | 0.00 | مطابق |
| أرصدة الموردين | 7,361,056.83 | 7,361,056.83 | 0.00 | مطابق |
| كمية المخزون (ملك) | 890,002.00 | 890,002.00 | 0.00 | مطابق |
| عدد الأصناف | 2,000 | 2,000 | 0 | مطابق |
| أوامر السلك سكرين | 611 | 611 | 0 | مطابق |
| أوامر الخياطة | 389 | 389 | 0 | مطابق |
| القيد الافتتاحي | — | مدين 193,231,984.35 = دائن 193,231,984.35 | 0.00 | متوازن |

كل ده بيشتغل في حوالي ١٢ ثانية لـ٥٥٠٠ صف. الاختبارات بتبني نفس النوع من القواعد تلقائيًا
(`Sample_database_of_the_old_shape_imports_clean_and_the_numbers_match`).
