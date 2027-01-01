using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class ExpenseItem
{
    public ExpenseItem(ExpenseRow row)
    {
        Id = row.Id;
        Date = row.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Title = row.Title;
        Category = row.Category;
        Amount = MoneyFormat.Amount(row.Amount);
        Vat = MoneyFormat.Amount(row.VatAmount);
        Total = MoneyFormat.Amount(row.Total);
        Status = row.Status == "paid" ? "مدفوع" : row.Status == "open" ? "مستحق" : row.Status;
        Center = row.CostCenter ?? "—";
        Box = row.CashBox ?? "—";
        Attachment = row.AttachmentPath ?? "—";
    }

    public int Id { get; }
    public string Date { get; }
    public string Title { get; }
    public string Category { get; }
    public string Amount { get; }
    public string Vat { get; }
    public string Total { get; }
    public string Status { get; }
    public string Center { get; }
    public string Box { get; }
    public string Attachment { get; }
}

/// <summary>المصروفات: بند ومرفق، ومصروفات متكررة بتترحل شهريًا لوحدها.</summary>
public sealed partial class ExpensesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly ExpenseService _expenses;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly AllamErp.Wpf.Services.AttachmentStore _attachments;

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
    [ObservableProperty] private string title = string.Empty;
    [ObservableProperty] private string category = "كهرباء";
    [ObservableProperty] private string amountText = string.Empty;
    [ObservableProperty] private string vatTreatment = "standard";
    [ObservableProperty] private string attachmentPath = string.Empty;
    /// <summary>بند ١٣٧: معاينة مصغّرة لصورة الفاتورة (بتتحدد بس لو الملف موجود فعلًا).</summary>
    [ObservableProperty] private string attachmentImage = string.Empty;
    /// <summary>بند ١٤٧: معاينة المصروف المتكرر للشهر القادم.</summary>
    [ObservableProperty] private string recurringPreviewLabel = string.Empty;
    [ObservableProperty] private string recurringPreviewHint = string.Empty;
    [ObservableProperty] private OptionItem? selectedBox;
    [ObservableProperty] private OptionItem? selectedCenter;
    [ObservableProperty] private string totalMonth = "0";
    [ObservableProperty] private string recurringTitle = string.Empty;
    [ObservableProperty] private string recurringAmount = string.Empty;
    [ObservableProperty] private string recurringDay = "1";

    public ExpensesViewModel(ExpenseService expenses, IAppDbContext db, IClock clock,
        AllamErp.Wpf.Services.AttachmentStore attachments)
    {
        _expenses = expenses;
        _db = db;
        _clock = clock;
        _attachments = attachments;
    }

    public ObservableCollection<ExpenseItem> Rows { get; } = new();

    /// <summary>كل المصروفات المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<ExpenseItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش مصروفات».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في المصروفات بالبند أو التصنيف أو المركز أو الخزينة — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Center.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Box.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Total.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    public ObservableCollection<OptionItem> Boxes { get; } = new();
    public ObservableCollection<OptionItem> Centers { get; } = new();
    public ObservableCollection<RecurringItem> Recurring { get; } = new();
    public string[] Categories => ExpenseService.Categories;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Boxes.Clear();
            foreach (var box in await _db.CashBoxes.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync())
            {
                Boxes.Add(new OptionItem(box.Id, box.Name));
            }

            Centers.Clear();
            Centers.Add(new OptionItem(0, "بدون مركز"));
            foreach (var center in await _db.CostCenters.AsNoTracking().Select(c => new { c.Id, c.NameAr }).ToListAsync())
            {
                Centers.Add(new OptionItem(center.Id, center.NameAr));
            }

            SelectedBox ??= Boxes.FirstOrDefault();
            SelectedCenter ??= Centers.FirstOrDefault();

            var from = new DateOnly(_clock.Today.Year, _clock.Today.Month, 1).AddMonths(-2);
            var rows = await _expenses.ListAsync(from, _clock.Today, null, null);
            _allRows.Clear();
            foreach (var row in rows) _allRows.Add(new ExpenseItem(row));
            ApplyFilter();
            var monthStart = new DateOnly(_clock.Today.Year, _clock.Today.Month, 1);
            TotalMonth = rows.Where(r => r.Date >= monthStart).Sum(r => r.Total)
                .ToString("N2", CultureInfo.InvariantCulture);

            Recurring.Clear();
            foreach (var item in await _expenses.RecurringAsync())
            {
                Recurring.Add(new RecurringItem(item));
            }

            // بند ١٤٧: معاينة الشهر القادم قبل الترحيل
            var active = Recurring.Where(r => r.IsActive).ToList();
            RecurringPreviewLabel = active.Count == 0
                ? "مفيش مصروف متكرر مفعّل"
                : $"الشهر القادم: {active.Count} مصروف بإجمالي {ArFormat.Number((active.Sum(r => r.AmountValue)), "N2")} ج.م";
            RecurringPreviewHint = active.Count == 0
                ? string.Empty
                : $"أقرب ترحيل يوم {active.Min(r => r.DayNumber)} — راجع المبالغ قبل الترحيل.";
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if ((string.IsNullOrWhiteSpace(AmountText) || !AllamErp.Shared.ArabicInput.TryNumber(AmountText, out var amount)))
        {
            StatusMessage = "المبلغ مش رقم صحيح";
            return;
        }

        var result = await _expenses.CreateAsync(new ExpenseRequest(Title, Category, amount, VatTreatment,
            SelectedCenter?.Id == 0 ? null : SelectedCenter?.Id, SelectedBox?.Id, _clock.Today,
            string.IsNullOrWhiteSpace(AttachmentPath) ? null : AttachmentPath, null));

        StatusMessage = result.IsSuccess ? "اتسجل المصروف وترحّل قيده" : result.Error.Message;
        if (result.IsSuccess)
        {
            Title = string.Empty;
            AmountText = string.Empty;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task PostRecurringAsync()
    {
        var result = await _expenses.PostDueRecurringAsync(_clock.Today);
        StatusMessage = result.IsSuccess
            ? $"اترحّل {result.Value} مصروف متكرر"
            : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SaveRecurringAsync()
    {
        if ((string.IsNullOrWhiteSpace(RecurringAmount) || !AllamErp.Shared.ArabicInput.TryNumber(RecurringAmount, out var amount))
            || (string.IsNullOrWhiteSpace(RecurringDay) || !AllamErp.Shared.ArabicInput.TryInt(RecurringDay, out var day)))
        {
            StatusMessage = "مبلغ ويوم المصروف المتكرر لازم يكونوا أرقام";
            return;
        }

        var result = await _expenses.SaveRecurringAsync(new RecurringExpense
        {
            Title = RecurringTitle,
            Category = Category,
            Amount = amount,
            VatTreatment = VatTreatment,
            DayOfMonth = day,
            StartDate = _clock.Today,
            IsActive = true,
            CostCenterId = SelectedCenter?.Id == 0 ? null : SelectedCenter?.Id,
            CashBoxId = SelectedBox?.Id
        });

        StatusMessage = result.IsSuccess ? "اتحفظ المصروف المتكرر" : result.Error.Message;
        if (result.IsSuccess)
        {
            RecurringTitle = string.Empty;
            RecurringAmount = string.Empty;
            await LoadAsync();
        }
    }

    partial void OnAttachmentPathChanged(string value) =>
        AttachmentImage = !string.IsNullOrWhiteSpace(value) && System.IO.File.Exists(value) ? value : string.Empty;

    /// <summary>المعاينة كصورة: Image.Source مش بيقبل نص فاضي أو null، وكان بيرمي خطأ تحويل في اللوج.</summary>
    public System.Windows.Media.ImageSource? AttachmentPreview =>
        AllamErp.Wpf.Controls.ImageSourceHelper.FromPath(AttachmentImage);

    partial void OnAttachmentImageChanged(string value) => OnPropertyChanged(nameof(AttachmentPreview));

    /// <summary>بند ١٣٧: استقبال ملف بالسحب والإفلات.</summary>
    public void SetAttachment(string path)
    {
        // بند ٨٧: المرفق بيتنسخ لمجلد المرفقات، وبيتضغط لو صورة، والملفات التنفيذية ممنوعة.
        var stored = _attachments.Import(path);
        if (stored.IsFailure)
        {
            StatusMessage = stored.Error.Message;
            return;
        }

        AttachmentPath = stored.Value;
        StatusMessage = "اتربطت صورة الفاتورة (اتضغطت لو صورة) — راجع المعاينة قبل الحفظ";
    }

    /// <summary>بند ١٣٧: لسه جاي من زر «مصروف سريع» في الشل، فبنوري تلميح فوق الفورم.</summary>
    [ObservableProperty] private bool hasQuickHint;

    public void BeginQuickExpense() => HasQuickHint = true;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}

public sealed class RecurringItem
{
    public RecurringItem(RecurringExpense expense)
    {
        Id = expense.Id;
        Title = expense.Title;
        Category = expense.Category;
        Amount = MoneyFormat.Amount(expense.Amount);
        Day = expense.DayOfMonth.ToString(CultureInfo.InvariantCulture);
        LastMonth = expense.LastPostedMonth ?? "لسه";
        Active = expense.IsActive ? "مفعّل" : "موقوف";
        IsActive = expense.IsActive;
        AmountValue = expense.Amount;
        DayNumber = expense.DayOfMonth;
    }

    public bool IsActive { get; }
    public decimal AmountValue { get; }
    public int DayNumber { get; }

    public int Id { get; }
    public string Title { get; }
    public string Category { get; }
    public string Amount { get; }
    public string Day { get; }
    public string LastMonth { get; }
    public string Active { get; }
}
