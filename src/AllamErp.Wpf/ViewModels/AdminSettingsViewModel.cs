using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class AbsenceBasisOption
{
    public AbsenceBasisOption(string key, string label)
    {
        Key = key;
        Label = label;
    }

    public string Key { get; }
    public string Label { get; }

    public override string ToString() => Label;
}

/// <summary>خيار في قائمة (مفتاح + اسم معروض) — لتكرار النسخ ويومه.</summary>
public sealed class ScheduleOption
{
    public ScheduleOption(string key, string label)
    {
        Key = key;
        Label = label;
    }

    public string Key { get; }
    public string Label { get; }

    public override string ToString() => Label;
}

public sealed class NumberRuleItem
{
    public NumberRuleItem(NumberRuleRow row)
    {
        DocType = row.DocType;
        Title = row.Title;
        Prefix = row.Prefix;
        StartNumber = row.StartNumber.ToString(CultureInfo.InvariantCulture);
        Padding = row.Padding.ToString(CultureInfo.InvariantCulture);
        LastSequence = row.LastSequence.ToString(CultureInfo.InvariantCulture);
        ResetYearly = row.ResetYearly;
        IsActive = row.IsActive;
    }

    public string DocType { get; }
    public string Title { get; }
    public string Prefix { get; set; }
    public string StartNumber { get; set; }
    public string Padding { get; set; }
    public string LastSequence { get; }
    public bool ResetYearly { get; set; }
    public bool IsActive { get; set; }
}

public sealed class TemplateItem
{
    public TemplateItem(PrintTemplate template)
    {
        DocType = template.DocType;
        Title = template.Title ?? template.DocType;
        HeaderLine = template.HeaderLine ?? string.Empty;
        FooterLine = template.FooterLine ?? string.Empty;
        LogoPath = template.LogoPath ?? string.Empty;
        Signature1 = template.Signature1 ?? string.Empty;
        Signature2 = template.Signature2 ?? string.Empty;
        Signature3 = template.Signature3 ?? string.Empty;
        ShowLogo = template.ShowLogo;
        ShowSignatures = template.ShowSignatures;
    }

    public string DocType { get; }
    public string Title { get; set; }
    public string HeaderLine { get; set; }
    public string FooterLine { get; set; }
    public string LogoPath { get; set; }
    public string Signature1 { get; set; }
    public string Signature2 { get; set; }
    public string Signature3 { get; set; }
    public bool ShowLogo { get; set; }
    public bool ShowSignatures { get; set; }
}

public sealed class PaymentMethodItem
{
    public PaymentMethodItem(PaymentMethod method, string boxName)
    {
        Id = method.Id;
        Name = method.NameAr;
        Kind = method.Kind;
        BoxName = boxName;
        IsActive = method.IsActive;
    }

    public int Id { get; }
    public string Name { get; }
    public string Kind { get; }
    public string BoxName { get; }
    public bool IsActive { get; }
}

public sealed class TaxRateItem
{
    public TaxRateItem(TaxRateRow row)
    {
        Id = row.Id;
        Name = row.Name;
        Rate = row.RatePct.ToString("N2", CultureInfo.InvariantCulture);
        Default = row.IsDefault ? "افتراضية" : "—";
        Exempt = row.IsExempt ? "معفاة" : "—";
        AppliesTo = row.AppliesTo;
    }

    public int Id { get; }
    public string Name { get; }
    public string Rate { get; }
    public string Default { get; }
    public string Exempt { get; }
    public string AppliesTo { get; }
}

/// <summary>
/// الإعدادات المتقدمة: ترقيم المستندات، قوالب الطباعة، طرق الدفع، الضريبة، إعدادات التشغيل،
/// سياسة كلمة السر، الطابعات، والنسخ المجدول — وكل تغيير بيتسجل في السجل.
/// </summary>
public sealed partial class AdminSettingsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    // ٧ أوامر حفظ (قواعد/قالب/تأمينات/تشغيل/سياسة/نسخ/طابعات) — مفيش «احفظ» واحد،
    // فالسؤال بيبقى اتجاهل/رجوع بس. البصمة بتغطي كل الخانات.
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly AdminSettingsService _settings;
    private readonly UserAdminService _users;
    private readonly DataExportService _export;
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

    /// <summary>
    /// خيارات أساس خصم الغياب بنفس مفردات المحرك بالحرف (٢٦/٣٠/أيام الشهر/أيام العمل) —
    /// الشاشة مابقتش تقبل نص حر، فاللي بيتحفظ هو نفسه اللي المسير بيفهمه.
    /// </summary>
    public IReadOnlyList<AbsenceBasisOption> AbsenceBasisOptions { get; } =
        PayrollPolicy.All.Select(basis => new AbsenceBasisOption(basis, PayrollPolicy.Label(basis))).ToList();
    [ObservableProperty] private string statusMessage = string.Empty;
    /// <summary>بند ١٩٨: الإعدادات الخطيرة بتطلب تأكيد قبل التطبيق.</summary>
    [ObservableProperty] private bool isConfirmingOperations;
    [ObservableProperty] private string minPrintingQty = "200";
    [ObservableProperty] private string allowedReturnDays = "7";
    [ObservableProperty] private string absenceBasis = PayrollPolicy.Default;
    [ObservableProperty] private string lateAlertMinutes = "15";
    [ObservableProperty] private string invoiceDueDays = "30";
    [ObservableProperty] private string idleMinutes = "15";
    [ObservableProperty] private string passwordMinLength = "8";
    [ObservableProperty] private bool passwordRequireSymbol;
    [ObservableProperty] private string passwordExpiryDays = "0";
    [ObservableProperty] private string passwordHistory = "3";
    [ObservableProperty] private string lockoutMinutes = "15";
    [ObservableProperty] private bool backupEnabled;
    [ObservableProperty] private string backupTime = "22:00";
    [ObservableProperty] private string backupFolder = string.Empty;
    [ObservableProperty] private string backupKeep = "14";
    /// <summary>daily أو weekly — الأسبوعي بيشتغل في يوم واحد بس.</summary>
    [ObservableProperty] private string backupFrequency = "daily";
    /// <summary>اسم اليوم (DayOfWeek) لما التكرار أسبوعي.</summary>
    [ObservableProperty] private string backupDay = "Friday";
    /// <summary>ملخص الحالة: آخر نسخة ناجحة، عدد الفشل المتتالي، والجدول.</summary>
    [ObservableProperty] private string backupHealth = string.Empty;

    public IReadOnlyList<ScheduleOption> BackupFrequencyOptions { get; } = new List<ScheduleOption>
    {
        new("daily", "يومي"),
        new("weekly", "أسبوعي")
    };

    public IReadOnlyList<ScheduleOption> BackupDayOptions { get; } = new List<ScheduleOption>
    {
        new("Saturday", "السبت"),
        new("Sunday", "الأحد"),
        new("Monday", "الاتنين"),
        new("Tuesday", "الثلاثاء"),
        new("Wednesday", "الأربع"),
        new("Thursday", "الخميس"),
        new("Friday", "الجمعة")
    };
    /// <summary>كلمة سر النسخ الاحتياطي — المالك بيحفظها عشان يفتح نسخه على جهاز تاني.</summary>
    [ObservableProperty] private string backupPassphrase = string.Empty;
    [ObservableProperty] private string labelPrinter = string.Empty;
    [ObservableProperty] private string receiptPrinter = string.Empty;

    public AdminSettingsViewModel(AdminSettingsService settings, UserAdminService users, DataExportService export,
        IClock clock)
    {
        _settings = settings;
        _users = users;
        _export = export;
        _clock = clock;
    }

    public ObservableCollection<NumberRuleItem> Rules { get; } = new();
    public ObservableCollection<TemplateItem> Templates { get; } = new();
    public ObservableCollection<PaymentMethodItem> Methods { get; } = new();
    public ObservableCollection<TaxRateItem> Taxes { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Rules.Clear();
            foreach (var row in await _settings.NumberRulesAsync()) Rules.Add(new NumberRuleItem(row));

            Templates.Clear();
            foreach (var template in await _settings.TemplatesAsync()) Templates.Add(new TemplateItem(template));

            Methods.Clear();
            foreach (var method in await _settings.PaymentMethodsAsync())
            {
                Methods.Add(new PaymentMethodItem(method, method.DefaultCashBoxId?.ToString(CultureInfo.InvariantCulture) ?? "—"));
            }

            Taxes.Clear();
            foreach (var tax in await _settings.TaxRatesAsync()) Taxes.Add(new TaxRateItem(tax));

            var operations = await _settings.OperationSettingsAsync();
            MinPrintingQty = operations.MinPrintingOrderQty.ToString("N0", CultureInfo.InvariantCulture);
            AllowedReturnDays = operations.AllowedReturnDays.ToString(CultureInfo.InvariantCulture);
            AbsenceBasis = operations.AbsenceDeductionBasis;
            LateAlertMinutes = operations.LateAlertMinutes.ToString(CultureInfo.InvariantCulture);
            InvoiceDueDays = operations.InvoiceDueDays.ToString(CultureInfo.InvariantCulture);

            var limits = await _settings.InsuranceLimitsAsync();
            InsuranceLimitsSpec = limits.Spec;
            InsuranceLimitsHint = DescribeLimits(limits);
            IdleMinutes = operations.IdleLogoutMinutes.ToString(CultureInfo.InvariantCulture);

            var policy = await _users.PasswordPolicyAsync();
            PasswordMinLength = policy.MinLength.ToString(CultureInfo.InvariantCulture);
            PasswordRequireSymbol = policy.RequireSymbol;
            PasswordExpiryDays = policy.ExpiryDays.ToString(CultureInfo.InvariantCulture);
            PasswordHistory = policy.HistoryCount.ToString(CultureInfo.InvariantCulture);
            LockoutMinutes = policy.LockoutMinutes.ToString(CultureInfo.InvariantCulture);

            var schedule = await _settings.BackupScheduleAsync();
            BackupEnabled = schedule.Enabled;
            BackupTime = schedule.Time;
            BackupFolder = schedule.Folder;
            BackupKeep = schedule.KeepCount.ToString(CultureInfo.InvariantCulture);
            BackupFrequency = schedule.Frequency;
            BackupDay = schedule.Day;
            BackupHealth = await _settings.BackupHealthAsync();
            BackupPassphrase = AllamErp.Infrastructure.Backup.BackupCrypto.Passphrase ?? string.Empty;
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task SaveRulesAsync()
    {
        var errors = new List<string>();
        foreach (var rule in Rules)
        {
            if ((string.IsNullOrWhiteSpace(rule.StartNumber) || !AllamErp.Shared.ArabicInput.TryInt(rule.StartNumber, out var start)) || (string.IsNullOrWhiteSpace(rule.Padding) || !AllamErp.Shared.ArabicInput.TryInt(rule.Padding, out var padding)))
            {
                errors.Add(rule.Title);
                continue;
            }

            var result = await _settings.SaveNumberRuleAsync(new NumberRuleRow(0, rule.DocType, rule.Title, rule.Prefix,
                start, padding, rule.ResetYearly, rule.IsActive, 0));
            if (result.IsFailure) errors.Add($"{rule.Title}: {result.Error.Message}");
        }

        StatusMessage = errors.Count == 0 ? "اتحفظ ترقيم المستندات" : string.Join(" | ", errors);
    }

    [RelayCommand]
    private async Task SaveTemplateAsync(TemplateItem? item)
    {
        if (item is null) return;
        var result = await _settings.SaveTemplateAsync(new PrintTemplate
        {
            DocType = item.DocType,
            Title = item.Title,
            HeaderLine = item.HeaderLine,
            FooterLine = item.FooterLine,
            LogoPath = item.LogoPath,
            Signature1 = item.Signature1,
            Signature2 = item.Signature2,
            Signature3 = item.Signature3,
            ShowLogo = item.ShowLogo,
            ShowSignatures = item.ShowSignatures
        });

        StatusMessage = result.IsSuccess ? $"اتحفظ قالب {item.Title}" : result.Error.Message;
    }

    /// <summary>وصف الصف اللي بيتحسب للسنة الحالية، عشان محمد يشوف الرقم الفعلي قبل ما يحفظ.</summary>
    private static string DescribeLimits(InsuranceLimitsSettings limits)
    {
        var year = DateTime.Now.Year;
        var row = AllamErp.Domain.Calculators.InsuranceWageLimits.ForYear(limits.Rows, year);
        if (row is null) return "مفيش صف في الجدول";
        var stale = !AllamErp.Domain.Calculators.InsuranceWageLimits.CoversYear(limits.Rows, year);
        var text = $"سنة {row.Year}: الحد الأدنى {(row.MinMonthlyWage).ToString("N0", CultureInfo.InvariantCulture)} ج — الحد الأقصى {(row.MaxMonthlyWage).ToString("N0", CultureInfo.InvariantCulture)} ج";
        return stale ? text + " (الجدول محتاج تحديث للسنة دي)" : text;
    }

    [ObservableProperty]
    private string insuranceLimitsSpec = string.Empty;

    [ObservableProperty]
    private string insuranceLimitsHint = string.Empty;

    /// <summary>حدود أجر الاشتراك التأميني بتتغير كل أول يناير — محمد بيحدّثها هنا بدل إصدار جديد.</summary>
    [RelayCommand]
    private async Task SaveInsuranceLimitsAsync()
    {
        var result = await _settings.SaveInsuranceLimitsAsync(InsuranceLimitsSpec);
        if (result.IsFailure)
        {
            StatusMessage = result.Error.Message;
            return;
        }

        var limits = await _settings.InsuranceLimitsAsync();
        InsuranceLimitsSpec = limits.Spec;
        InsuranceLimitsHint = DescribeLimits(limits);
        StatusMessage = "اتحفظت حدود أجر الاشتراك التأميني";
    }

    /// <summary>بند ١٩٨: مش بنطبّق على طول — بنفتح سؤال تأكيد الأول.</summary>
    [RelayCommand]
    private void SaveOperations()
    {
        IsConfirmingOperations = true;
        StatusMessage = "إعدادات التشغيل بتأثر على الرواتب والفواتير — أكّد التطبيق.";
    }

    [RelayCommand]
    private void CancelOperations()
    {
        IsConfirmingOperations = false;
        StatusMessage = "اتلغى — مفيش حاجة اتغيرت.";
    }

    [RelayCommand]
    private async Task ConfirmOperationsAsync()
    {
        IsConfirmingOperations = false;
        await ApplyOperationsAsync();
    }

    private async Task ApplyOperationsAsync()
    {
        if ((string.IsNullOrWhiteSpace(MinPrintingQty) || !AllamErp.Shared.ArabicInput.TryNumber(MinPrintingQty, out var minQty))
            || (string.IsNullOrWhiteSpace(AllowedReturnDays) || !AllamErp.Shared.ArabicInput.TryInt(AllowedReturnDays, out var returns))
            || (string.IsNullOrWhiteSpace(LateAlertMinutes) || !AllamErp.Shared.ArabicInput.TryInt(LateAlertMinutes, out var late)) || (string.IsNullOrWhiteSpace(InvoiceDueDays) || !AllamErp.Shared.ArabicInput.TryInt(InvoiceDueDays, out var due))
            || (string.IsNullOrWhiteSpace(IdleMinutes) || !AllamErp.Shared.ArabicInput.TryInt(IdleMinutes, out var idle)))
        {
            StatusMessage = "راجع أرقام إعدادات التشغيل";
            return;
        }

        var result = await _settings.SaveOperationSettingsAsync(new OperationSettings(minQty, returns, AbsenceBasis,
            late, due, idle));
        StatusMessage = result.IsSuccess ? "اتحفظت إعدادات التشغيل" : result.Error.Message;
    }

    [RelayCommand]
    private async Task SavePolicyAsync()
    {
        if ((string.IsNullOrWhiteSpace(PasswordMinLength) || !AllamErp.Shared.ArabicInput.TryInt(PasswordMinLength, out var length)) || (string.IsNullOrWhiteSpace(PasswordExpiryDays) || !AllamErp.Shared.ArabicInput.TryInt(PasswordExpiryDays, out var expiry))
            || (string.IsNullOrWhiteSpace(PasswordHistory) || !AllamErp.Shared.ArabicInput.TryInt(PasswordHistory, out var history)) || (string.IsNullOrWhiteSpace(LockoutMinutes) || !AllamErp.Shared.ArabicInput.TryInt(LockoutMinutes, out var lockout)))
        {
            StatusMessage = "راجع أرقام سياسة كلمة السر";
            return;
        }

        var result = await _users.SavePasswordPolicyAsync(new PasswordPolicy(length, PasswordRequireSymbol, expiry,
            history, lockout));
        StatusMessage = result.IsSuccess ? "اتحفظت سياسة كلمة السر" : result.Error.Message;
    }

    /// <summary>نسخ كلمة سر النسخ للحافظة — المالك يحفظها في مكان آمن.</summary>
    [RelayCommand]
    private void CopyBackupPassphrase()
    {
        try
        {
            System.Windows.Clipboard.SetText(BackupPassphrase);
            StatusMessage = "اتنسخت كلمة سر النسخ — احفظها، بيها تفتح نسخك على أي جهاز.";
        }
        catch (Exception)
        {
            StatusMessage = "مش قادر أنسخ. اكتب الكلمة بإيدك من الخانة.";
        }
    }

    /// <summary>زر «حفظ جدول النسخ» بينادي SaveBackupCommand — الأمر كان ناقص فالزر ميت.</summary>
    [RelayCommand]
    private async Task SaveBackupAsync()
    {
        if ((string.IsNullOrWhiteSpace(BackupKeep) || !AllamErp.Shared.ArabicInput.TryInt(BackupKeep, out var keep)))
        {
            StatusMessage = "عدد النسخ لازم يكون رقم";
            return;
        }

        var result = await _settings.SaveBackupScheduleAsync(new BackupScheduleSettings(BackupEnabled, BackupTime,
            BackupFolder, keep, BackupFrequency, BackupDay));
        StatusMessage = result.IsSuccess ? "اتحفظ جدول النسخ الاحتياطي" : result.Error.Message;
        if (result.IsSuccess) BackupHealth = await _settings.BackupHealthAsync();
    }

    [RelayCommand]
    private async Task SavePrintersAsync()
    {
        var result = await _settings.SavePrintersAsync(LabelPrinter, ReceiptPrinter);
        StatusMessage = result.IsSuccess ? "اتحفظت الطابعات" : result.Error.Message;
    }

    [RelayCommand]
    private async Task ExportAllAsync()
    {
        var folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "export");
        System.IO.Directory.CreateDirectory(folder);

        var result = await _export.ExportAllAsync(folder);
        StatusMessage = result.IsSuccess
            ? $"اتصدّر {result.Value.Sheets} جدول و{result.Value.Rows} صف في {result.Value.ExcelPath}"
            : result.Error.Message;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
