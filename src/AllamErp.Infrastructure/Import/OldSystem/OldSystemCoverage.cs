namespace AllamErp.Infrastructure.Import.OldSystem;

/// <summary>تغطية جداول القديم: إيه اللي بينتقل، وإيه اللي لأ وليه — بتتكتب في التقرير.</summary>
public static class OldSystemCoverage
{
    /// <summary>الجداول اللي الاستيراد بيقراها فعلًا.</summary>
    public static readonly IReadOnlySet<string> Covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "accounts", "account_mapping", "parties", "customers", "suppliers", "inv_categories", "items",
        "stock_locations", "stock_balances", "production_orders", "silkscreen_order_details",
        "acc_cash_boxes", "acc_fixed_assets", "employees", "hr_shifts", "invoices", "invoice_lines", "invoice_payments", "invoice_tax_details"
    };

    public sealed record Group(string Title, string Reason);

    private static readonly Group Treasury = new("الخزينة والمحاسبة",
        "أرصدتها داخلة في القيد الافتتاحي على مستوى الحساب، مش على مستوى السند");
    private static readonly Group Ledger = new("الفواتير والدفتر التاريخي",
        "الأرصدة بتتنقل كقيد افتتاحي واحد؛ ترحيل دفتر كامل محتاج مطابقة سنة/فترة ضريبية");
    private static readonly Group Inventory = new("المخزون التفصيلي",
        "الرصيد الحالي اتنقل. اللوطات (inv_lots) فيها كمية وتاريخ من غير تكلفة وحدة، فتحويلها لطبقات "
        + "فيفو هيسجّل تكلفة صفر ويغلط تقييم المخزون؛ والقديم مافيهوش جدول حركات مخزون أصلًا "
        + "(الجدول المسمّى stock_movements فيه بيانات سلك سكرين)");
    private static readonly Group Silk = new("تفاصيل السلك سكرين",
        "رأس الأمر اتنقل؛ مصفوفة المقاسات والألوان والخلطات وسجلات المراحل لسه");
    private static readonly Group Sewing = new("تفاصيل الخياطة",
        "رأس الأمر اتنقل؛ الموديلات والقص والتشغيل والتغليف لسه");
    private static readonly Group Dtf = new("DTF", "القسم مش مدعوم في الاستيراد حاليًا — أوامره بتترفض بالكامل");
    private static readonly Group Lc = new("LC / السبليميشن", "القسم مش مدعوم في الاستيراد حاليًا — أوامره بتترفض بالكامل");
    private static readonly Group Parties = new("تفاصيل العملاء والموردين",
        "رأس الطرف اتنقل؛ جهات الاتصال والعناوين وتعديلات الأسعار لسه");
    private static readonly Group Hr = new("الموارد البشرية",
        "الموظفون والورديات اتنقلوا؛ الحضور والمرتبات والسلف والبدلات لسه (محتاجة ربط بالحسابات)");
    private static readonly Group Expenses = new("المصروفات", "أرصدتها داخلة في القيد الافتتاحي؛ السندات نفسها لأ");
    private static readonly Group Security = new("المستخدمون والصلاحيات",
        "صلاحيات القديم مش متوافقة مع نموذج الجديد، والباسوردات مش بتتنقل");
    private static readonly Group Settings = new("إعدادات وسجلات تشغيل",
        "إعدادات/سجلات مالهاش مقابل مباشر — بتتظبط في الجديد");
    private static readonly Group Factory = new("قسم المصنع في البرنامج القديم",
        "أوامر المصنع والمصروفات والمرتبات والمخزون التفصيلي: رأس أمر التشغيل بيتنقل من production_orders، "
        + "لكن المصروفات والمرتبات والحركات اليومية محتاجة ربط بالحسابات قبل ترحيلها، فبتتسجل هنا ومش بتتحول");
    private static readonly Group Excluded = new("مستثنى بقرار المستخدم",
        "مراكز العمل والوصفات والوحدات المتعددة — محمد استثناها من النظام الجديد");
    private static readonly Group Other = new("أخرى", "مش داخلة في النسخة الحالية من الاستيراد");

    private static readonly Dictionary<string, Group> Explicit = new(StringComparer.OrdinalIgnoreCase)
    {
        ["journal_entries"] = Ledger, ["journal_lines"] = Ledger, ["invoices"] = Ledger,
        ["invoice_lines"] = Ledger, ["invoice_payments"] = Ledger, ["invoice_tax_details"] = Ledger,
        ["credit_notes"] = Ledger, ["credit_note_lines"] = Ledger, ["sales_orders"] = Ledger,
        ["sales_order_lines"] = Ledger,
        ["expenses"] = Expenses, ["expense_payments"] = Expenses, ["exp_recurring_rules"] = Expenses,
        ["roles"] = Security, ["role_permissions"] = Security, ["users"] = Security,
        ["approval_limits"] = Security, ["doc_sequences"] = Security, ["audit_log"] = Security,
        ["app_settings"] = Settings, ["form_drafts"] = Settings, ["backup_log"] = Settings,
        ["eta_config"] = Settings, ["integrity_checks"] = Settings,
        ["production_status_events"] = Settings, ["production_order_approvals"] = Settings,
        ["tech_pack_approvals"] = Settings, ["price_history"] = Settings,
        ["labor_efficiency_targets"] = Settings, ["machine_schedule_entries"] = Settings,
        ["employees"] = Hr, ["payroll_runs"] = Hr, ["employee_stage_rates"] = Hr,
        ["work_centers"] = Excluded, ["work_center_rates"] = Excluded, ["recipe_operations"] = Excluded,
        ["cost_recipes"] = Excluded, ["cost_recipe_lines"] = Excluded, ["cost_materials"] = Excluded,
        ["cost_material_links"] = Excluded, ["cost_snapshots"] = Excluded, ["unit_conversions"] = Excluded,
        ["orders"] = Factory, ["payments_received"] = Factory, ["printing_jobs"] = Factory,
        ["production_entries"] = Factory, ["production_stages"] = Factory,
        ["order_stage_progress"] = Factory, ["order_material_consumption"] = Factory,
        ["raw_materials"] = Factory, ["material_categories"] = Factory,
        ["inventory_transactions"] = Factory, ["inventory_expense_links"] = Factory,
        ["attendance"] = Factory, ["payroll"] = Factory, ["factory_settings"] = Factory,
        ["print_log"] = Factory, ["print_presets"] = Factory, ["change_log"] = Factory,
        ["permissions"] = Factory, ["sessions"] = Factory, ["currency_presets"] = Factory,
        ["schema_migrations"] = Factory, ["order_sequences"] = Other, ["production_logs"] = Other,
        ["order_cost_lines"] = Other, ["production_material_issues"] = Other,
        ["production_material_issue_lines"] = Other, ["production_time_tickets"] = Other
    };

    public static Group Describe(string table)
    {
        if (Explicit.TryGetValue(table, out var known)) return known;

        if (table.StartsWith("hr_", StringComparison.OrdinalIgnoreCase)) return Hr;
        if (table.StartsWith("acc_", StringComparison.OrdinalIgnoreCase)) return Treasury;
        if (table.StartsWith("silk_", StringComparison.OrdinalIgnoreCase)) return Silk;
        if (table.StartsWith("sewing_", StringComparison.OrdinalIgnoreCase)
            || table.StartsWith("style", StringComparison.OrdinalIgnoreCase)) return Sewing;
        if (table.StartsWith("dtf_", StringComparison.OrdinalIgnoreCase)) return Dtf;
        if (table.StartsWith("lc_", StringComparison.OrdinalIgnoreCase)) return Lc;
        if (table.StartsWith("party_", StringComparison.OrdinalIgnoreCase)) return Parties;
        if (table.StartsWith("inv_", StringComparison.OrdinalIgnoreCase)
            || table is "stock_movements" or "fabric_rolls") return Inventory;
        return Other;
    }
}
