using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed class CashBoxItem
{
    public CashBoxItem(CashBoxRow row)
    {
        Id = row.Id;
        Code = row.Code;
        Name = row.Name;
        TypeTitle = CashBoxService.TypeTitle(row.BoxType);
        Account = row.AccountCode;
        Balance = MoneyFormat.Amount(row.Balance);
        Custodian = row.Custodian ?? "—";
        Movements = row.Movements;
        LastMovement = row.LastMovementOn?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—";
    }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public string TypeTitle { get; }
    public string Account { get; }
    public string Balance { get; }
    public string Custodian { get; }
    public int Movements { get; }
    public string LastMovement { get; }
}

public sealed class MovementItem
{
    public MovementItem(CashMovementRow row)
    {
        Date = row.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        DocType = row.DocType;
        DocNumber = row.DocNumber;
        Description = row.Description;
        In = row.In == 0 ? "—" : row.In.ToString("N2", CultureInfo.InvariantCulture);
        Out = row.Out == 0 ? "—" : row.Out.ToString("N2", CultureInfo.InvariantCulture);
        Balance = MoneyFormat.Amount(row.RunningBalance);
    }

    public string Date { get; }
    public string DocType { get; }
    public string DocNumber { get; }
    public string Description { get; }
    public string In { get; }
    public string Out { get; }
    public string Balance { get; }
}

/// <summary>الخزائن: تعريف خزينة ورصيدها وحركتها وتحويل بينها بسند.</summary>
public sealed partial class CashBoxesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    /// <summary>أثناء التحميل بنمنع أي تحميل تاني على نفس الـDbContext.</summary>
    private bool _suppressReload;
    /// <summary>تحميل الحركة واحد ورا التاني — الـDbContext مايستحملش اتنين في نفس الوقت.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);
    private readonly CashBoxService _cashBoxes;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل ناجح خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    // ---------------- علامة التحميل متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة ----------------

    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا: الشاشة اللي بتحمّل في أقل من كده
    /// مش بتشوف ومضة خالص — والبطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    private const int VisualDelayMs = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث».</summary>
    private void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private CashBoxItem? selectedBox;
    [ObservableProperty] private CashBoxItem? transferFrom;
    [ObservableProperty] private CashBoxItem? transferTo;
    [ObservableProperty] private string transferAmount = string.Empty;
    // بند ١٤٥: تأكيد قبل الترحيل
    [ObservableProperty] private bool isConfirmingTransfer;
    [ObservableProperty] private string transferSummary = string.Empty;
    [ObservableProperty] private string newCode = string.Empty;
    [ObservableProperty] private string newName = string.Empty;
    [ObservableProperty] private string newAccountCode = "1110";
    [ObservableProperty] private string newType = "cash";
    [ObservableProperty] private string newCustodian = string.Empty;
    [ObservableProperty] private string totalBalance = "—";

    public CashBoxesViewModel(CashBoxService cashBoxes, IClock clock)
    {
        _cashBoxes = cashBoxes;
        _clock = clock;
    }

    public ObservableCollection<CashBoxItem> Boxes { get; } = new();
    public ObservableCollection<MovementItem> Movements { get; } = new();

    private readonly List<CashBoxItem> _allBoxes = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyBoxFilter();

    /// <summary>بحث في الخزائن بالاسم أو الكود أو أمين الخزنة — من غير إعادة تحميل.</summary>
    private void ApplyBoxFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Boxes.Clear();
        foreach (var row in _allBoxes)
        {
            if (term.Length == 0
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Custodian.Contains(term, StringComparison.OrdinalIgnoreCase))
                Boxes.Add(row);
        }
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        _suppressReload = true;
        try
        {
            var boxes = await _cashBoxes.ListAsync();
            _allBoxes.Clear();
            foreach (var box in boxes) _allBoxes.Add(new CashBoxItem(box));
            ApplyBoxFilter();
            TotalBalance = boxes.Sum(b => b.Balance).ToString("N2", CultureInfo.InvariantCulture);

            SelectedBox = Boxes.FirstOrDefault();
            TransferFrom = Boxes.FirstOrDefault();
            TransferTo = Boxes.Skip(1).FirstOrDefault();
            await LoadMovementsAsync();
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
            _suppressReload = false;
        }
    }

    private async Task LoadMovementsAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Movements.Clear();
            if (SelectedBox is null) return;

            var from = new DateOnly(_clock.Today.Year, _clock.Today.Month, 1).AddMonths(-2);
            foreach (var row in await _cashBoxes.MovementsAsync(SelectedBox.Id, from, _clock.Today))
            {
                Movements.Add(new MovementItem(row));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>اختيار خزينة من الكارت — بيعرض حركتها في الجدول اللي تحت.</summary>
    [RelayCommand]
    private void SelectBox(CashBoxItem? box)
    {
        if (box is null) return;
        SelectedBox = box;
    }

    partial void OnSelectedBoxChanged(CashBoxItem? value)
    {
        if (!_suppressReload) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadMovementsAsync);
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        var result = await _cashBoxes.CreateAsync(NewCode, NewName, NewType, NewAccountCode, NewCustodian);
        StatusMessage = result.IsSuccess ? $"اتضافت خزينة {NewName}" : result.Error.Message;
        if (result.IsSuccess)
        {
            NewCode = string.Empty;
            NewName = string.Empty;
            NewCustodian = string.Empty;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task TransferAsync()
    {
        if (TransferFrom is null || TransferTo is null)
        {
            StatusMessage = "اختر الخزينة المصدر والهدف";
            return;
        }

        if (TransferFrom.Id == TransferTo.Id)
        {
            StatusMessage = "الخزينة المصدر والهدف لازم يكونوا مختلفين";
            return;
        }

        if ((string.IsNullOrWhiteSpace(TransferAmount) || !AllamErp.Shared.ArabicInput.TryNumber(TransferAmount, out var amount)))
        {
            StatusMessage = "المبلغ مش رقم صحيح";
            return;
        }

        // بند ١٤٥: خطوتين — مراجعة الملخص الأول، وبعدها تأكيد الترحيل.
        TransferSummary = $"هيتحوّل {ArFormat.Number((amount), "N2")} ج.م من «{TransferFrom.Name}» إلى «{TransferTo.Name}» النهاردة، والحركة هتظهر في الخزنتين بنفس رقم السند.";
        IsConfirmingTransfer = true;
        return;
    }

    [RelayCommand]
    private void CancelTransfer()
    {
        IsConfirmingTransfer = false;
        StatusMessage = "اتلغى التحويل — مفيش حاجة اتحركت";
    }

    [RelayCommand]
    private async Task ConfirmTransferAsync()
    {
        IsConfirmingTransfer = false;
        if (TransferFrom is null || TransferTo is null) return;

        if ((string.IsNullOrWhiteSpace(TransferAmount) || !AllamErp.Shared.ArabicInput.TryNumber(TransferAmount, out var amount)))
        {
            StatusMessage = "المبلغ مش رقم صحيح";
            return;
        }

        var result = await _cashBoxes.TransferAsync(
            new CashBoxTransfer(TransferFrom.Id, TransferTo.Id, amount, _clock.Today, "تحويل من الشاشة"));

        StatusMessage = result.IsSuccess
            ? $"اتعمل تحويل {ArFormat.Number((amount), "N2")} من {TransferFrom.Name} إلى {TransferTo.Name}"
            : result.Error.Message;
        TransferAmount = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
