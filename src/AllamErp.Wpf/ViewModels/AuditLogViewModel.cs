using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed class AuditItem
{
    public AuditItem(AuditRow row)
    {
        When = row.At.ToLocalTime().ToString(AppDate.DisplayFormatWithTime, CultureInfo.InvariantCulture);
        User = row.UserName;
        Action = AllamErp.Wpf.Formatting.ActionLabels.Of(row.Action);
        Entity = BuildEntity(row);
        Old = row.OldValue ?? "—";
        New = row.NewValue ?? "—";
        Reason = row.Reason ?? "—";
        IsChanged = !string.Equals(Old, New, StringComparison.Ordinal);
        ActionKind = Classify(row.Action);
    }

    /// <summary>
    /// اسم الكيان اللي بيتعرض للمستخدم بالعربي. السجل بيتخزن بأسماء الكود
    /// (Screen / Customer / PurchaseOrder…) ودي كانت بتظهر للمستخدم إنجليزي في عمود «التفاصيل».
    /// </summary>
    private static string BuildEntity(AuditRow row)
    {
        var label = AllamErp.Wpf.Formatting.EntityLabels.Of(row.EntityName);
        if (string.Equals(row.EntityName, "Screen", StringComparison.OrdinalIgnoreCase))
        {
            // LogScreenAsync بيحفظ عنوان الشاشة العربي في القيمة الجديدة — نستعمله لو موجود
            var title = (row.NewValue ?? string.Empty).Trim();
            if (HasArabic(title)) return $"شاشة {title}";

            // الصف مش فيه عنوان عربي (سطر قديم، أو الشاشة سجّلت مفتاحها الإنجليزي) — الاسم
            // بييجي من القاموس المتولّد من PageTitle. من غير ده السجل بيعرض «شاشة AuditLog»
            // في واجهة عربية، وسجل التدقيق بيتقرا لما يحصل غلط — مش وقت تاني.
            var arabic = ScreenTitles.Of(row.EntityId) ?? ScreenTitles.Of(title);
            if (!string.IsNullOrWhiteSpace(arabic)) return $"شاشة {arabic}";
        }

        return $"{label} {row.EntityId}".Trim();
    }

    private static bool HasArabic(string text)
    {
        foreach (var c in text)
        {
            if (c >= '\u0600' && c <= '\u06FF') return true;
        }

        return false;
    }

    /// <summary>نوع العملية للون الصف: إضافة / تعديل / حذف / غيرها (بند ١٩٤).</summary>
    public string ActionKind { get; }

    /// <summary>بند ١٩٥: القيم اللي اتغيرت بس بتظهر مميزة.</summary>
    public bool IsChanged { get; }

    private static string Classify(string action)
    {
        var text = (action ?? string.Empty).ToLowerInvariant();
        if (text.Contains("delete") || text.Contains("remove") || text.Contains("cancel") || text.Contains("purge")) return "delete";
        if (text.Contains("create") || text.Contains("add") || text.Contains("post") || text.Contains("import")) return "add";
        // فتح شاشة/تصدير/طباعة/دخول مش تعديل — كانت بتتعدّ «تعديل» فبتضخّم عدّاد التعديلات
        if (text.Contains("screen.open") || text.Contains("export") || text.Contains("print")
            || text.Contains("login") || text.Contains("logout") || text.Contains("denied")
            || text.Contains("backup") || text.Contains("close") || text.Contains("merge")) return "other";
        return "edit";
    }

    public string When { get; }
    public string User { get; }
    public string Action { get; }
    public string Entity { get; }
    public string Old { get; }
    public string New { get; }
    public string Reason { get; }
}

/// <summary>سجل التدقيق بشاشة: فلترة بالمستخدم والعملية والتاريخ مع القديم والجديد.</summary>
public sealed partial class AuditLogViewModel : ObservableObject
{
    private readonly AuditQueryService _audit;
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
    [ObservableProperty] private string userFilter = string.Empty;
    [ObservableProperty] private string actionFilter = string.Empty;
    [ObservableProperty] private string search = string.Empty;
    [ObservableProperty] private string fromText = string.Empty;
    [ObservableProperty] private string toText = string.Empty;
    [ObservableProperty] private string countLabel = "0";

    public AuditLogViewModel(AuditQueryService audit, IClock clock)
    {
        _audit = audit;
        _clock = clock;
        FromText = _clock.Today.AddDays(-30).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<AuditItem> Rows { get; } = new();

    /// <summary>بند ١٩٤: عدّاد لكل نوع تحت الفلتر.</summary>
    [ObservableProperty] private string addLabel = "0";
    [ObservableProperty] private string editLabel = "0";
    [ObservableProperty] private string deleteLabel = "0";

    public bool HasSearch => !string.IsNullOrWhiteSpace(Search);

    partial void OnSearchChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearch));
        UiTask.Fire(() => LoadAsyncCore(showSkeleton: false), nameof(AuditLogViewModel));
    }

    [RelayCommand]
    private void ClearSearch() => Search = string.Empty;

    /// <summary>التحميل العادي (الشاشة بتفتح / زر بحث / إعادة تحميل من الشل) — بالهيكل العظمي.</summary>
    public Task LoadAsync() => LoadAsyncCore(showSkeleton: true);

    private async Task LoadAsyncCore(bool showSkeleton)
    {
        IsLoading = showSkeleton;
        try
        {
            DateOnly? from = DateOnly.TryParseExact(FromText, AppDate.AcceptedFormats, out var parsedFrom) ? parsedFrom : null;
            DateOnly? to = DateOnly.TryParseExact(ToText, AppDate.AcceptedFormats, out var parsedTo) ? parsedTo : null;

            var rows = await _audit.QueryAsync(
                string.IsNullOrWhiteSpace(UserFilter) ? null : UserFilter,
                string.IsNullOrWhiteSpace(ActionFilter) ? null : ActionFilter, from, to,
                search: string.IsNullOrWhiteSpace(Search) ? null : Search.Trim());

            Rows.Clear();
            foreach (var row in rows) Rows.Add(new AuditItem(row));
            CountLabel = rows.Count.ToString(CultureInfo.InvariantCulture);
            AddLabel = Rows.Count(r => r.ActionKind == "add").ToString(CultureInfo.InvariantCulture);
            EditLabel = Rows.Count(r => r.ActionKind == "edit").ToString(CultureInfo.InvariantCulture);
            DeleteLabel = Rows.Count(r => r.ActionKind == "delete").ToString(CultureInfo.InvariantCulture);
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task SearchAsync() => await LoadAsync();
}
