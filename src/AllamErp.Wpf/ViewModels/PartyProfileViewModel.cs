using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels;

public sealed record PartyCategoryOption(string Key, string Label) { public override string ToString() => Label; }

public sealed class PartyContactItem
{
    public PartyContactItem(PartyContactRow row)
    {
        Id = row.Id;
        Name = row.Name;
        Role = row.Role ?? "—";
        Phone = row.Phone ?? "—";
        Email = row.Email ?? "—";
        IsPrimaryLabel = row.IsPrimary ? "أساسي" : "—";
    }

    public int Id { get; }
    public string Name { get; }
    public string Role { get; }
    public string Phone { get; }
    public string Email { get; }
    public string IsPrimaryLabel { get; }
}

public sealed class PartyFollowUpItem
{
    public PartyFollowUpItem(PartyFollowUpRow row)
    {
        ContactLabel = row.ContactDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        NextLabel = row.NextDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
        Channel = row.Channel switch { "call" => "تليفون", "visit" => "زيارة", "whatsapp" => "واتساب", _ => row.Channel };
        Result = row.Result ?? "—";
        Notes = row.Notes ?? "—";
    }

    public string ContactLabel { get; }
    public string NextLabel { get; }
    public string Channel { get; }
    public string Result { get; }
    public string Notes { get; }
}

public sealed class PartyDocumentItem
{
    public PartyDocumentItem(PartyDocumentRow row)
    {
        DateLabel = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Document = row.Document;
        Kind = row.Kind;
        AmountLabel = MoneyFormat.Amount(row.Amount);
        Status = row.Status;
    }

    public string DateLabel { get; }
    public string Document { get; }
    public string Kind { get; }
    public string AmountLabel { get; }
    public string Status { get; }
}

public sealed class SupplierItemItem
{
    public SupplierItemItem(SupplierItemRow row)
    {
        ItemId = row.ItemId;
        ItemName = row.ItemName;
        LeadTimeLabel = row.LeadTimeDays?.ToString(CultureInfo.InvariantCulture) ?? "—";
        PriceLabel = row.LastPrice?.ToString("N2", CultureInfo.InvariantCulture) ?? "—";
        Terms = row.PaymentTermsText ?? "—";
        PreferredLabel = row.IsPreferred ? "مفضل" : "—";
    }

    public int ItemId { get; }
    public string ItemName { get; }
    public string LeadTimeLabel { get; }
    public string PriceLabel { get; }
    public string Terms { get; }
    public string PreferredLabel { get; }
}

/// <summary>
/// ملف الطرف الكامل: البيانات والرصيد وحد الائتمان والتصنيف وشروط الدفع وبيانات التسليم،
/// مع جهات الاتصال وسجل المتابعة والمستندات وبيانات توريد المورد.
/// </summary>
public sealed partial class PartyProfileViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveSettingsCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly PartiesQueryService _parties;
    private readonly IAppDbContext _db;

    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private PartyPick? selectedParty;
    [ObservableProperty] private string name = "—";
    [ObservableProperty] private string code = "—";
    [ObservableProperty] private string phone = "—";
    [ObservableProperty] private string address = "—";
    [ObservableProperty] private string balanceLabel = "0.00";
    [ObservableProperty] private string creditLabel = "—";
    [ObservableProperty] private string category = "factory";

    /// <summary>التصنيف بيتعرض عربي — المفتاح الإنجليزي هو اللي بيتحفظ.</summary>
    [ObservableProperty] private PartyCategoryOption? selectedCategory;

    partial void OnSelectedCategoryChanged(PartyCategoryOption? value)
    {
        if (value is not null)
            Category = value.Key;
    }
    [ObservableProperty] private string creditLimit = "0";
    [ObservableProperty] private string creditWarningPct = "80";
    [ObservableProperty] private string paymentTerms = string.Empty;
    [ObservableProperty] private string deliveryAddress = string.Empty;
    [ObservableProperty] private string deliveryContactName = string.Empty;
    [ObservableProperty] private string deliveryContactPhone = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string agingLabel = "—";
    [ObservableProperty] private string followUpSummary = "—";
    [ObservableProperty] private string message = string.Empty;
    // بند ١٥٢: ٣ مؤشرات فوق ملف الطرف
    [ObservableProperty] private string kpiTotalLabel = "0.00";
    [ObservableProperty] private string kpiTotalHint = "إجمالي المبيعات";
    [ObservableProperty] private string kpiLastPaymentLabel = "—";
    [ObservableProperty] private string kpiLastPaymentHint = "مفيش دفعات";
    [ObservableProperty] private string kpiDelayLabel = "—";
    [ObservableProperty] private string kpiDelayHint = "مفيش متأخرات";
    // بند ١٥٦: تحذير حد الائتمان
    [ObservableProperty] private bool isCreditWarning;
    [ObservableProperty] private bool isCreditOver;
    [ObservableProperty] private string creditWarningLabel = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";

    [ObservableProperty] private string contactName = string.Empty;
    [ObservableProperty] private string contactRole = string.Empty;
    [ObservableProperty] private string contactPhone = string.Empty;
    [ObservableProperty] private bool contactIsPrimary;

    [ObservableProperty] private string followResult = string.Empty;
    [ObservableProperty] private string followNotes = string.Empty;
    [ObservableProperty] private string followNext = string.Empty;

    [ObservableProperty] private SilkPickOption? supplyItem;
    [ObservableProperty] private string supplyLeadTime = string.Empty;
    [ObservableProperty] private string supplyPrice = string.Empty;

    public PartyProfileViewModel(PartiesQueryService parties, IAppDbContext db)
    {
        _parties = parties;
        _db = db;
        FollowNext = DateOnly.FromDateTime(DateTime.Today).AddDays(7).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<PartyPick> Parties { get; } = new();
    public ObservableCollection<PartyContactItem> Contacts { get; } = new();
    public ObservableCollection<PartyFollowUpItem> FollowUps { get; } = new();
    public ObservableCollection<PartyDocumentItem> Documents { get; } = new();
    public ObservableCollection<SupplierItemItem> SuppliedItems { get; } = new();
    /// <summary>بند ١٥١: آخر ٥ حركات جنب البيانات.</summary>
    public ObservableCollection<PartyDocumentItem> LastMovements { get; } = new();
    public ObservableCollection<SilkPickOption> Items { get; } = new();
    public ObservableCollection<PartyCategoryOption> Categories { get; } = new()
    {
        new("factory", "مصنع"),
        new("brand", "براند"),
        new("merchant", "تاجر"),
        new("individual", "فرد"),
    };

    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);
    private bool _loading;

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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            await LoadCoreAsync();
        }
        finally
        {
            _loading = false;
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task LoadCoreAsync()
    {
        Parties.Clear();
        if (Kind == "supplier")
        {
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted).OrderBy(s => s.Name)
                         .Take(300).Select(s => new { s.Id, s.Name }).ToListAsync())
                Parties.Add(new PartyPick(supplier.Id, supplier.Name));
        }
        else
        {
            foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                         .Take(300).Select(c => new { c.Id, c.Name }).ToListAsync())
                Parties.Add(new PartyPick(customer.Id, customer.Name));
        }

        Items.Clear();
        foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Name).Take(400)
                     .Select(i => new { i.Id, i.Name, i.Sku }).ToListAsync())
            Items.Add(new SilkPickOption(item.Id, $"{item.Sku} — {item.Name}"));

        SelectedParty = Parties.FirstOrDefault();
        await RefreshAsync();
    }

    /// <summary>بند ١٥٢: إجمالي المبيعات/المشتريات، آخر دفعة، ومتوسط أيام التأخير.</summary>
    private async Task LoadKpisAsync(PartyProfile profile)
    {
        var partyId = profile.Id;
        var today = DateTime.Today;
        decimal total = 0m;
        var lateSum = 0;
        var lateCount = 0;

        if (Kind == "supplier")
        {
            var bills = await _db.SupplierBills.AsNoTracking().Where(b => b.SupplierId == partyId)
                .Select(b => new { b.Total, b.PaidAmount, b.DueDate, b.BillDate, b.BaseTotal, b.FxRate }).ToListAsync();
            total = bills.Sum(b => AllamErp.Domain.Calculators.MoneySums.BaseOf(b.BaseTotal, b.Total, b.FxRate));
            foreach (var bill in bills.Where(b => b.Total - b.PaidAmount > 0m))
            {
                var due = bill.DueDate ?? bill.BillDate;
                var late = DateOnly.FromDateTime(today).DayNumber - due.DayNumber;
                if (late <= 0) continue;
                lateSum += late;
                lateCount++;
            }

            KpiTotalHint = "إجمالي المشتريات";
        }
        else
        {
            var invoices = await _db.Invoices.AsNoTracking().Where(i => i.CustomerId == partyId && i.Status != "cancelled")
                .Select(i => new { i.Total, i.PaidAmount, i.DueDate, i.InvoiceDate, i.BaseTotal, i.FxRate }).ToListAsync();
            total = invoices.Sum(i => AllamErp.Domain.Calculators.MoneySums.BaseOf(i.BaseTotal, i.Total, i.FxRate));
            foreach (var invoice in invoices.Where(i => i.Total - i.PaidAmount > 0m))
            {
                var due = invoice.DueDate ?? invoice.InvoiceDate;
                var late = DateOnly.FromDateTime(today).DayNumber - due.DayNumber;
                if (late <= 0) continue;
                lateSum += late;
                lateCount++;
            }

            KpiTotalHint = "إجمالي المبيعات";
        }

        KpiTotalLabel = MoneyFormat.Amount(total);
        KpiLastPaymentHint = "مفيش دفعات";
        KpiLastPaymentLabel = "—";
        var lastVoucher = await _db.Vouchers.AsNoTracking()
            .Where(x => x.PartyType == Kind && x.PartyId == partyId)
            .OrderByDescending(x => x.VoucherDate).ThenByDescending(x => x.Id)
            .Select(x => new { x.VoucherDate, x.Amount }).FirstOrDefaultAsync();
        if (lastVoucher is not null)
        {
            KpiLastPaymentLabel = lastVoucher.Amount.ToString("N2", CultureInfo.InvariantCulture);
            KpiLastPaymentHint = "آخر دفعة " + lastVoucher.VoucherDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        }

        KpiDelayLabel = lateCount == 0 ? "—" : (lateSum / (double)lateCount).ToString("0.0", CultureInfo.InvariantCulture) + " يوم";
        KpiDelayHint = lateCount == 0 ? "مفيش متأخرات" : $"{lateCount} مستند متأخر";

        // بند ١٥٦: لما الرصيد يقرب من حد الائتمان أو يعديه
        var limit = profile.CreditLimit;
        var used = profile.Balance;
        var threshold = profile.CreditWarningPct <= 0m ? 80m : profile.CreditWarningPct;
        if (limit <= 0m)
        {
            IsCreditWarning = false;
            IsCreditOver = false;
            CreditWarningLabel = "مفيش حد ائتمان متسجل — الرصيد مفتوح";
        }
        else
        {
            var remaining = limit - used;
            IsCreditOver = used > limit;
            IsCreditWarning = !IsCreditOver && used >= limit * threshold / 100m;
            CreditWarningLabel = IsCreditOver
                ? $"تعدّى حد الائتمان بـ {ArFormat.Number((Math.Abs(remaining)), "N2")} ج.م — الحد {ArFormat.Number((limit), "N2")} والمستخدم {ArFormat.Number((used), "N2")}"
                : $"المتبقي من حد الائتمان {ArFormat.Number((remaining), "N2")} ج.م من أصل {ArFormat.Number((limit), "N2")}";
        }
    }

    [RelayCommand]
    private async Task SwitchKindAsync(string value)
    {
        Kind = value;
        await LoadAsync();
    }

    partial void OnSelectedPartyChanged(PartyPick? value)
    {
        if (!_loading) _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        await _gate.WaitAsync();
        try
        {
            await RefreshAsyncCoreAsync();
        }
        finally
        {
            _gate.Release();
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task RefreshAsyncCoreAsync()
    {
        Contacts.Clear();
        FollowUps.Clear();
        Documents.Clear();
        SuppliedItems.Clear();
        if (SelectedParty is null) return;

        var profile = await _parties.ProfileAsync(Kind, SelectedParty.Id);
        if (profile is null) return;

        Name = profile.Name;
        Code = profile.Code;
        Phone = profile.Phone ?? "—";
        Address = profile.Address ?? "—";
        BalanceLabel = MoneyFormat.Amount(profile.Balance);
        CreditLabel = profile.CreditLimit <= 0m
            ? "مفتوح"
            : $"{profile.CreditStatus} · الحد {MoneyFormat.Amount(profile.CreditLimit)} · تنبيه عند {ArFormat.Percent(profile.CreditWarningPct, "N0")}";
        Category = profile.Category;
        SelectedCategory = Categories.FirstOrDefault(o => o.Key == profile.Category) ?? Categories[0];
        // حقول التحرير بتتعرض بأقل عدد خانات: العمود decimal(18,4) في القاعدة بيرجّع
        // «0.0000» و«80.00»، وده كان بيتكتب في الحقل زي ما هو (٤ خانات للفلوس وخانتين
        // للنسبة) — نفس القيمة، شكل مختلف عن باقي الشاشة. القيمة نفسها سليمة:
        // العمود decimal(18,4) مش عدد صحيح ×١٠^٤، ومفيش تحويل ناقص هنا.
        CreditLimit = profile.CreditLimit.ToString("0.##", CultureInfo.InvariantCulture);
        CreditWarningPct = profile.CreditWarningPct.ToString("0.##", CultureInfo.InvariantCulture);
        PaymentTerms = profile.PaymentTerms ?? string.Empty;
        DeliveryAddress = profile.DeliveryAddress ?? string.Empty;
        DeliveryContactName = profile.DeliveryContactName ?? string.Empty;
        DeliveryContactPhone = profile.DeliveryContactPhone ?? string.Empty;
        Notes = profile.Notes ?? string.Empty;
        // نطاقات زي «١-٣٠» بتتقلب بصرياً في RTL لما تتحط في سطر واحد، فبنكتبها بالكلام
        // وبنعرض الأوعية اللي فيها رصيد بس بدل صف أصفار مش مقروء
        // الأوعية الخمسة بتتعرض كلها زي كشف حساب العميل، بالتسميات بالكلام عشان مفيش قلب في RTL
        AgingLabel = string.Join(" · ",
            $"حالي {ArFormat.Number((profile.Aging.Current), "N2")}",
            $"حتى 30 يوم {ArFormat.Number((profile.Aging.Days1To30), "N2")}",
            $"حتى 60 يوم {ArFormat.Number((profile.Aging.Days31To60), "N2")}",
            $"حتى 90 يوم {ArFormat.Number((profile.Aging.Days61To90), "N2")}",
            $"فوق 90 يوم {ArFormat.Number((profile.Aging.Over90), "N2")}");
        FollowUpSummary = profile.NextContact is null
            ? "مفيش ميعاد متابعة"
            : $"آخر تواصل {profile.LastContact:dd/MM/yyyy} · الميعاد الجاي {profile.NextContact:dd/MM/yyyy}";

        foreach (var contact in profile.Contacts) Contacts.Add(new PartyContactItem(contact));
        foreach (var followUp in profile.FollowUps) FollowUps.Add(new PartyFollowUpItem(followUp));
        foreach (var document in profile.Documents) Documents.Add(new PartyDocumentItem(document));

        LastMovements.Clear();
        foreach (var document in Documents.Take(5)) LastMovements.Add(document);

        await LoadKpisAsync(profile);
        foreach (var item in profile.SuppliedItems) SuppliedItems.Add(new SupplierItemItem(item));
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (SelectedParty is null || Kind == "supplier")
        {
            Message = "بيانات الائتمان والتسليم للعملاء بس";
            MessageTone = "#A84A32";
            return;
        }

        // مراجعة ٢٧/١٢: حد ائتمان مكتوب غلط كان بيتحول لصفر (= ائتمان مفتوح) من غير ما حد ياخد باله.
        if (!AllamErp.Shared.ArabicInput.TryNumber(CreditLimit, out var creditLimit) ||
            !AllamErp.Shared.ArabicInput.TryNumber(CreditWarningPct, out var warningPct))
        {
            Message = "حد الائتمان أو نسبة التنبيه مش رقم صحيح.";
            MessageTone = "#A84A32";
            return;
        }

        var result = await _parties.SaveCustomerSettingsAsync(SelectedParty.Id, Category,
            creditLimit, warningPct, PaymentTerms, DeliveryAddress,
            DeliveryContactName, DeliveryContactPhone, Notes);

        Message = result.IsSuccess ? "البيانات اتحفظت" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await RefreshAsync();
    }

    private static decimal ParseDecimal(string value) =>
        ArabicInput.TryNumber(value, out var parsed) ? parsed : 0m;

    [RelayCommand]
    private async Task AddContactAsync()
    {
        if (SelectedParty is null) return;
        var result = await _parties.SaveContactAsync(Kind, SelectedParty.Id, null, ContactName, ContactRole,
            ContactPhone, null, ContactIsPrimary);
        Message = result.IsSuccess ? "جهة الاتصال اتضافت" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        ContactName = ContactRole = ContactPhone = string.Empty;
        ContactIsPrimary = false;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task AddFollowUpAsync()
    {
        if (SelectedParty is null) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        DateOnly? next = DateOnly.TryParseExact(FollowNext, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedNext) ? parsedNext : null;

        var result = await _parties.AddFollowUpAsync(Kind, SelectedParty.Id, today, next, "call", FollowResult,
            FollowNotes);
        Message = result.IsSuccess ? "المتابعة اتسجلت" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        FollowResult = FollowNotes = string.Empty;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task AddSupplyItemAsync()
    {
        if (SelectedParty is null || SupplyItem is null)
        {
            Message = "اختار المورد والصنف";
            MessageTone = "#A84A32";
            return;
        }

        int? lead = AllamErp.Shared.ArabicInput.TryInt(SupplyLeadTime, out var parsedLead) ? parsedLead : null;
        decimal? price = AllamErp.Shared.ArabicInput.TryNumber(SupplyPrice, out var parsedPrice) ? parsedPrice : null;

        var result = await _parties.SaveSupplierItemAsync(SelectedParty.Id, SupplyItem.Id, lead, price,
            PaymentTerms, false);
        Message = result.IsSuccess ? "بيانات التوريد اتحفظت" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await RefreshAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Parties");
}
