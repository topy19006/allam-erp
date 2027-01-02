using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed record AccountingReportOption(string Key, string Title) { public override string ToString() => Title; }

public sealed class VatDiffRowItem
{
    public VatDiffRowItem(VatDocumentDifference row)
    {
        DocType = row.DocType;
        Number = row.Number;
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        DocumentVat = MoneyFormat.Amount(row.DocumentVat);
        LedgerVat = MoneyFormat.Amount(row.LedgerVat);
        Difference = MoneyFormat.Amount(row.Difference);
    }

    public string DocType { get; }
    public string Number { get; }
    public string Date { get; }
    public string DocumentVat { get; }
    public string LedgerVat { get; }
    public string Difference { get; }
}

public sealed class MonthlyVatRowItem
{
    public MonthlyVatRowItem(MonthlyVatRow row)
    {
        Month = row.Month.ToString("00", CultureInfo.InvariantCulture);
        Sales = MoneyFormat.Amount(row.Sales);
        Purchases = MoneyFormat.Amount(row.Purchases);
        Declared = MoneyFormat.Amount(row.DeclaredVat);
        Ledger = MoneyFormat.Amount(row.LedgerVat);
        Difference = MoneyFormat.Amount(row.Difference);
    }

    public string Month { get; }
    public string Sales { get; }
    public string Purchases { get; }
    public string Declared { get; }
    public string Ledger { get; }
    public string Difference { get; }
}

public sealed class PriceChangeRowItem
{
    public PriceChangeRowItem(PriceChangeRow row)
    {
        Sku = row.Sku;
        Name = row.Name;
        Kind = row.KindLabel;
        OldValue = MoneyFormat.Amount(row.OldValue);
        NewValue = MoneyFormat.Amount(row.NewValue);
        ChangedByName = row.ChangedByName ?? "—";
        ChangedAt = row.ChangedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
    }

    public string Sku { get; }
    public string Name { get; }
    public string Kind { get; }
    public string OldValue { get; }
    public string NewValue { get; }
    public string ChangedByName { get; }
    public string ChangedAt { get; }
}

public sealed class NumberGapRowItem
{
    public NumberGapRowItem(string docType, int year, NumberGapRow row)
    {
        DocType = docType;
        Year = year.ToString(CultureInfo.InvariantCulture);
        MissingNumber = row.MissingNumber.ToString(CultureInfo.InvariantCulture);
        Reason = row.Reason;
    }

    public string DocType { get; }
    public string Year { get; }
    public string MissingNumber { get; }
    public string Reason { get; }
}

public sealed class FxRowItem
{
    public FxRowItem(DateOnly date, string number, string? description, decimal debit, decimal credit)
    {
        Date = date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Number = number;
        Description = description ?? "—";
        Debit = MoneyFormat.Amount(debit);
        Credit = MoneyFormat.Amount(credit);
        Amount = MoneyFormat.Amount(debit - credit);
    }

    public string Date { get; }
    public string Number { get; }
    public string Description { get; }
    public string Debit { get; }
    public string Credit { get; }
    public string Amount { get; }
}

/// <summary>
/// تقارير دقة المحاسبة: مطابقة ضريبة القيمة المضافة، المراجعة السنوية، فروق العملة،
/// سجل تغيير الأسعار، وفجوات الترقيم (بنود ٢٥ و٤٦ و٤٧ و٥٠).
/// </summary>
public sealed partial class AccountingReportsViewModel : ReportPageViewModel
{
    /// <summary>السطر التوضيحي تحت عنوان الشاشة — الـXAML كان بيبعت Binding على خاصية مش موجودة.</summary>
    public string Subtitle => "تقارير المحاسبة الجاهزة — فروق الضريبة، مراجعة السنة، وفجوات الترقيم.";

    private readonly TaxReconciliationService _tax;
    private readonly PriceChangeService _prices;
    private readonly NumberGapService _gaps;
    private readonly AppDbContext _db;
    private readonly IClock _clock;

    private VatReconciliation? _vat;
    private AnnualTaxReview? _annual;

    public AccountingReportsViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings,
        TaxReconciliationService tax, PriceChangeService prices, NumberGapService gaps)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _db = db;
        _clock = clock;
        _tax = tax;
        _prices = prices;
        _gaps = gaps;

        // «فيه فلتر شغال؟» — الحالة الفاضية كانت مربوطة بـFiltered="True" ثابت، فكانت بتقول
        // «مفيش نتائج للبحث» على نظام مفيهوش ولا فاتورة. الفترة الافتراضية هي «الشهر الحالي»،
        // فأي فترة تانية معناها إن المستخدم غيّر الفلتر بنفسه.
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FromDate) or nameof(ToDate) or nameof(IsMonthPreset)
                or nameof(IsTodayPreset) or nameof(IsWeekPreset) or nameof(IsCustomPreset))
            {
                OnPropertyChanged(nameof(HasFilter));
                OnPropertyChanged(nameof(ClearFilterText));
            }
        };
    }

    /// <summary>فيه فلتر فترة فعّله المستخدم بنفسه؟ (الافتراضي: الشهر الحالي كامل).</summary>
    public bool HasFilter
    {
        get
        {
            if (!IsMonthPreset) return true;
            var today = _clock.Today;
            var monthStart = new DateTime(today.Year, today.Month, 1);
            if (FromDate is { } from && from.Date != monthStart) return true;
            if (ToDate is { } to && to.Date != today.ToDateTime(TimeOnly.MinValue).Date) return true;
            return false;
        }
    }

    /// <summary>نص زرار الحالة الفاضية — فاضي لما مفيش فلتر، فالزرار يختفي.</summary>
    public string ClearFilterText => HasFilter ? "امسح الفلتر" : string.Empty;

    public override string ReportKey => "accounting-integrity";

    public override string ReportTitle => "تقارير المحاسبة";

    public IReadOnlyList<AccountingReportOption> ReportTypes { get; } = new[]
    {
        new AccountingReportOption("vat", "مطابقة ضريبة القيمة المضافة"),
        new AccountingReportOption("annual", "المراجعة الضريبية السنوية"),
        new AccountingReportOption("fx", "فروق العملة"),
        new AccountingReportOption("prices", "أسعار اتغيرت"),
        new AccountingReportOption("gaps", "فجوات الترقيم")
    };

    [ObservableProperty] private AccountingReportOption? selectedReportType;
    [ObservableProperty] private bool isVatReport;
    [ObservableProperty] private bool isAnnualReport;
    [ObservableProperty] private bool isFxReport;
    [ObservableProperty] private bool isPricesReport;
    [ObservableProperty] private bool isGapsReport;
    [ObservableProperty] private string vatOutput = "—";
    [ObservableProperty] private string vatInput = "—";
    [ObservableProperty] private string vatState = string.Empty;
    [ObservableProperty] private string annualState = string.Empty;

    public ObservableCollection<VatDiffRowItem> VatRows { get; } = new();
    public ObservableCollection<MonthlyVatRowItem> AnnualRows { get; } = new();
    public ObservableCollection<FxRowItem> FxRows { get; } = new();
    public ObservableCollection<PriceChangeRowItem> PriceRows { get; } = new();
    public ObservableCollection<NumberGapRowItem> GapRows { get; } = new();

    /// <summary>ملخص الأرقام اللي مش على النظام في تقرير الفجوات — الرقم ده لو أكبر من صفر لازم يبان.</summary>
    [ObservableProperty] private string offSystemNote = string.Empty;
    [ObservableProperty] private bool hasOffSystem;

    // نفس الـDbContext بيستخدمه الحساب كله، فمش مسموح بحسابين في نفس اللحظة.
    private bool _loading;

    partial void OnSelectedReportTypeChanged(AccountingReportOption? value)
    {
        ApplyType(value?.Key ?? "vat");
        if (_applyingType) return;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    private bool _applyingType;

    private void ApplyType(string key)
    {
        IsVatReport = key == "vat";
        IsAnnualReport = key == "annual";
        IsFxReport = key == "fx";
        IsPricesReport = key == "prices";
        IsGapsReport = key == "gaps";
    }

    /// <summary>
    /// «امسح الفلتر» من الحالة الفاضية: بيرجّع الفترة للشهر الحالي ويحمّل تاني،
    /// عشان المستخدم مايفضلش قاعد قدام جدول فاضي ومش عارف السبب.
    /// </summary>
    [RelayCommand]
    private async Task ClearFilterAsync()
    {
        var today = _clock.Today;
        FromDate = new DateTime(today.Year, today.Month, 1);
        ToDate = today.ToDateTime(TimeOnly.MinValue);
        await LoadAsync();
    }

    public override async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            _applyingType = true;
            try
            {
                SelectedReportType ??= ReportTypes[0];
                ApplyType(SelectedReportType.Key);
            }
            finally
            {
                _applyingType = false;
            }

            IsLoading = true;
            switch (SelectedReportType.Key)
            {
                case "vat":
                {
                    _vat = await _tax.ReconcileAsync(From, To);
                    VatRows.Clear();
                    foreach (var row in _vat.Differences) VatRows.Add(new VatDiffRowItem(row));
                    VatOutput = MoneyFormat.Amount(_vat.LedgerOutputVat);
                    VatInput = MoneyFormat.Amount(_vat.LedgerInputVat);
                    VatState = _vat.IsClean
                        ? "الضريبة مطابقة للدفاتر — جاهز للإقرار الشهري"
                        : $"فرق ضريبة المخرجات {MoneyFormat.Amount(_vat.OutputDifference)} — فرق ضريبة المدخلات {MoneyFormat.Amount(_vat.InputDifference)}";
                    break;
                }
                case "annual":
                {
                    _annual = await _tax.AnnualReviewAsync(From.Year);
                    AnnualRows.Clear();
                    foreach (var row in _annual.Months) AnnualRows.Add(new MonthlyVatRowItem(row));
                    AnnualState = _annual.IsClean
                        ? "كل شهور السنة مطابقة بين الإقرار والدفاتر"
                        : $"فيه فروق في {_annual.Months.Count(m => m.Difference != 0m)} شهر";
                    break;
                }
                case "fx":
                {
                    var code = await _db.AccountMappings.AsNoTracking()
                        .Where(m => m.MappingKey == AccountKeys.FxDifference)
                        .Select(m => m.AccountCode).FirstOrDefaultAsync();
                    var accountId = code is null
                        ? (int?)null
                        : await _db.Accounts.AsNoTracking().Where(a => a.Code == code)
                            .Select(a => (int?)a.Id).FirstOrDefaultAsync();

                    FxRows.Clear();
                    if (accountId is not null)
                    {
                        var rows = await (
                            from line in _db.JournalLines.AsNoTracking()
                            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
                            where entry.IsPosted && line.AccountId == accountId
                                  && entry.EntryDate >= From && entry.EntryDate <= To
                            // ترتيب زمني حقيقي — رقم القيد نص، والترتيب عليه بيقلب بعد ٩٩٩٩ قيد.
                            orderby entry.EntryDate, entry.Id
                            select new { entry.EntryDate, entry.EntryNumber, line.Description, line.Debit, line.Credit })
                            .Take(500).ToListAsync();
                        foreach (var row in rows)
                            FxRows.Add(new FxRowItem(row.EntryDate, row.EntryNumber, row.Description, row.Debit, row.Credit));
                    }

                    break;
                }
                case "prices":
                {
                    var rows = await _prices.ChangedAsync(From, To);
                    PriceRows.Clear();
                    foreach (var row in rows) PriceRows.Add(new PriceChangeRowItem(row));
                    break;
                }
                case "gaps":
                {
                    var reports = await _gaps.ReportAllAsync(From.Year);
                    GapRows.Clear();
                    foreach (var report in reports)
                    foreach (var gap in report.Gaps)
                        GapRows.Add(new NumberGapRowItem(report.DocType, report.Year, gap));

                    // الأرقام اللي مش على النظام: النظام ما أصدرهاش، فمش داخلة في المسلسل —
                    // والتقرير بيقولها بدل ما يعدّي عليها ويقول «نضيف».
                    var offSystem = reports.Where(r => r.HasOffSystem).ToList();
                    HasOffSystem = offSystem.Count > 0;
                    OffSystemNote = HasOffSystem
                        ? $"{offSystem.Sum(r => r.OffSystemCount)} مستند برقم مش على النظام " +
                          $"({string.Join(" · ", offSystem.Select(r => $"{r.DocType}: {r.OffSystemCount}"))}) — " +
                          "أمثلة: " + string.Join("، ", offSystem.SelectMany(r => r.OffSystemSamples ?? new List<string>()).Take(8))
                        : string.Empty;
                    break;
                }
            }

            MarkUpdated();
            SetStatus(string.Empty);
        }
        finally
        {
            IsLoading = false;
            _loading = false;
        }
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        switch (SelectedReportType?.Key)
        {
            case "annual":
                return new[]
                {
                    new ExportSection("المراجعة الضريبية السنوية",
                        new[] { new ExportColumn("الشهر", 1f), new ExportColumn("المبيعات", 1.4f, true),
                            new ExportColumn("المشتريات", 1.4f, true), new ExportColumn("ضريبة الإقرار", 1.4f, true),
                            new ExportColumn("ضريبة الدفاتر", 1.4f, true), new ExportColumn("الفرق", 1.2f, true) },
                        AnnualRows.Select(r => (IReadOnlyList<string>)new[]
                        {
                            r.Month, r.Sales, r.Purchases, r.Declared, r.Ledger, r.Difference
                        }).ToList(),
                        new[] { AnnualState })
                };
            case "fx":
                return new[]
                {
                    new ExportSection("فروق العملة",
                        new[] { new ExportColumn("التاريخ", 1f), new ExportColumn("القيد", 1.2f),
                            new ExportColumn("البيان", 2.4f), new ExportColumn("مدين", 1.2f, true),
                            new ExportColumn("دائن", 1.2f, true), new ExportColumn("الصافي", 1.2f, true) },
                        FxRows.Select(r => (IReadOnlyList<string>)new[]
                        {
                            r.Date, r.Number, r.Description, r.Debit, r.Credit, r.Amount
                        }).ToList(), Array.Empty<string>())
                };
            case "prices":
                return new[]
                {
                    new ExportSection("أسعار اتغيرت",
                        new[] { new ExportColumn("الكود", 1f), new ExportColumn("الصنف", 2.2f),
                            new ExportColumn("النوع", 1f), new ExportColumn("قبل", 1.2f, true),
                            new ExportColumn("بعد", 1.2f, true), new ExportColumn("غيّره", 1.4f),
                            new ExportColumn("التاريخ", 1.4f) },
                        PriceRows.Select(r => (IReadOnlyList<string>)new[]
                        {
                            r.Sku, r.Name, r.Kind, r.OldValue, r.NewValue, r.ChangedByName, r.ChangedAt
                        }).ToList(), Array.Empty<string>())
                };
            case "gaps":
                return new[]
                {
                    new ExportSection("فجوات الترقيم",
                        new[] { new ExportColumn("النوع", 1f), new ExportColumn("السنة", 0.8f),
                            new ExportColumn("الرقم الناقص", 1.2f, true), new ExportColumn("السبب", 3f) },
                        GapRows.Select(r => (IReadOnlyList<string>)new[]
                        {
                            r.DocType, r.Year, r.MissingNumber, r.Reason
                        }).ToList(), Array.Empty<string>())
                };
            default:
                return new[]
                {
                    new ExportSection("فروق ضريبة القيمة المضافة",
                        new[] { new ExportColumn("المستند", 1f), new ExportColumn("الرقم", 1.4f),
                            new ExportColumn("التاريخ", 1f), new ExportColumn("ضريبة المستند", 1.4f, true),
                            new ExportColumn("ضريبة القيد", 1.4f, true), new ExportColumn("الفرق", 1.2f, true) },
                        VatRows.Select(r => (IReadOnlyList<string>)new[]
                        {
                            r.DocType, r.Number, r.Date, r.DocumentVat, r.LedgerVat, r.Difference
                        }).ToList(),
                        new[] { VatState, $"ضريبة المخرجات {VatOutput}", $"ضريبة المدخلات {VatInput}" })
                };
        }
    }
}
