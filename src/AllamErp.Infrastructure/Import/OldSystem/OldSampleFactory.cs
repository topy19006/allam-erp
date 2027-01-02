using System.Globalization;
using AllamErp.Domain.Common;
using Microsoft.Data.Sqlite;

namespace AllamErp.Infrastructure.Import.OldSystem;

/// <summary>
/// بيولّد قاعدة "قديمة" تجريبية بنفس شكل قاعدة البرنامج القديم (نفس أسماء الجداول والأعمدة،
/// الفلوس ×10000 والكميات ×1000) ببيانات واقعية — للتجربة على الأداة قبل ما تلمس بيانات حقيقية،
/// ولاختبارات الحجم الكبير.
///
/// الجداول اللي الاستيراد بيغطيها بتتعمل بأعمدتها الحقيقية كاملة. باقي جداول القديم بتتعمل
/// كجداول فاضية بنفس الاسم (عشان تقرير التغطية يعرضها زي ما هي في القاعدة الحقيقية).
/// </summary>
public static class OldSampleFactory
{
    public sealed record SampleOptions
    {
        public int Customers { get; init; } = 300;
        public int Suppliers { get; init; } = 200;
        public int Items { get; init; } = 2000;
        public int Orders { get; init; } = 1000;
        /// <summary>عدد الفواتير التاريخية؛ صفر = قاعدة أرصدة بس (من غير فواتير).</summary>
        public int Invoices { get; init; } = 400;
        public int Seed { get; init; } = 20261230;
        public int SilkSharePercent { get; init; } = 60;
    }

    /// <summary>باقي جداول القديم اللي مش مغطاة — بتتعمل فاضية عشان التقرير يقراها.</summary>
    private static readonly string[] OtherOldTables =
    {
        "attendance", "payments_received", "printing_jobs", "production_entries", "production_stages",
        "order_stage_progress", "order_material_consumption", "raw_materials", "material_categories",
        "inventory_transactions", "inventory_expense_links", "payroll", "factory_settings", "print_log",
        "print_presets", "change_log", "permissions", "sessions", "currency_presets", "schema_migrations",
        "app_settings", "roles", "users", "backup_log", "orders", "fabric_rolls", "inv_cost_layers",
        "stock_movements", "production_logs", "audit_log", "order_cost_lines",
        "eta_config", "expenses", "expense_payments",
        "employees", "payroll_runs", "styles", "style_versions", "style_bom_lines", "sewing_operations",
        "style_routing_steps", "order_sequences", "sewing_order_matrix", "sewing_order_materials",
        "sewing_cutting_logs", "sewing_cutting_details", "sewing_defect_reasons", "employee_stage_rates",
        "sewing_operation_logs", "sewing_packing_cartons", "sewing_delivery_notes", "silk_ink_types",
        "silk_ink_deposits", "silk_press_rates", "silk_screens", "silk_color_recipes",
        "silk_color_recipe_items", "silk_order_matrix", "silk_order_positions", "silk_order_colors",
        "silk_order_notes", "silk_stage_logs", "silk_delivery_notes", "silk_machine_stops",
        "silk_quality_issues", "silk_machine_maintenance", "silk_ink_batches", "silk_calibration_logs",
        "dtf_printers", "dtf_consumables", "dtf_consumption_rates", "dtf_press_profiles",
        "dtf_order_details", "dtf_order_designs", "dtf_order_garments", "dtf_sheets", "dtf_sheet_orders",
        "dtf_sheet_logs", "dtf_maintenance_logs", "dtf_calibration_logs", "dtf_pricing_tiers",
        "dtf_customer_pricing_overrides", "dtf_quotations", "dtf_quotation_lines", "lc_machines",
        "lc_materials", "lc_compatibility_rules", "lc_process_params", "lc_remnants", "lc_finishing_rates",
        "lc_order_details", "lc_order_lines", "lc_sheets", "lc_sheet_shares", "lc_shopfloor_logs",
        "lc_maintenance_logs", "lc_calibration_runs", "lc_pricing_tiers", "lc_customer_pricing_overrides",
        "lc_quotations", "lc_quotation_lines", "party_contacts", "party_addresses", "party_specs",
        "party_price_overrides", "party_activity_logs", "party_documents", "inv_item_units", "inv_lots",
        "inv_receipts", "inv_receipt_lines", "inv_supplier_returns", "inv_reservations",
        "inv_purchase_orders", "inv_bins", "inv_count_sessions", "inv_count_lines", "inv_offcuts",
        "acc_fiscal_years", "acc_fiscal_periods", "acc_recurring_templates",
        "acc_vouchers", "acc_cheques", "acc_supplier_bills", "acc_allocations", "acc_accruals",
        "acc_wht_rates", "acc_fixed_assets", "acc_bank_reconciliations", "acc_bank_statement_lines",
        "acc_cost_centers", "acc_budgets", "exp_recurring_rules", "hr_shifts", "hr_loans",
        "hr_loan_installments", "hr_leave_requests", "hr_bonuses_penalties", "role_permissions",
        "silk_order_payments", "hr_attendance_advances", "hr_payroll_debts", "hr_employee_shifts",
        "hr_holidays", "hr_leave_ledger", "hr_end_of_service", "hr_devices", "hr_device_users",
        "hr_punches", "hr_device_sync_log", "hr_daily_attendance", "doc_sequences", "credit_notes",
        "credit_note_lines", "cost_materials", "cost_recipes", "cost_recipe_lines", "cost_snapshots",
        "cost_material_links", "work_centers", "work_center_rates", "recipe_operations",
        "production_status_events", "production_order_approvals", "production_material_issues",
        "production_material_issue_lines", "production_time_tickets", "approval_limits",
        "tech_pack_approvals", "unit_conversions", "form_drafts", "silk_defect_reasons",
        "integrity_checks", "labor_efficiency_targets", "price_history", "silk_quotation_versions",
        "sales_orders", "sales_order_lines", "machine_schedule_entries", "customers", "suppliers"
    };

    private static readonly string[] CompanyPrefixes = { "مصنع", "شركة", "ورشة", "محل", "مؤسسة" };
    private static readonly string[] CompanyWords =
    {
        "النور", "الدلتا", "الأمل", "السلام", "مصر", "النصر", "الحرية", "الرواد", "الوفاء", "الصفا",
        "الغد", "الفردوس", "الأندلس", "اليرموك", "بدر", "النجاح", "التميز", "الاتحاد", "العروبة", "المستقبل"
    };
    private static readonly string[] CompanySuffixes = { "للملابس", "للطباعة", "للتجارة", "للنسيج", "للملابس الجاهزة", "للتوريدات" };
    private static readonly string[] PeopleNames = { "أحمد", "محمد", "مصطفى", "إبراهيم", "خالد", "سامي", "ياسر", "هشام", "عمرو", "طارق" };
    private static readonly string[] PeopleFamilies = { "المصري", "علام", "الشريف", "عبد الله", "السيد", "حسن", "فؤاد", "النجار" };
    private static readonly string[] ItemBase =
    {
        "حبر بلاستيسول", "حبر مائي", "إيمولشن", "حساسية", "فيلم A4", "فيلم A3", "شبلونة 60×80",
        "شبلونة 40×60", "قماش قطن", "خيط بوليستر", "ورق حراري", "مسحوق DTF", "فيلم DTF", "مذيب تنظيف",
        "سكوتش طباعة", "مقص كهربائي", "إبرة ماكينة", "زيت ماكينة"
    };
    private static readonly string[] ItemVariants = { "أبيض", "أسود", "أحمر", "أزرق", "أصفر", "شفاف", "مطفي", "لامع" };
    private static readonly string[] Categories = { "أحبار", "شبلونات", "أفلام", "خامات", "قطع غيار" };
    private static readonly string[] Statuses = { "new", "in_progress", "completed", "delivered", "cancelled" };
    private static readonly string[] Departments = { "silk_screen", "sewing" };
    private static readonly string[] Units = { "كجم", "متر", "ورقة", "قطعة", "لتر" };

    private static string Iso(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string Create(string path, SampleOptions? options = null)
    {
        options ??= new SampleOptions();
        var random = new Random(options.Seed);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        if (File.Exists(path)) File.Delete(path);

        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var transaction = connection.BeginTransaction();

        void Exec(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = transaction;
            command.ExecuteNonQuery();
        }

        long Insert(string table, string columns, params object?[] values)
        {
            using var command = connection.CreateCommand();
            var names = columns.Split(',', StringSplitOptions.TrimEntries);
            var parameters = names.Select((_, index) => "$p" + index).ToArray();
            command.CommandText = $"INSERT INTO \"{table}\" ({columns}) VALUES ({string.Join(",", parameters)})";
            for (var index = 0; index < values.Length; index++) command.Parameters.AddWithValue(parameters[index], values[index] ?? DBNull.Value);
            command.Transaction = transaction;
            command.ExecuteNonQuery();
            using var idCommand = connection.CreateCommand();
            idCommand.CommandText = "SELECT last_insert_rowid()";
            idCommand.Transaction = transaction;
            return (long)idCommand.ExecuteScalar()!;
        }

        Exec(Schema);
        foreach (var table in OtherOldTables) Exec($"CREATE TABLE IF NOT EXISTS \"{table}\" (id INTEGER PRIMARY KEY AUTOINCREMENT);");

        // ---------------- الأطراف
        var customers = new List<(long Id, decimal Balance)>();
        for (var index = 1; index <= options.Customers; index++)
        {
            var isCompany = random.Next(100) < 70;
            var name = isCompany
                ? $"{CompanyPrefixes[random.Next(CompanyPrefixes.Length)]} {CompanyWords[random.Next(CompanyWords.Length)]} {CompanySuffixes[random.Next(CompanySuffixes.Length)]}"
                : $"{PeopleNames[random.Next(PeopleNames.Length)]} {PeopleFamilies[random.Next(PeopleFamilies.Length)]}";
            var role = random.Next(100) < 8 ? "both" : "customer";
            var balance = random.Next(100) switch
            {
                < 25 => 0m,
                < 92 => RoundingPolicy.Round((decimal)(random.NextDouble() * 180000), 2),
                _ => -RoundingPolicy.Round((decimal)(random.NextDouble() * 25000), 2)
            };
            var id = Insert("parties",
                "party_role,code,party_type,name,phone,tax_reg_no,comm_reg_no,status,source_notes,payment_terms_days,credit_limit_int,opening_balance_int,opening_balance_type,balance_int,default_vat_treatment,legacy_customer_id,deleted_at,created_at",
                role, $"CUS-{index:0000}", isCompany ? "company" : "individual", name,
                $"01{random.Next(100000000, 199999999)}", random.Next(100) < 60 ? $"{random.Next(100000000, 999999999)}" : "",
                random.Next(100) < 40 ? $"{random.Next(100000, 999999)}" : "",
                random.Next(100) < 95 ? "active" : "on_hold", "", random.Next(0, 4) * 15,
                Money(random.Next(0, 300000)), 0m, "debit", Money(balance), "taxable",
                null, null, Iso(DateTime.UtcNow.AddDays(-random.Next(30, 700))));
            customers.Add((id, balance));
        }

        var suppliers = new List<(long Id, decimal Balance)>();
        for (var index = 1; index <= options.Suppliers; index++)
        {
            var name = $"{CompanyPrefixes[random.Next(CompanyPrefixes.Length)]} {CompanyWords[random.Next(CompanyWords.Length)]} للتوريدات";
            var balance = random.Next(100) < 20 ? 0m : RoundingPolicy.Round((decimal)(random.NextDouble() * 90000), 2);
            var id = Insert("parties",
                "party_role,code,party_type,name,phone,tax_reg_no,comm_reg_no,status,source_notes,payment_terms_days,credit_limit_int,opening_balance_int,opening_balance_type,balance_int,default_vat_treatment,legacy_customer_id,deleted_at,created_at",
                "supplier", $"SUP-{index:0000}", "company", name, $"01{random.Next(100000000, 199999999)}", "",
                "", "active", "", 30, 0m, 0m, "debit", Money(balance), "taxable", null, null,
                Iso(DateTime.UtcNow.AddDays(-random.Next(30, 900))));
            suppliers.Add((id, balance));
        }

        // ---------------- المخازن
        Insert("stock_locations", "code,name_ar,department,is_active,created_at", "MAIN", "المخزن المركزي", null, 1, Iso(DateTime.UtcNow.AddDays(-900)));
        Insert("stock_locations", "code,name_ar,department,is_active,created_at", "SILKSCREEN", "مخزن السلك سكرين", "silk_screen", 1, Iso(DateTime.UtcNow.AddDays(-900)));
        Insert("stock_locations", "code,name_ar,department,is_active,created_at", "SEWING", "مخزن الخياطة", "sewing", 1, Iso(DateTime.UtcNow.AddDays(-900)));

        // ---------------- التصنيفات والأصناف
        var categoryIds = new Dictionary<string, long>();
        foreach (var category in Categories)
            categoryIds[category] = Insert("inv_categories", "name,parent_id,created_at", category, null, Iso(DateTime.UtcNow.AddDays(-800)));

        var items = new List<(long Id, decimal AvgCost, decimal Qty)>();
        for (var index = 1; index <= options.Items; index++)
        {
            var baseName = ItemBase[random.Next(ItemBase.Length)];
            var variant = ItemVariants[random.Next(ItemVariants.Length)];
            var category = Categories[random.Next(Categories.Length)];
            var avgCost = RoundingPolicy.Round((decimal)(random.NextDouble() * 400 + 2), 2);
            var qty = RoundingPolicy.Round((decimal)(random.NextDouble() * 900), 3);
            var id = Insert("items",
                "sku,name,unit,category,tracked_by_roll,current_qty_int,min_qty_int,avg_cost_int,deleted_at,created_at",
                $"SKU-{index:00000}", $"{baseName} {variant} {index}", Units[random.Next(Units.Length)],
                category, 0, Qty(qty), Qty(random.Next(1, 40)), Money(avgCost), null,
                Iso(DateTime.UtcNow.AddDays(-random.Next(10, 800))));
            items.Add((id, avgCost, qty));
        }

        // ---------------- أرصدة المخزون (ملك) — موزعة على المخازن
        decimal stockValue = 0m;
        var locationIds = new long[] { 1, 2, 3 };
        foreach (var (itemId, avgCost, qty) in items)
        {
            if (qty <= 0m) continue;
            var locationId = locationIds[random.Next(locationIds.Length)];
            Insert("stock_balances", "item_id,location_id,owner_type,owner_customer_id,qty_int,updated_at",
                itemId, locationId, "own", null, Qty(qty), Iso(DateTime.UtcNow.AddDays(-random.Next(1, 60))));
            stockValue += RoundingPolicy.Round(qty * avgCost, 4);
        }

        // ---------------- أوامر التشغيل
        // أوامر كل عميل على حدة: الفاتورة في القديم بتربط بأمر إنتاج بتاع نفس العميل،
        // فالعيّنة لازم تحفظ الأمر ده عشان تقدر تولّد ربط فواتير حقيقي (شوف قسم الفواتير).
        var ordersByCustomer = new Dictionary<long, List<long>>();
        for (var index = 1; index <= options.Orders; index++)
        {
            var isSilk = random.Next(100) < options.SilkSharePercent;
            var department = isSilk ? Departments[0] : Departments[1];
            var customer = customers[random.Next(customers.Count)];
            var qty = random.Next(50, 5000);
            var salePerPiece = RoundingPolicy.Round((decimal)(random.NextDouble() * 25 + 3), 2);
            var costPerPiece = RoundingPolicy.Round(salePerPiece * (decimal)(0.55 + random.NextDouble() * 0.3), 2);
            var sale = RoundingPolicy.Round(salePerPiece * qty, 2);
            var cost = RoundingPolicy.Round(costPerPiece * qty, 2);
            var status = Statuses[random.Next(Statuses.Length)];
            var start = DateTime.UtcNow.AddDays(-random.Next(5, 400));
            var orderId = Insert("production_orders",
                "order_number,customer_id,department,status,start_date,due_date,qty,estimated_cost_int,actual_cost_int,selling_price_int,profit_int,profit_margin_pct_int,deleted_at,variance_int,variance_pct_int,closed_at,closed_by_user_id,archived_at,created_at",
                $"{(isSilk ? "SO" : "SE")}-{index:00000}", customer.Id, department, status,
                start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                start.AddDays(random.Next(2, 25)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                qty, Money(cost), Money(status is "completed" or "delivered" ? RoundingPolicy.Round(cost * 0.95m, 2) : cost),
                Money(sale), Money(sale - cost), 0, null, 0m, 0m, null, null, null, Iso(start));

            if (isSilk)
                Insert("silkscreen_order_details",
                    "production_order_id,design_name,color_count,frame_size_factor_int,ink_price_per_kg_int,ink_grams_per_piece_int,screen_setup_price_int,chem_cost_per_piece_int,waste_pct_int,source_type,sewing_order_id,product_name,positions_text,press_type,fabric_type,priority,design_image_path,design_version,customer_approved,approval_locked,estimated_snapshot_json,has_actual_data,cancel_reason,curing_temp_c,curing_time_sec,squeegee_notes,customer_approved_at,artwork_file_path,print_count",
                    orderId, $"تصميم {index}", random.Next(1, 6), 1000, Money(350), random.Next(1, 8), Money(150),
                    Money(RoundingPolicy.Round((decimal)(random.NextDouble() * 3), 2)), 5, "external", null,
                    "تيشيرت", "أمامي", "manual_carousel", "cotton", "normal", "", "v1", 1, 0, "{}", 0, "",
                    160, 90, "", "", "", random.Next(0, 3000));

            if (!ordersByCustomer.TryGetValue(customer.Id, out var customerOrders))
                ordersByCustomer[customer.Id] = customerOrders = new List<long>();
            customerOrders.Add(orderId);
        }

        // ---------------- الفواتير التاريخية (مع سطورها وتحصيلاتها)
        decimal invoicedReceivable = 0m;
        decimal collectedCash = 0m;
        // غير المسدد لكل عميل — نفس مصدر حساب الذمم، عشان أرصدة الأطراف تبقى مطابقة للحساب.
        var receivableByCustomer = new Dictionary<long, decimal>();
        var vatRateInt = 140000L; // 14%
        for (var index = 1; index <= options.Invoices; index++)
        {
            var customer = customers[random.Next(customers.Count)];
            var lineCount = random.Next(1, 4);
            var issued = DateTime.UtcNow.AddDays(-random.Next(10, 300));
            decimal subtotal = 0m, vat = 0m;
            // ٧٠٪ من الفواتير مربوطة بأمر إنتاج للعميل نفسه، والباقي بيع بلا أمر — زي الواقع.
            long? linkedOrder = null;
            if (ordersByCustomer.TryGetValue(customer.Id, out var ownOrders) && ownOrders.Count > 0
                && random.Next(100) < 70)
                linkedOrder = ownOrders[random.Next(ownOrders.Count)];
            var invoiceId = Insert("invoices",
                "invoice_number,order_id,customer_id,status,total_amount_int,paid_amount_int,discount_kind,discount_value_int,discount_amount_int,addition_amount_int,addition_note,issued_at,due_date",
                $"INV-{index:00000}", linkedOrder, customer.Id, "issued", 0L, 0L, "none", 0L, 0L, 0L, "",
                Iso(issued), issued.AddDays(30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

            for (var lineNo = 1; lineNo <= lineCount; lineNo++)
            {
                var qty = random.Next(1, 500);
                var price = RoundingPolicy.Round((decimal)(random.NextDouble() * 120 + 5), 2);
                var net = RoundingPolicy.Round(qty * price, 2);
                var lineVat = RoundingPolicy.Round(net * 0.14m, 2);
                subtotal += net;
                vat += lineVat;
                Insert("invoice_lines",
                    "invoice_id,line_no,item_id,description,item_code,unit,qty_x1000,unit_price_int,discount_int,net_int,vat_rate_pct_int,vat_int,total_int,source,created_at",
                    invoiceId, lineNo, null, $"بند فاتورة {index}-{lineNo}", "", "قطعة", Qty(qty), Money(price), 0L,
                    Money(net), vatRateInt, Money(lineVat), Money(net + lineVat), "manual", Iso(issued));
            }

            var total = Money2(subtotal + vat);
            var paidState = random.Next(100);
            var paid = paidState switch
            {
                < 45 => total,
                < 70 => RoundingPolicy.Round(total * (decimal)(random.NextDouble()), 2),
                _ => 0m
            };

            Insert("invoice_tax_details", "invoice_id,subtotal_amount_int,vat_amount_int,vat_rate_pct_int",
                invoiceId, Money(subtotal), Money(vat), vatRateInt);

            using (var update = connection.CreateCommand())
            {
                update.CommandText = "UPDATE invoices SET total_amount_int=$t, paid_amount_int=$p, status=$s WHERE id=$id";
                update.Parameters.AddWithValue("$t", Money(total));
                update.Parameters.AddWithValue("$p", Money(paid));
                update.Parameters.AddWithValue("$s", paid >= total ? "paid" : paid > 0m ? "partially_paid" : "issued");
                update.Parameters.AddWithValue("$id", invoiceId);
                update.Transaction = transaction;
                update.ExecuteNonQuery();
            }

            if (paid > 0m)
            {
                Insert("invoice_payments", "invoice_id,amount_int,method,paid_at", invoiceId, Money(paid),
                    random.Next(100) < 70 ? "cash" : "bank", Iso(issued.AddDays(random.Next(1, 20))));
                collectedCash += paid;
            }

            var outstanding = Money2(total - paid);
            invoicedReceivable += outstanding;
            receivableByCustomer[customer.Id] = receivableByCustomer.GetValueOrDefault(customer.Id) + outstanding;
        }

        // ---------------- دليل الحسابات + الربط (أرصدة متوازنة مطابقة للتفاصيل)
        // أرصدة العملاء لازم تيجي من نفس مصدر حساب الذمم: لو فيه فواتير، رصيد كل عميل =
        // مجموع غير المسدد في فواتيره، فمجموع أرصدة الأطراف = رصيد حساب ١٢٠٠ بالظبط.
        // قبل كده كانت أرصدة عشوائية مستقلة عن الفواتير، فالتحذير كان بيطلع على عيّنة سليمة —
        // والتحذير الكاذب صاحبه بيتعلم يتجاهله، فبيضيع التحذير الحقيقي معاه.
        if (options.Invoices > 0)
        {
            foreach (var customer in customers)
            {
                var derived = Money2(receivableByCustomer.GetValueOrDefault(customer.Id));
                using var update = connection.CreateCommand();
                update.CommandText = "UPDATE parties SET balance_int=$b WHERE id=$id";
                update.Parameters.AddWithValue("$b", Money(derived));
                update.Parameters.AddWithValue("$id", customer.Id);
                update.Transaction = transaction;
                update.ExecuteNonQuery();
            }
        }

        // لو فيه فواتير: الذمم = مجموع غير المسدد، والخزينة = التحصيلات + رصيد افتتاحي.
        // لو مفيش فواتير: الذمم = أرصدة الأطراف زي ما هي.
        var partyReceivable = options.Invoices > 0
            ? receivableByCustomer.Values.Sum()
            : customers.Sum(c => c.Balance);
        var receivable = options.Invoices > 0 ? invoicedReceivable : partyReceivable;
        var payable = suppliers.Sum(s => s.Balance);
        var cash = 50000m + collectedCash;
        var equity = RoundingPolicy.Round(cash + receivable + stockValue - payable, 2);

        Insert("accounts", "code,name,account_type,balance_int", "1100", "الخزينة النقدية", "asset", Money(cash));
        Insert("accounts", "code,name,account_type,balance_int", "1200", "ذمم العملاء", "asset", Money(receivable));
        Insert("accounts", "code,name,account_type,balance_int", "1300", "المخزون والخامات", "asset", Money(stockValue));
        Insert("accounts", "code,name,account_type,balance_int", "2100", "ذمم الموردين", "liability", Money(payable));
        Insert("accounts", "code,name,account_type,balance_int", "3100", "رأس المال وحقوق الملكية", "equity", Money(equity));
        Insert("accounts", "code,name,account_type,balance_int", "4100", "إيرادات المبيعات", "revenue", 0);
        Insert("accounts", "code,name,account_type,balance_int", "5100", "تكلفة المبيعات والإنتاج", "expense", 0);

        Insert("account_mapping", "mapping_key,account_code,description", "cash", "1100", "");
        Insert("account_mapping", "mapping_key,account_code,description", "accounts_receivable", "1200", "");
        Insert("account_mapping", "mapping_key,account_code,description", "inventory", "1300", "");
        Insert("account_mapping", "mapping_key,account_code,description", "accounts_payable", "2100", "");
        Insert("account_mapping", "mapping_key,account_code,description", "sales_revenue", "4100", "");

        // خزائن القديم: الرئيسية بالنقدية والبنك
        Insert("acc_cash_boxes", "code,name,box_type,account_code,balance_int,custodian_name,is_active",
            "CASH-MAIN", "الخزينة الرئيسية", "cash", "1100", Money(cash), "أمين الخزنة", 1);
        Insert("acc_cash_boxes", "code,name,box_type,account_code,balance_int,custodian_name,is_active",
            "BANK-MAIN", "الحساب البنكي", "bank", "1100", 0, "", 1);

        // قيد افتتاحي تاريخي في القديم — عشان يبان إن دفتر القديم مش بينتقل (بس الأرصدة بتتنقل)
        var entryId = Insert("journal_entries", "entry_number,description,reference_type,reference_id,posted,created_at",
            "OPEN-2025-12-31", "أرصدة افتتاحية", "opening_balance", "0", 1, Iso(new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc)));
        Insert("journal_lines", "journal_entry_id,account_id,debit_int,credit_int,department", entryId, 1, Money(cash), 0, null);
        Insert("journal_lines", "journal_entry_id,account_id,debit_int,credit_int,department", entryId, 2, Money(receivable), 0, null);
        Insert("journal_lines", "journal_entry_id,account_id,debit_int,credit_int,department", entryId, 3, Money(stockValue), 0, null);
        Insert("journal_lines", "journal_entry_id,account_id,debit_int,credit_int,department", entryId, 4, 0, Money(payable), null);
        Insert("journal_lines", "journal_entry_id,account_id,debit_int,credit_int,department", entryId, 5, 0, Money(equity), null);

        transaction.Commit();
        SqliteConnection.ClearAllPools();
        return path;
    }

    /// <summary>قرش كامل — نفس RoundingPolicy.Round(value, 2) اللي البرنامج بيستخدمه.
    /// الاسم القديم كان RoundingPolicy وده كان بيغطي على اسم النوع نفسه.</summary>
    private static decimal Money2(decimal value) => AllamErp.Domain.Common.RoundingPolicy.Round(value, 2);

    private static long Money(decimal value) => (long)Math.Round(value * 10000m, MidpointRounding.AwayFromZero);
    private static long Qty(decimal value) => (long)Math.Round(value * 1000m, MidpointRounding.AwayFromZero);

    /// <summary>الجداول اللي الاستيراد بيغطيها بأعمدتها الحقيقية (زي schema.ts في القديم).</summary>
    private const string Schema = """
        CREATE TABLE accounts (id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL, account_type TEXT NOT NULL, balance_int INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE account_mapping (id INTEGER PRIMARY KEY AUTOINCREMENT, mapping_key TEXT NOT NULL,
            account_code TEXT NOT NULL, description TEXT);
        CREATE TABLE parties (id INTEGER PRIMARY KEY AUTOINCREMENT, party_role TEXT NOT NULL DEFAULT 'customer',
            code TEXT NOT NULL UNIQUE, party_type TEXT NOT NULL DEFAULT 'company', name TEXT NOT NULL,
            normalized_name TEXT NOT NULL DEFAULT '', trade_name TEXT NOT NULL DEFAULT '',
            phone TEXT NOT NULL DEFAULT '', tax_reg_no TEXT NOT NULL DEFAULT '', comm_reg_no TEXT NOT NULL DEFAULT '',
            status TEXT NOT NULL DEFAULT 'active', source_notes TEXT NOT NULL DEFAULT '', tags_json TEXT NOT NULL DEFAULT '[]',
            default_salesperson TEXT NOT NULL DEFAULT '', preferred_contact_method TEXT NOT NULL DEFAULT 'phone',
            payment_terms_days INTEGER NOT NULL DEFAULT 0, credit_limit_int INTEGER NOT NULL DEFAULT 0,
            opening_balance_int INTEGER NOT NULL DEFAULT 0, opening_balance_type TEXT NOT NULL DEFAULT 'debit',
            opening_balance_date TEXT NOT NULL DEFAULT '', balance_int INTEGER NOT NULL DEFAULT 0,
            default_price_tier TEXT NOT NULL DEFAULT 'standard', default_discount_pct_x100 INTEGER NOT NULL DEFAULT 0,
            default_vat_treatment TEXT NOT NULL DEFAULT 'taxable', preferred_payment_method TEXT NOT NULL DEFAULT 'cash',
            legacy_customer_id INTEGER, legacy_supplier_id INTEGER, deleted_at TEXT, created_at TEXT NOT NULL);
        CREATE TABLE inv_categories (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL,
            parent_id INTEGER, created_at TEXT NOT NULL);
        CREATE TABLE items (id INTEGER PRIMARY KEY AUTOINCREMENT, sku TEXT NOT NULL UNIQUE, name TEXT NOT NULL,
            unit TEXT NOT NULL, category TEXT NOT NULL DEFAULT 'general', tracked_by_roll INTEGER NOT NULL DEFAULT 0,
            current_qty_int INTEGER NOT NULL DEFAULT 0, min_qty_int INTEGER NOT NULL DEFAULT 0,
            avg_cost_int INTEGER NOT NULL DEFAULT 0, deleted_at TEXT, created_at TEXT NOT NULL);
        CREATE TABLE stock_locations (id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE,
            name_ar TEXT NOT NULL, department TEXT, is_active INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL);
        CREATE TABLE stock_balances (id INTEGER PRIMARY KEY AUTOINCREMENT, item_id INTEGER NOT NULL,
            location_id INTEGER NOT NULL, owner_type TEXT NOT NULL DEFAULT 'own', owner_customer_id INTEGER,
            qty_int INTEGER NOT NULL DEFAULT 0, updated_at TEXT NOT NULL);
        CREATE TABLE production_orders (id INTEGER PRIMARY KEY AUTOINCREMENT, order_number TEXT NOT NULL UNIQUE,
            customer_id INTEGER NOT NULL, department TEXT NOT NULL, status TEXT NOT NULL,
            start_date TEXT NOT NULL, due_date TEXT NOT NULL, qty INTEGER NOT NULL,
            estimated_cost_int INTEGER NOT NULL DEFAULT 0, actual_cost_int INTEGER NOT NULL DEFAULT 0,
            selling_price_int INTEGER NOT NULL DEFAULT 0, profit_int INTEGER NOT NULL DEFAULT 0,
            profit_margin_pct_int INTEGER NOT NULL DEFAULT 0, deleted_at TEXT,
            variance_int INTEGER NOT NULL DEFAULT 0, variance_pct_int INTEGER NOT NULL DEFAULT 0,
            closed_at TEXT, closed_by_user_id INTEGER, archived_at TEXT, created_at TEXT NOT NULL);
        CREATE TABLE silkscreen_order_details (id INTEGER PRIMARY KEY AUTOINCREMENT,
            production_order_id INTEGER NOT NULL UNIQUE, design_name TEXT NOT NULL, color_count INTEGER NOT NULL,
            frame_size_factor_int INTEGER NOT NULL DEFAULT 1000, ink_price_per_kg_int INTEGER NOT NULL DEFAULT 0,
            ink_grams_per_piece_int INTEGER NOT NULL DEFAULT 0, screen_setup_price_int INTEGER NOT NULL DEFAULT 0,
            chem_cost_per_piece_int INTEGER NOT NULL DEFAULT 0, waste_pct_int INTEGER NOT NULL DEFAULT 0,
            source_type TEXT NOT NULL DEFAULT 'external', sewing_order_id INTEGER,
            product_name TEXT NOT NULL DEFAULT '', positions_text TEXT NOT NULL DEFAULT '',
            press_type TEXT NOT NULL DEFAULT 'manual_carousel', fabric_type TEXT NOT NULL DEFAULT 'cotton',
            priority TEXT NOT NULL DEFAULT 'normal', design_image_path TEXT NOT NULL DEFAULT '',
            design_version TEXT NOT NULL DEFAULT 'v1', customer_approved INTEGER NOT NULL DEFAULT 0,
            approval_locked INTEGER NOT NULL DEFAULT 0, estimated_snapshot_json TEXT NOT NULL DEFAULT '{}',
            has_actual_data INTEGER NOT NULL DEFAULT 0, cancel_reason TEXT NOT NULL DEFAULT '',
            curing_temp_c INTEGER NOT NULL DEFAULT 160, curing_time_sec INTEGER NOT NULL DEFAULT 90,
            squeegee_notes TEXT NOT NULL DEFAULT '', customer_approved_at TEXT NOT NULL DEFAULT '',
            artwork_file_path TEXT NOT NULL DEFAULT '', print_count INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE sewing_order_details (id INTEGER PRIMARY KEY AUTOINCREMENT,
            production_order_id INTEGER NOT NULL UNIQUE, mode TEXT NOT NULL, garment_model TEXT NOT NULL,
            fabric_meters_per_piece_int INTEGER NOT NULL DEFAULT 0, fabric_cost_per_meter_int INTEGER NOT NULL DEFAULT 0,
            waste_pct_int INTEGER NOT NULL DEFAULT 0, accessories_per_piece_int INTEGER NOT NULL DEFAULT 0,
            sewing_labor_per_piece_int INTEGER NOT NULL DEFAULT 0, overhead_per_piece_int INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE journal_entries (id INTEGER PRIMARY KEY AUTOINCREMENT, entry_number TEXT NOT NULL UNIQUE,
            description TEXT NOT NULL, reference_type TEXT NOT NULL, reference_id TEXT NOT NULL,
            posted INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL);
        CREATE TABLE journal_lines (id INTEGER PRIMARY KEY AUTOINCREMENT, journal_entry_id INTEGER NOT NULL,
            account_id INTEGER NOT NULL, debit_int INTEGER NOT NULL DEFAULT 0, credit_int INTEGER NOT NULL DEFAULT 0,
            department TEXT);
        CREATE TABLE acc_cash_boxes (id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL, box_type TEXT NOT NULL DEFAULT 'cash', account_code TEXT NOT NULL,
            balance_int INTEGER NOT NULL DEFAULT 0, custodian_name TEXT NOT NULL DEFAULT '',
            is_active INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE invoices (id INTEGER PRIMARY KEY AUTOINCREMENT, invoice_number TEXT NOT NULL UNIQUE,
            order_id INTEGER, customer_id INTEGER NOT NULL, status TEXT NOT NULL,
            total_amount_int INTEGER NOT NULL DEFAULT 0, paid_amount_int INTEGER NOT NULL DEFAULT 0,
            discount_kind TEXT NOT NULL DEFAULT 'none', discount_value_int INTEGER NOT NULL DEFAULT 0,
            discount_amount_int INTEGER NOT NULL DEFAULT 0, addition_amount_int INTEGER NOT NULL DEFAULT 0,
            addition_note TEXT NOT NULL DEFAULT '', issued_at TEXT NOT NULL, due_date TEXT NOT NULL);
        CREATE TABLE invoice_lines (id INTEGER PRIMARY KEY AUTOINCREMENT, invoice_id INTEGER NOT NULL,
            line_no INTEGER NOT NULL, item_id INTEGER, description TEXT NOT NULL, item_code TEXT NOT NULL DEFAULT '',
            unit TEXT NOT NULL DEFAULT '', qty_x1000 INTEGER NOT NULL DEFAULT 0, unit_price_int INTEGER NOT NULL DEFAULT 0,
            discount_int INTEGER NOT NULL DEFAULT 0, net_int INTEGER NOT NULL DEFAULT 0,
            vat_rate_pct_int INTEGER NOT NULL DEFAULT 0, vat_int INTEGER NOT NULL DEFAULT 0,
            total_int INTEGER NOT NULL DEFAULT 0, source TEXT NOT NULL DEFAULT 'manual', created_at TEXT NOT NULL);
        CREATE TABLE invoice_payments (id INTEGER PRIMARY KEY AUTOINCREMENT, invoice_id INTEGER NOT NULL,
            amount_int INTEGER NOT NULL, method TEXT NOT NULL, paid_at TEXT NOT NULL);
        CREATE TABLE invoice_tax_details (invoice_id INTEGER PRIMARY KEY, subtotal_amount_int INTEGER NOT NULL,
            vat_amount_int INTEGER NOT NULL DEFAULT 0, vat_rate_pct_int INTEGER NOT NULL DEFAULT 0);
        """;
}
