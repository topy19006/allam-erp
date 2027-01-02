using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Services;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر كشف حساب العميل في الأمانة.</summary>
public sealed record CustodyStatementRowVm(string Date, string Number, string KindLabel, string Metres,
    string RunningBalance, string Order, string Notes);

/// <summary>سطر سند أمانة.</summary>
public sealed record CustodyVoucherRowVm(string Number, string Date, string KindLabel, string Metres, string Order,
    string Notes);

/// <summary>سطر جرد أمانة: رصيد الدفتر مقابل المعدود والفرق.</summary>
public sealed partial class CustodyCountLineVm : ObservableObject
{
    public CustodyCountLineVm(int custodyId, string customer, string fabric, decimal systemMetres, decimal countedMetres)
    {
        CustodyId = custodyId;
        Customer = customer;
        Fabric = fabric;
        SystemMetresValue = systemMetres;
        SystemMetres = systemMetres.ToString("N2", CultureInfo.InvariantCulture);
        CountedMetres = countedMetres.ToString("0.###", CultureInfo.InvariantCulture);
    }

    public int CustodyId { get; }
    public string Customer { get; }
    public string Fabric { get; }
    public decimal SystemMetresValue { get; }
    public string SystemMetres { get; }

    [ObservableProperty] private string countedMetres;

    public bool TryReadCounted(out decimal value)
    {
        value = 0m;
        return !string.IsNullOrWhiteSpace(CountedMetres)
               && AllamErp.Shared.ArabicInput.TryNumber(CountedMetres, out value) && value >= 0m;
    }

    public string VarianceLabel
    {
        get
        {
            if (!TryReadCounted(out var counted)) return "—";
            var variance = counted - SystemMetresValue;
            if (variance == 0m) return "مطابق";
            return (variance > 0m ? "زيادة " : "عجز ") +
                   ArFormat.Number(Math.Abs(variance), "N2") + " م";
        }
    }

    public string VarianceKind
    {
        get
        {
            if (!TryReadCounted(out var counted)) return "none";
            var variance = counted - SystemMetresValue;
            return variance == 0m ? "ok" : variance > 0m ? "surplus" : "deficit";
        }
    }

    partial void OnCountedMetresChanged(string value)
    {
        OnPropertyChanged(nameof(VarianceLabel));
        OnPropertyChanged(nameof(VarianceKind));
    }
}

/// <summary>
/// شاشة «أمانة القماش»: سندات العميل وكشف حسابه وحركته، وسند التسليم، وورقة جرد الأمانة
/// اللي بتتقارن بالسندات والفرق بيتنسب للعميل زيادة أو عجز.
/// </summary>
public sealed partial class CustomerFabricCustodyViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCountCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly CustomerCustodyService _custody;
    private readonly IAppDbContext _db;
    private readonly DocumentShareService _share;

    public CustomerFabricCustodyViewModel(CustomerCustodyService custody, IAppDbContext db, DocumentShareService share)
    {
        _custody = custody;
        _db = db;
        _share = share;
    }

    public ObservableCollection<CustodyPickOption> Customers { get; } = new();
    public ObservableCollection<CustodyPickOption> Custodies { get; } = new();
    public ObservableCollection<CustodyPickOption> Orders { get; } = new();
    public ObservableCollection<CustodyStatementRowVm> Statement { get; } = new();
    public ObservableCollection<CustodyVoucherRowVm> Vouchers { get; } = new();
    public ObservableCollection<CustodyCountLineVm> CountLines { get; } = new();

    [ObservableProperty] private CustodyPickOption? selectedCustomer;
    [ObservableProperty] private CustodyPickOption? selectedCustody;
    [ObservableProperty] private CustodyPickOption? selectedOrder;

    private readonly List<CustodyStatementRowVm> _allStatement = new();
    private readonly List<CustodyVoucherRowVm> _allVouchers = new();

    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearch => !string.IsNullOrWhiteSpace(SearchText);

    // حالة الفاضي بتفرّق بين «مفيش حركة» و«البحث مالقاش حاجة».
    public string StatementEmptyTitle => HasSearch ? "مفيش نتائج للبحث" : "مفيش حركة أمانة على العميل ده";
    public string StatementEmptyHint => HasSearch
        ? "جرّب رقم سند أو نوع حركة تاني، أو امسح البحث."
        : "سجّل استلام قماش من العميل أو صرف للتشغيل أو تسليم من الفورم تحت، والحركة هتظهر هنا بالرصيد بعدها.";

    public string VouchersEmptyTitle => HasSearch ? "مفيش نتائج للبحث" : "مفيش سندات أمانة للعميل ده";
    public string VouchersEmptyHint => HasSearch
        ? "جرّب رقم سند أو نوع تاني، أو امسح البحث."
        : "كل استلام أو صرف أو تسليم بيتسجل كسند هنا — ابدأ من «سند جديد» تحت.";

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
        OnPropertyChanged(nameof(HasSearch));
        OnPropertyChanged(nameof(StatementEmptyTitle));
        OnPropertyChanged(nameof(StatementEmptyHint));
        OnPropertyChanged(nameof(VouchersEmptyTitle));
        OnPropertyChanged(nameof(VouchersEmptyHint));
    }

    /// <summary>بحث محلي في كشف الحساب وسندات العميل بالرقم أو النوع — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();

        Statement.Clear();
        foreach (var row in _allStatement)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.KindLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Order.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase))
                Statement.Add(row);
        }

        Vouchers.Clear();
        foreach (var row in _allVouchers)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.KindLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase))
                Vouchers.Add(row);
        }
    }

    [ObservableProperty] private string balance = "0";
    [ObservableProperty] private string metresIn = "0";
    [ObservableProperty] private string metresOut = "0";
    [ObservableProperty] private string statementTotal = string.Empty;
    [ObservableProperty] private string vouchersTotal = string.Empty;

    [ObservableProperty] private string fabricDesc = string.Empty;
    [ObservableProperty] private string rollWidth = "160";
    [ObservableProperty] private string rollCount = "0";
    [ObservableProperty] private string receiveMetres = "0";
    [ObservableProperty] private string issueMetres = "0";
    [ObservableProperty] private string deliverMetres = "0";

    [ObservableProperty] private string? countSessionLabel;
    [ObservableProperty] private bool hasCountSession;
    /// <summary>الورقة مسودة = المعدود يتعدل ويتحفظ؛ معتمدة = قفل.</summary>
    [ObservableProperty] private bool isCountDraft;

    public bool IsCountReadOnly => !IsCountDraft;

    partial void OnIsCountDraftChanged(bool value) => OnPropertyChanged(nameof(IsCountReadOnly));
    [ObservableProperty] private string countVarianceLabel = string.Empty;
    [ObservableProperty] private string? exportMessage;
    [ObservableProperty] private bool hasExportMessage;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    private int? _draftSessionId;

    /// <summary>
    /// قفل تحميل واحد: اختيار العميل بيعمل تحميل، والتحميل نفسه بيعيّن العميل —
    /// من غير القفل ده كان بيطلع تحميلين متزامنين على نفس الـDbContext ويرمي استثناء
    /// (وده اللي كان بيطلّع بانر خطأ عند فتح الشاشة).
    /// </summary>
    private readonly SemaphoreSlim _loadGate = new(1, 1);

    /// <summary>منع إعادة التحميل من معالج تغيير العميل وإحنا جوه تحميل.</summary>
    private bool _suppressReload;

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        // مهلة للقفل: لو تحميل سابق اتعلّق (قاعدة مقفولة مثلاً) الشاشة ماتقفلش للأبد.
        if (!await _loadGate.WaitAsync(TimeSpan.FromSeconds(30))) return;
        _suppressReload = true;
        try
        {
            await LoadCoreAsync();
        }
        finally
        {
            _suppressReload = false;
            _loadGate.Release();
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private async Task LoadCoreAsync()
    {
        var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
            .OrderBy(c => c.Name).Take(300)
            .Select(c => new { c.Id, c.Name, c.Code })
            .ToListAsync();

        var previous = SelectedCustomer?.Id;
        Customers.Clear();
        foreach (var customer in customers)
        {
            Customers.Add(new CustodyPickOption(customer.Id, customer.Code + " — " + customer.Name));
        }

        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == previous) ?? Customers.FirstOrDefault();
        await LoadCustomerAsync();
        await LoadCountAsync();
    }

    partial void OnSelectedCustomerChanged(CustodyPickOption? value)
    {
        if (value is null || _suppressReload) return;
        AllamErp.Wpf.Services.UiTask.Fire(() => ReloadCustomerAsync(), "CustomerFabricCustodyView");
    }

    /// <summary>تحميل عميل جديد من اختيار المستخدم — بنفس القفل عشان مايتزاحمش مع تحميل شغال.</summary>
    private async Task ReloadCustomerAsync()
    {
        if (!await _loadGate.WaitAsync(0)) return;      // فيه تحميل شغال — مش هنبدأ واحد تاني
        try
        {
            await LoadCustomerAsync();
            await LoadCountAsync();
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task LoadCustomerAsync()
    {
        Statement.Clear();
        Vouchers.Clear();
        _allStatement.Clear();
        _allVouchers.Clear();
        Custodies.Clear();
        Orders.Clear();

        if (SelectedCustomer is null)
        {
            Balance = MetresIn = MetresOut = "0";
            StatementTotal = VouchersTotal = string.Empty;
            return;
        }

        var customerId = SelectedCustomer.Id;

        foreach (var row in await _custody.StatementAsync(customerId))
        {
            _allStatement.Add(new CustodyStatementRowVm(
                row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), row.Number, row.KindLabel,
                row.Metres.ToString("N2", CultureInfo.InvariantCulture),
                row.RunningBalance.ToString("N2", CultureInfo.InvariantCulture),
                row.OrderNumber ?? "—", row.Notes ?? "—"));
        }

        foreach (var voucher in await _custody.VouchersAsync(customerId))
        {
            _allVouchers.Add(new CustodyVoucherRowVm(voucher.VoucherNumber,
                voucher.VoucherDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                CustodyVoucherKind.Label(voucher.Kind),
                voucher.Metres.ToString("N2", CultureInfo.InvariantCulture),
                voucher.ProductionOrderId?.ToString(CultureInfo.InvariantCulture) ?? "—",
                voucher.Notes ?? "—"));
        }

        ApplyFilter();

        var records = await _custody.TableAsync(customerId: customerId);
        foreach (var record in records)
        {
            Custodies.Add(new CustodyPickOption(record.CustodyId,
                $"{record.FabricDesc} · {record.RollWidthCm:0.#} سم · رصيد {ArFormat.Number((record.Balance), "N2")} م"));
        }

        var previousCustody = SelectedCustody?.Id;
        SelectedCustody = Custodies.FirstOrDefault(c => c.Id == previousCustody) ?? Custodies.FirstOrDefault();

        var totals = await _custody.TotalsAsync(customerId: customerId);
        Balance = totals.Balance.ToString("N2", CultureInfo.InvariantCulture);
        MetresIn = totals.MetresIn.ToString("N2", CultureInfo.InvariantCulture);
        MetresOut = totals.MetresOut.ToString("N2", CultureInfo.InvariantCulture);
        StatementTotal = $"آخر رصيد: {ArFormat.Number((totals.Balance), "N2")} م · {(_allStatement.Count).ToString("N0", CultureInfo.InvariantCulture)} حركة";
        VouchersTotal = $"{(_allVouchers.Count).ToString("N0", CultureInfo.InvariantCulture)} سند · مصروف {ArFormat.Number((totals.MetresOut), "N2")} م · رصيد {ArFormat.Number((totals.Balance), "N2")} م";

        Orders.Add(new CustodyPickOption(0, "بدون أمر مرتبط"));
        foreach (var order in await _custody.RunningOrdersAsync(customerId))
        {
            Orders.Add(new CustodyPickOption(order.OrderId, order.OrderNumber + " — " + order.OrderKind));
        }

        SelectedOrder = Orders.FirstOrDefault();
    }

    private async Task LoadCountAsync()
    {
        CountLines.Clear();
        _draftSessionId = null;
        HasCountSession = false;
        IsCountDraft = false;
        CountSessionLabel = null;
        CountVarianceLabel = string.Empty;

        var counts = await _custody.CountsAsync();
        var session = counts.FirstOrDefault();
        if (session is null) return;

        HasCountSession = true;
        IsCountDraft = session.Status != "approved";
        _draftSessionId = session.Status == "approved" ? null : session.Id;
        CountSessionLabel = $"ورقة {session.SessionNumber} · {session.CountDate:dd/MM/yyyy} · " +
                            (session.Status == "approved" ? "معتمدة" : "مسودة");

        var custodyIds = session.Lines.Select(l => l.CustodyId).ToList();
        var records = await _db.CustomerCustodies.AsNoTracking().Where(c => custodyIds.Contains(c.Id))
            .Select(c => new { c.Id, c.CustomerId, c.FabricDesc })
            .ToListAsync();
        var customerIds = records.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToListAsync();

        foreach (var line in session.Lines)
        {
            var record = records.FirstOrDefault(r => r.Id == line.CustodyId);
            var customer = customers.FirstOrDefault(c => c.Id == record?.CustomerId);
            CountLines.Add(new CustodyCountLineVm(line.CustodyId, customer?.Name ?? "عميل محذوف",
                record?.FabricDesc ?? "—", line.SystemMetres, line.CountedMetres));
        }

        CountVarianceLabel = session.Status == "approved"
            ? "الفرق اتنسب للعميل كسند زيادة أو عجز، والرصيد بقى مطابق للمعدود."
            : "عدّل المعدود واحفظ، وبعدها اعتمد عشان الفرق يتنسب للعميل.";
    }

    [RelayCommand]
    private async Task ReceiveAsync()
    {
        HasMessage = false;
        if (SelectedCustomer is null)
        {
            Message = "اختار العميل الأول.";
            HasMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(FabricDesc))
        {
            Message = "اكتب وصف القماش.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(ReceiveMetres, out var metres) || metres <= 0m)
        {
            Message = "عدد الأمتار لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        // عرض الرول وعدد الرولات: النتيجة كانت مترمية (‎_ =)، فنص غلط كان بيتحفظ صفر من غير ما حد يعرف.
        if (!AllamErp.Shared.ArabicInput.TryNumber(RollWidth, out var width))
        {
            Message = "عرض الرول مش رقم صحيح.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryInt(RollCount, out var rolls))
        {
            Message = "عدد الرولات مش رقم صحيح.";
            HasMessage = true;
            return;
        }

        var result = await _custody.ReceiveAsync(new ReceiveCustodyRequest(SelectedCustomer.Id, FabricDesc, width,
            rolls, metres, DateOnly.FromDateTime(DateTime.Today), await SublimationWarehouseIdAsync(),
            SelectedOrder is { Id: > 0 } ? SelectedOrder.Id : null, null));

        Message = result.IsSuccess
            ? $"اتسجل استلام {ArFormat.Number((metres), "N2")} م — رصيد العميل بقى {ArFormat.Number((result.Value.Balance), "N2")} م."
            : result.Error.Message;
        HasMessage = true;
        if (result.IsSuccess)
        {
            FabricDesc = string.Empty;
            ReceiveMetres = "0";
        }

        await LoadCustomerAsync();
    }

    [RelayCommand]
    private async Task IssueAsync()
    {
        HasMessage = false;
        if (SelectedCustody is null)
        {
            Message = "اختار سجل أمانة من القائمة.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(IssueMetres, out var metres) || metres <= 0m)
        {
            Message = "عدد الأمتار المصروفة لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var result = await _custody.IssueAsync(new IssueCustodyRequest(SelectedCustody.Id, metres,
            DateOnly.FromDateTime(DateTime.Today), SelectedOrder is { Id: > 0 } ? SelectedOrder.Id : null, null));

        Message = result.IsSuccess
            ? $"اتصرف {ArFormat.Number((metres), "N2")} م بسند {result.Value.VoucherNumber}."
            : result.Error.Message;
        HasMessage = true;
        if (result.IsSuccess) IssueMetres = "0";
        await LoadCustomerAsync();
    }

    [RelayCommand]
    private async Task DeliverAsync()
    {
        HasMessage = false;
        if (SelectedCustody is null)
        {
            Message = "اختار سجل أمانة من القائمة.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(DeliverMetres, out var metres) || metres <= 0m)
        {
            Message = "عدد الأمتار المسلَّمة لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var result = await _custody.DeliverAsync(SelectedCustody.Id, metres, DateOnly.FromDateTime(DateTime.Today));
        Message = result.IsSuccess
            ? $"اتعمل سند تسليم {result.Value.VoucherNumber} بـ{ArFormat.Number((metres), "N2")} م ورجع للعميل."
            : result.Error.Message;
        HasMessage = true;
        if (result.IsSuccess) DeliverMetres = "0";
        await LoadCustomerAsync();
    }

    [RelayCommand]
    private async Task StartCountAsync()
    {
        HasMessage = false;
        var session = await _custody.StartCountAsync(SelectedCustomer?.Id, DateOnly.FromDateTime(DateTime.Today));
        Message = session.IsSuccess
            ? $"اتعملت ورقة جرد {session.Value.SessionNumber} بـ{(session.Value.Lines.Count).ToString("N0", CultureInfo.InvariantCulture)} سطر."
            : session.Error.Message;
        HasMessage = true;
        await LoadCountAsync();
    }

    [RelayCommand]
    private async Task SaveCountAsync()
    {
        HasMessage = false;
        if (_draftSessionId is not int sessionId)
        {
            Message = "مفيش ورقة جرد مسودة — اعمل «جرد أمانة» الأول.";
            HasMessage = true;
            return;
        }

        var lines = new List<(int CustodyId, decimal CountedMetres)>();
        foreach (var line in CountLines)
        {
            if (!line.TryReadCounted(out var counted))
            {
                Message = $"المعدود في سطر {line.Fabric} مش رقم صحيح.";
                HasMessage = true;
                return;
            }

            lines.Add((line.CustodyId, counted));
        }

        var saved = await _custody.SaveCountAsync(sessionId, lines);
        Message = saved.IsSuccess ? "اتحفظ المعدود — راجع الفرق وبعدها اعتمد الورقة." : saved.Error.Message;
        HasMessage = true;
        await LoadCountAsync();
    }

    [RelayCommand]
    private async Task ApproveCountAsync()
    {
        HasMessage = false;
        if (_draftSessionId is not int sessionId)
        {
            Message = "مفيش ورقة جرد مسودة تعتمدها.";
            HasMessage = true;
            return;
        }

        var approved = await _custody.ApproveCountAsync(sessionId);
        Message = approved.IsSuccess
            ? $"اتعتمدت ورقة {approved.Value.SessionNumber} — الفرق اتنسب للعميل كسند، والرصيد بقى مطابق للمعدود."
            : approved.Error.Message;
        HasMessage = true;
        await LoadCustomerAsync();
        await LoadCountAsync();
    }

    /// <summary>أعمدة كشف الحساب — نفس اللي على الشاشة، وبتستخدم في PDF وExcel.</summary>
    private static readonly ExportColumn[] StatementColumns =
    {
        new("التاريخ", 1f),
        new("السند", 1.3f),
        new("النوع", 1.2f),
        new("أمتار", 0.8f, true),
        new("الرصيد بعده", 1f, true),
        new("الأمر", 1.1f),
        new("ملاحظات", 1.6f)
    };

    private ExportSection? BuildStatementSection()
    {
        if (SelectedCustomer is null || Statement.Count == 0) return null;

        var rows = Statement.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Date, row.Number, row.KindLabel, row.Metres, row.RunningBalance, row.Order, row.Notes
        }).ToList();

        var summary = new[]
        {
            $"العميل: {SelectedCustomer.Label}",
            $"سلّم: {MetresIn} م · اتصرف/اتسلّم: {MetresOut} م · الرصيد: {Balance} م",
            "باين في المخزن، وبيتجرد لوحده، ومش في قيمة المخزن"
        };

        return new ExportSection("كشف حساب أمانة القماش", StatementColumns, rows, summary);
    }

    /// <summary>كشف الحساب PDF بترويسة الشركة — بيتحفظ في مجلد الطباعة وبيتفتح.</summary>
    [RelayCommand]
    private async Task ExportPdfAsync()
    {
        HasExportMessage = false;
        var section = BuildStatementSection();
        if (section is null)
        {
            ExportMessage = "مفيش حركات على العميل ده تتصدّر.";
            HasExportMessage = true;
            return;
        }

        var path = await _share.ExportPdfAsync("كشف حساب أمانة القماش",
            $"{SelectedCustomer!.Label} · {DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}",
            new[] { section }, false, DocumentShareService.PrintPathFor("أمانة-قماش"));

        ExportMessage = $"كشف الحساب اتحفظ PDF: {path}";
        HasExportMessage = true;
        DocumentShareService.Open(path);
    }

    /// <summary>نفس الكشف Excel — نفس الأعمدة ونفس الإجماليات.</summary>
    [RelayCommand]
    private void ExportExcel()
    {
        HasExportMessage = false;
        var section = BuildStatementSection();
        if (section is null)
        {
            ExportMessage = "مفيش حركات على العميل ده تتصدّر.";
            HasExportMessage = true;
            return;
        }

        var result = AllamErp.Wpf.Services.ScreenExporter.ExportAll("كشف حساب أمانة القماش", section.Columns, section.Rows,
            section.Summary);
        ExportMessage = (result.All(r => r.Ok) ? "اتحفظت 3 ملفات: Excel و PDF و Word" : result.First(r => !r.Ok).Message);
        HasExportMessage = true;
        if (result.All(r => r.Ok) && result[0].Path is not null) DocumentShareService.Open(result[0].Path);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Warehouses");

    private async Task<int?> SublimationWarehouseIdAsync()
    {
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
            .Select(w => new { w.Id, w.Kind })
            .ToListAsync();
        return warehouses.FirstOrDefault(w =>
            InventoryQueryService.DepartmentOf(w.Kind) == InventoryQueryService.SubDepartment)?.Id;
    }
}
