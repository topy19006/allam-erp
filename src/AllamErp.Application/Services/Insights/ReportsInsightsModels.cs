namespace AllamErp.Application.Services.Insights;

// ===== بند ١٥٥: لوحة المالك — رقم واحد بمقارنة الشهر اللي فات =====

/// <summary>رقم في لوحة المالك: قيمته الشهر ده، وقيمة الشهر اللي فات، واتجاهه.</summary>
public sealed record OwnerNumber(string Key, string Title, decimal Value, decimal Previous, string Unit = "ج.م",
    bool HigherIsBetter = true)
{
    /// <summary>نص اللي مالوش شهر سابق — بيستخدمه الكارت وتصدير التقرير.</summary>
    public const string NoBaselineLabel = "مفيش شهر سابق للمقارنة";

    /// <summary>
    /// فيه شهر سابق أصلًا نقارن بيه؟ لو الشهر اللي فات مالوش رقم، مفيش نسبة تتقال:
    /// كانت بتتحسب 100% فالنتيجة إن **كل كارت** على لوحة المالك بيقول «▲100.0%» من غير أي مقارنة.
    /// </summary>
    public bool HasBaseline => Previous != 0m;

    public decimal DeltaPct => !HasBaseline
        ? 0m
        : Math.Round((Value - Previous) / Math.Abs(Previous) * 100m, 1, MidpointRounding.AwayFromZero);

    public bool IsUp => Value >= Previous;
    public bool IsFlat => Value == Previous;

    /// <summary>الاتجاه بالنسبة لمعنى الرقم: زيادة المستحق على العملاء مش خبر حلو.</summary>
    public bool IsGood => IsFlat || (IsUp == HigherIsBetter);

    public string DeltaLabel => !HasBaseline
        ? NoBaselineLabel
        : IsFlat
            ? "زي الشهر اللي فات"
            : $"{(IsUp ? "▲" : "▼")} {Math.Abs(DeltaPct):0.0}٪";
}

public sealed record OwnerDashboard(DateOnly Today, string MonthLabel, string PreviousMonthLabel,
    IReadOnlyList<OwnerNumber> Numbers, IReadOnlyList<OwnerOrderRow> LateOrderList,
    IReadOnlyList<OwnerAlertRow> Alerts)
{
    public OwnerNumber? Find(string key) => Numbers.FirstOrDefault(n => n.Key == key);
}

public sealed record OwnerOrderRow(string OrderNumber, string Customer, int Qty, DateOnly DueDate, int DaysLate);

public sealed record OwnerAlertRow(string Kind, string Title, string Detail);

// ===== بند ١٥٦: توقع الكاش ٣٠ يوم =====

public sealed record CashForecastWeek(int WeekNo, DateOnly From, DateOnly To, string Label,
    decimal ReceivablesIn, decimal PayablesOut, decimal PayrollOut, decimal RentOut, decimal TaxesOut,
    IReadOnlyList<string> Notes)
{
    public decimal TotalOut => PayablesOut + PayrollOut + RentOut + TaxesOut;
    public decimal Net => ReceivablesIn - TotalOut;
}

public sealed record CashForecast(DateOnly Today, decimal OpeningBalance, IReadOnlyList<CashForecastWeek> Weeks,
    decimal TotalIn, decimal TotalOut)
{
    public decimal Net => TotalIn - TotalOut;
    public decimal ClosingBalance => OpeningBalance + Net;
}

// ===== بند ١٥٧: أعمار ديون الموردين =====

public sealed record SupplierAgingRow(int SupplierId, string Supplier, string? Phone, decimal Current, decimal DueSoon,
    decimal Late, decimal Older, decimal Total, decimal SuggestedWeekly, int? OldestDays, string Plan,
    // رصيد المورد المخزّن (اللي الأستاذ بيعرفه) ناقص مجموع مستنداته: استلام من غير فاتورة أو
    // فرق سعر أو سداد مش مسجّل على فاتورة. بيتعرض صريح بدل ما يختفي في فرق بين شاشتين.
    decimal Undocumented = 0m);

public sealed record SupplierAgingReport(DateOnly Today, IReadOnlyList<SupplierAgingRow> Rows, decimal Total,
    decimal TotalLate, decimal TotalDueSoon, decimal OpeningOnlyTotal = 0m, decimal UndocumentedTotal = 0m);

// ===== بند ١٥٨: تكلفة القطعة الفعلية لكل أمر =====

public sealed record OrderActualCostRow(string OrderNumber, string Customer, string? Product, int Qty, int DeliveredQty,
    decimal MaterialCost, decimal LabourCost, decimal PrintingCost, decimal WasteCost, decimal ActualTotal,
    // null = مفيش قطعة مسلَّمة نتقسم عليها ⇒ الرقم **مجهول**، مش صفر ومش قسمة على المطلوب.
    decimal? ActualPerPiece, decimal EstimatedPerPiece,
    // null = مفيش إنتاج/تسليم نتقسم عليه (أوامر DTF قبل الإنتاج) ⇒ سعر القطعة مجهول.
    decimal? SalePerPiece, decimal? MarginPct,
    // true = الرقم ده فيه جزء تقديري (خامات من غير سند صرف فعلي أو عمالة مش مسجّلة).
    // التقرير لازم يعلّم الصف، وإلا «فعلي» بيبقى اسم مش حقيقة.
    bool CostIncomplete = false,
    // true = مفيش أي مصدر تكلفة على الأمر (لا صرف خامات ولا أجور ولا هالك ولا طباعة).
    // الرقم ساعتها مش «فعلي» ولا «تقديري» — هو صفر لأن مفيش تكلفة مسجّلة أصلًا.
    bool CostMissing = false)
{
    public string CostBasisNote => CostMissing ? "مفيش تكلفة مسجّلة" : CostIncomplete ? "فيه تقديري" : "فعلي";

    /// <summary>
    /// الفرق بين الفعلي والمقدّر. null لما الفعلي مجهول (مفيش تسليم) أو مفيش تقدير —
    /// مقارنة تنبؤ بتقدير ونسبة واثقة مبنية على ولا حاجة أسوأ من الفراغ.
    /// </summary>
    public decimal? VariancePct => ActualPerPiece is decimal actual && EstimatedPerPiece > 0m
        ? Math.Round((actual - EstimatedPerPiece) / EstimatedPerPiece * 100m, 1, MidpointRounding.AwayFromZero)
        : null;
}

public sealed record OrderActualCostReport(DateOnly From, DateOnly To, IReadOnlyList<OrderActualCostRow> Rows)
{
    public decimal TotalActual => Rows.Sum(r => r.ActualTotal);

    /// <summary>
    /// متوسط تكلفة القطعة = إجمالي التكلفة ÷ **المسلَّم**. مفيش تسليم ⇒ null («—»)،
    /// مش صفر ومش قسمة على الكمية المخططة: القسمة على المطلوب بتجاوب على سؤال تاني
    /// («لو سلّمت كل المطلوب») وبتعرضها كأنها تكلفة فعلية.
    /// </summary>
    public decimal? AvgPerPiece
    {
        get
        {
            var delivered = Rows.Sum(r => r.DeliveredQty);
            return delivered <= 0 ? null : Math.Round(TotalActual / delivered, 2, MidpointRounding.AwayFromZero);
        }
    }
}

// ===== بند ١٥٩: الالتزام بالتسليم في الوقت =====

public sealed record OnTimeMonthRow(string MonthLabel, int Delivered, int OnTime, decimal OnTimePct, decimal AvgDelayDays);

public sealed record OnTimeDepartmentRow(string Department, int Delivered, int OnTime, decimal OnTimePct,
    decimal AvgDelayDays);

public sealed record OnTimeReasonRow(string Reason, int Count, int Days);

public sealed record OnTimeDeliveryReport(DateOnly From, DateOnly To, int Delivered, int OnTime, decimal OnTimePct,
    decimal AvgDelayDays, int WorstDelayDays, IReadOnlyList<OnTimeMonthRow> Months,
    IReadOnlyList<OnTimeDepartmentRow> Departments, IReadOnlyList<OnTimeReasonRow> Reasons);

// ===== بند ١٦٠: استهلاك الخامات لكل أمر =====

public sealed record MaterialUseRow(string ItemName, string Unit, decimal IssuedQty, decimal IssuedValue,
    decimal? EstimatedQty, decimal PrintedM2, decimal? PerM2);

public sealed record OrderMaterialRow(string OrderNumber, string Customer, int Qty, decimal PrintedM2,
    IReadOnlyList<MaterialUseRow> Materials, decimal IssuedValue, decimal ValuePerPiece);

public sealed record MaterialConsumptionReport(DateOnly From, DateOnly To, IReadOnlyList<OrderMaterialRow> Orders,
    IReadOnlyList<MaterialUseRow> Totals)
{
    public decimal TotalValue => Orders.Sum(o => o.IssuedValue);
}

// ===== بند ١٦١: مقارنة الخطط بالتنفيذ =====

/// <summary>
/// صف «الخطط مقابل التنفيذ». الكميات <c>long</c> مش <c>int</c>: تقرير على ١٥٠ ألف أمر
/// بمتوسط آلاف القطع بيعدّي ٢٬١٤٧ مليار قطعة، و<int>Sum<int></int> بيرمي OverflowException
/// ويوقّع التقرير كله (اتشال على قاعدة الـ١٠٠×).
/// </summary>
public sealed record PlanVsActualRow(string Stage, long PlannedQty, long ActualQty, int Orders, decimal AdherencePct);

public sealed record PlanVsActualReport(DateOnly From, DateOnly To, IReadOnlyList<PlanVsActualRow> Rows,
    decimal OverallAdherencePct);

// ===== بند ١٦٢: أداء الأقسام جنب بعض =====

/// <summary>
/// صف «أداء الأقسام». <see cref="MarginPct"/> = <c>null</c> لما النسبة مش معروفة (تكلفة مش مسجّلة أو سعر لسه
/// ما اتحددش) — الشاشة بتعرض «—»، مش ١٠٠٪ ومش ٠٪ (قاعدة <c>MarginMath</c>).
/// </summary>
public sealed record DepartmentScoreRow(string Department, string DepartmentTitle, int Orders, int Qty, decimal CostPerPiece,
    decimal WastePct, decimal EfficiencyPct, int LateOrders, decimal Revenue, decimal? MarginPct);

public sealed record ManagementKpis(decimal Sales, decimal Collections, decimal Stock, decimal Profit);

public sealed record DepartmentsReport(DateOnly From, DateOnly To, IReadOnlyList<DepartmentScoreRow> Rows);

// ===== بند ١٦٣: الأصناف الأكثر ربحًا =====

/// <summary>
/// صنف في تقرير الأكثر ربحًا. <see cref="CostMissing"/> = التكلفة مش مسجّلة خالص (متوسط تكلفة الصنف صفر)،
/// فالربح المعروض = الإيراد بالحرف مش ربح ناقص. الشاشة بتعرض «—» مش صفر.
/// </summary>
public sealed record ProfitableItemRow(string Sku, string Name, decimal Qty, decimal Revenue, decimal Cost, decimal Profit,
    decimal MarginPct, bool SellsWellLowMargin, bool CostMissing = false);

public sealed record ProfitableItemsReport(DateOnly From, DateOnly To, IReadOnlyList<ProfitableItemRow> Rows,
    decimal TotalRevenue, decimal TotalProfit);

// ===== بند ١٦٤: تحليل أسباب فقد المبيعات =====

public sealed record LostSaleRow(string Kind, string Reference, string Party, string Reason, decimal Value, DateOnly Date);

public sealed record LostSalesReport(DateOnly From, DateOnly To, IReadOnlyList<LostSaleRow> Rows,
    IReadOnlyDictionary<string, decimal> ByKind, decimal TotalValue);

// ===== بند ١٦٥: الشراء مقابل الاستهلاك =====

public sealed record PurchaseConsumptionRow(string Sku, string Item, string? Unit, decimal Purchased, decimal Consumed,
    decimal Difference, decimal DifferencePct, decimal Value)
{
    public bool IsLeak => Difference > 0m && Purchased > 0m && DifferencePct > 10m;
}

public sealed record PurchaseConsumptionReport(DateOnly From, DateOnly To, IReadOnlyList<PurchaseConsumptionRow> Rows,
    decimal TotalPurchasedValue, decimal TotalConsumedValue);

// ===== بند ١٦٨: مقارنة سنة بسنة =====

/// <summary>
/// صف مقارنة سنة بسنة. <see cref="NewBaseline"/> = السنة اللي فاتت كانت صفر، فنسبة التغيّر
/// مالهاش معنى رياضي والشاشة بتعرض «جديد» بدل نسبة وهمية (١٠٠٪ من أساس صفر).
/// </summary>
public sealed record YearCompareRow(string Label, decimal ThisYear, decimal LastYear, decimal Diff, decimal DiffPct,
    bool NewBaseline = false);

public sealed record MonthlyTrendPoint(string MonthLabel, decimal ThisYear, decimal LastYear);

public sealed record YearOverYearReport(int Year, int PreviousYear, string MonthName, DateOnly From, DateOnly To,
    IReadOnlyList<YearCompareRow> Rows, IReadOnlyList<MonthlyTrendPoint> Trend, int MissingCostInvoices = 0);

// ===== بند ١٦٩: مؤشرات تشغيل الورشة اليومية =====

public sealed record DailyOpsStageRow(string Stage, int InQty, int OutQty, decimal AvgMinutesPerPiece, int Workers);

public sealed record DailyOpsSnapshot(DateOnly Today, int EnteredPieces, int ExitedPieces, decimal AvgStageMinutes,
    int PresentWorkers, int TotalWorkers, int LateOrders, int OrdersDueToday, decimal TodaySales, decimal TodayCollections,
    IReadOnlyList<DailyOpsStageRow> Stages);
