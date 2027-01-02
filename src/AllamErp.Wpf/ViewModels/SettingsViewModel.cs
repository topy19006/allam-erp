using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Shared;
using AllamErp.Wpf.Services;
using AllamErp.Wpf.Theme;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class UserRowItem
{
    public UserRowItem(string name, string userName, string role, string lastLogin, bool isActive)
    {
        Name = name;
        UserName = userName;
        Role = role;
        LastLogin = lastLogin;
        Status = isActive ? "نشط" : "موقوف";
        IsActive = isActive;
        Initials = InitialsOf(name);
    }

    public string Name { get; }
    public bool IsActive { get; }
    public string Initials { get; }
    public string UserName { get; }
    public string Role { get; }
    public string LastLogin { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }

    private static string InitialsOf(string name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "؟";
        if (parts.Length == 1) return parts[0].Substring(0, Math.Min(2, parts[0].Length));
        return string.Concat(parts[0][0], parts[1][0]);
    }

}

public sealed class BackupRowItem
{
    public BackupRowItem(AllamErp.Domain.Entities.BackupLog log)
    {
        When = log.At.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        Size = SizeLabels.SizeLabel(log.SizeBytes, log.FilePath);
        Kind = log.TriggerType == "manual" ? "يدوي" : "تلقائي";
        Integrity = log.IntegrityOk ? "سليمة" : "تحتاج فحص";
        PillBackground = log.IntegrityOk ? "#EAF2ED" : "#F7E3DC";
        PillForeground = log.IntegrityOk ? "#0B4A38" : "#A84A32";
        FilePath = log.FilePath;
    }

    public string When { get; }
    public string Size { get; }
    public string Kind { get; }
    public string Integrity { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
    public string FilePath { get; }
}

/// <summary>Settings screen: company data, users, backups, theme and license.</summary>
public sealed partial class SettingsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SettingsService _settings;
    private readonly BackupService _backups;
    private readonly RestoreService _restore;
    private readonly ILicenseService _license;
    private readonly IAppDbContext _db;

    /// <summary>
    /// مكان قاعدة البيانات اللي البرنامج شغال عليها فعلاً (ملف محلي أو SQL Server).
    /// بيانات الورشة كلها هنا — والعميل لازم يعرف مكانها، خصوصًا لو الجهاز عليه أكتر من
    /// حساب ويندوز (قبل كده كل حساب كان بيشوف قاعدة فاضية في مجلده).
    /// </summary>
    public string DatabasePathText => AllamErp.Infrastructure.Security.DatabaseLocation.Describe();

    /// <summary>البيانات على SQL Server مش ملف محلي؟</summary>
    public bool IsServerDatabase => AllamErp.Infrastructure.Security.DatabaseLocation.IsServerDatabase;

    /// <summary>المجلد الافتراضي اللي خدمة النسخ بتستخدمه فعلًا — بيتقرأ منها عند التحميل.</summary>
    private string defaultBackupFolder = string.Empty;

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
    [ObservableProperty] private string companyName = string.Empty;
    [ObservableProperty] private string commercialRegNo = string.Empty;
    [ObservableProperty] private string taxNo = string.Empty;
    [ObservableProperty] private string phone = string.Empty;
    [ObservableProperty] private string email = string.Empty;
    [ObservableProperty] private string address = string.Empty;
    [ObservableProperty] private string website = string.Empty;
    [ObservableProperty] private string manager = string.Empty;
    [ObservableProperty] private string currency = "ج.م";

    /// <summary>
    /// سطر الإصدار: الرقم من الـbuild نفسه (Directory.Build.props → AssemblyInformationalVersion)
    /// بدل ما يتكتب بالإيد — «إصدار 5.0» كان بيكدب على 2.0.1 اللي الشريط بيعرضه.
    /// </summary>
    public string VersionLine => $"إصدار {AllamErp.Infrastructure.Services.UpdateService.CurrentVersion} · ترخيص تجاري";

    [ObservableProperty] private string fiscalStart = "01/01";
    [ObservableProperty] private string valuationMethod = "متوسط التكلفة المرجح";
    [ObservableProperty] private string vatRate = "14";
    [ObservableProperty] private string backupFolder = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string lastBackupLabel = "لا توجد نسخة بعد";
    [ObservableProperty] private string lastBackupSize = "—";
    [ObservableProperty] private string lastBackupPlace = "—";
    [ObservableProperty] private string licenseLine = "غير مفعّل";
    [ObservableProperty] private string licenseExpiry = "—";
    [ObservableProperty] private bool isDarkTheme;
    [ObservableProperty] private bool isBackingUp;
    [ObservableProperty] private string backupStateLabel = "لا توجد نسخة بعد";
    [ObservableProperty] private string backupStateGlyph = "\uE783";
    [ObservableProperty] private string backupFolderPath = string.Empty;
    [ObservableProperty] private bool isRestoring;
    [ObservableProperty] private string restoreStatus = string.Empty;

    public SettingsViewModel(SettingsService settings, BackupService backups, RestoreService restore, ILicenseService license, IAppDbContext db)
    {
        _settings = settings;
        _backups = backups;
        _restore = restore;
        _license = license;
        _db = db;
        IsDarkTheme = ThemeService.IsDark;

        // مقفول افتراضيًا: بنقرا الحالة من الريجستري من غير ما نكتبها تاني أثناء التحميل.
        _suppressStartupWrite = true;
        StartWithWindows = StartupRegistration.IsEnabled;
        _suppressStartupWrite = false;
    }

    private bool _suppressStartupWrite;

    /// <summary>فتح البرنامج مع تشغيل ويندوز — مقفول افتراضيًا ومتحكم فيه من هنا بس.</summary>
    [ObservableProperty] private bool startWithWindows;

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_suppressStartupWrite) return;
        StartupRegistration.Set(value);
    }

    public ObservableCollection<UserRowItem> Users { get; } = new();
    public ObservableCollection<BackupRowItem> Backups { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            CompanyName = await _settings.GetAsync(SettingKeys.CompanyName) ?? "علم تكستايل";
            CommercialRegNo = await _settings.GetAsync(SettingKeys.CompanyCommercialRegNo) ?? string.Empty;
            TaxNo = await _settings.GetAsync(SettingKeys.CompanyTaxNo) ?? string.Empty;
            Phone = await _settings.GetAsync(SettingKeys.CompanyPhone) ?? string.Empty;
            Email = await _settings.GetAsync(SettingKeys.CompanyEmail) ?? string.Empty;
            Address = await _settings.GetAsync(SettingKeys.CompanyAddress) ?? string.Empty;
            Website = await _settings.GetAsync(SettingKeys.CompanyWebsite) ?? string.Empty;
            Manager = await _settings.GetAsync(SettingKeys.CompanyManager) ?? string.Empty;
            Currency = await _settings.GetAsync(SettingKeys.CurrencySymbol) ?? "ج.م";
            var startMonth = await _settings.GetAsync(SettingKeys.FiscalYearStartMonth);
            // إعداد مخزون تالف (نص مش رقم) كان بيفصل الشاشة عند التحميل.
            FiscalStart = int.TryParse(startMonth, NumberStyles.Integer, CultureInfo.InvariantCulture, out var startMonthNo)
                && startMonthNo is >= 1 and <= 12
                    ? $"01/{startMonthNo:00}"
                    : "01/01";
            ValuationMethod = await _settings.GetAsync(SettingKeys.InventoryValuationMethod) ?? "متوسط التكلفة المرجح";
            VatRate = (await _settings.DefaultVatRateAsync()).ToString("N0", CultureInfo.InvariantCulture);
            try { defaultBackupFolder = await _backups.EffectiveFolderAsync(); }
            catch (Exception) { defaultBackupFolder = string.Empty; }   // مفيش مصدر قاعدة متاح: بنرجع للافتراضي
            BackupFolder = await _settings.GetAsync(SettingKeys.BackupFolder) ?? string.Empty;
            BackupFolderPath = EffectiveBackupFolder();

            var users = await (
                from user in _db.Users
                join role in _db.Roles on user.RoleId equals role.Id into roles
                from role in roles.DefaultIfEmpty()
                orderby user.Id
                select new { user.FullName, user.UserName, RoleName = role == null ? "—" : (role.NameAr == "" ? role.Name : role.NameAr), user.LastLoginAt, user.IsActive })
                .ToListAsync();
            Users.Clear();
            foreach (var user in users)
            {
                Users.Add(new UserRowItem(user.FullName, user.UserName, user.RoleName,
                    user.LastLoginAt is { } at ? at.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture) : "لم يدخل بعد",
                    user.IsActive));
            }

            var history = await _backups.HistoryAsync();
            Backups.Clear();
            foreach (var log in history.OrderByDescending(x => x.At).Take(6)) Backups.Add(new BackupRowItem(log));
            // آخر «نسخة ناجحة» مش آخر «محاولة»: المحاولة الفاشلة بتتسجل بحجم صفر،
            // فكان الكارت بيعرض «الحجم ٠.٠ م.ب» وهو في الحقيقة فشل مش نسخة.
            var last = AllamErp.Infrastructure.Backup.BackupHealthService.LastSuccessful(history);
            if (last is not null)
            {
                LastBackupLabel = last.At.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
                LastBackupSize = ArFormat.Isolate(SizeLabels.SizeLabel(last.SizeBytes, last.FilePath));
                LastBackupPlace = last.FilePath;
            }
            else
            {
                LastBackupLabel = "لا توجد نسخة ناجحة بعد";
                LastBackupSize = "—";
                LastBackupPlace = "—";
            }

            var info = await _license.GetStoredLicenseAsync();
            if (info is null)
            {
                LicenseLine = "غير مفعّل — نسخة تجريبية";
                LicenseExpiry = "—";
            }
            else
            {
                LicenseLine = info.CustomerName ?? "مرخّص";
                LicenseExpiry = $"ساري حتى {info.ExpiresAt:dd/MM/yyyy}";
            }
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ReloadAsync() => await LoadAsync();

    [RelayCommand]
    private async Task SaveAsync()
    {
        await _settings.SetAsync(SettingKeys.CompanyName, CompanyName);
        await _settings.SetAsync(SettingKeys.CompanyCommercialRegNo, CommercialRegNo);
        await _settings.SetAsync(SettingKeys.CompanyTaxNo, TaxNo);
        await _settings.SetAsync(SettingKeys.CompanyPhone, Phone);
        await _settings.SetAsync(SettingKeys.CompanyEmail, Email);
        await _settings.SetAsync(SettingKeys.CompanyAddress, Address);
        await _settings.SetAsync(SettingKeys.CompanyWebsite, Website);
        await _settings.SetAsync(SettingKeys.CompanyManager, Manager);
        await _settings.SetAsync(SettingKeys.CurrencySymbol, Currency);
        // نسبة الضريبة الافتراضية: لو مش رقم، الشاشة كانت بتقول «تم الحفظ» والنسبة مش بتتحفظ.
        if (string.IsNullOrWhiteSpace(VatRate) ||
            !AllamErp.Shared.ArabicInput.TryNumber(VatRate, out var vat) || vat < 0m || vat > 100m)
        {
            StatusMessage = "نسبة الضريبة لازم تكون رقم من 0 لـ 100 — مفيش حاجة اتحفظت.";
            return;
        }

        await _settings.SetAsync(SettingKeys.BackupFolder, BackupFolder);
        // سطر «المسار الفعلي» لازم يتحدّث مع الحفظ، وإلا يفضل شايل المسار القديم.
        BackupFolderPath = EffectiveBackupFolderPath();
        await _settings.SetAsync(SettingKeys.DefaultVatRatePct, vat.ToString(CultureInfo.InvariantCulture));

        StatusMessage = $"تم الحفظ {DateTime.Now:HH:mm}";
    }

    [RelayCommand]
    private async Task BackupNowAsync()
    {
        if (IsBackingUp) return;
        IsBackingUp = true;
        BackupStateLabel = "جاري إنشاء النسخة...";
        BackupStateGlyph = "\uE895";
        try
        {
            var folder = EffectiveBackupFolder();
            BackupFolderPath = folder;
            var result = await _backups.BackupAsync(folder, "manual");
            // المسار الفعلي = مكان الملف اللي اتكتب فعلًا (لو الخدمة رجّعت ملف) أو المجلد المستخدم.
            if (result.IsSuccess)
                BackupFolderPath = System.IO.Directory.Exists(result.Value)
                    ? result.Value
                    : (System.IO.Path.GetDirectoryName(result.Value) is { Length: > 0 } written ? written : folder);
            StatusMessage = result.IsSuccess
                ? $"تم إنشاء النسخة الاحتياطية في: {result.Value}"
                : $"فشلت النسخة الاحتياطية في المجلد «{folder}»: {result.Error?.Message ?? "سبب غير معروف"}";
            BackupStateGlyph = result.IsSuccess ? "\uE73E" : "\uE711";
            BackupStateLabel = result.IsSuccess
                ? $"آخر نسخة {DateTime.Now:HH:mm} — تمت بنجاح"
                : $"فشلت النسخة — {result.Error?.Message ?? "راجع الرسالة"}";
        }
        finally
        {
            IsBackingUp = false;
        }

        await LoadAsync();
        if (LastBackupLabel != "لا توجد نسخة بعد")
        {
            BackupStateLabel = $"✓ آخر نسخة {LastBackupLabel} — {LastBackupSize}";
            BackupStateGlyph = "\uE73E";
        }
    }

    /// <summary>البند ٢٠٠: الوضع الليلي في الإعدادات لازم يطابق زر الهيدر في نفس اللحظة.</summary>
    public bool IsLightTheme => !IsDarkTheme;

    public void SyncTheme(bool dark) => IsDarkTheme = dark;

    partial void OnIsDarkThemeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsLightTheme));
        if (ThemeService.IsDark == value) return;
        ThemeService.Apply(value);
    }

    [RelayCommand]
    private void ApplyTheme(string mode)
    {
        var dark = mode == "dark";
        ThemeService.Apply(dark);
        IsDarkTheme = dark;
    }

    /// <summary>
    /// استعادة نسخة احتياطية: بتأكيد صريح، ونسخة أمان تلقائية قبلها (RestoreService بيعملها بنفسه)،
    /// وبعد النجاح البرنامج بيقفل عشان القاعدة تتفتح من جديد.
    /// </summary>
    [RelayCommand]
    private async Task RestoreNowAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختار ملف النسخة الاحتياطية",
            Filter = "نسخة احتياطية (*.bak;*.db;*.enc)|*.bak;*.db;*.enc|كل الملفات (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog() != true) return;

        var confirm = System.Windows.MessageBox.Show(
            "هيتم استبدال كل البيانات الحالية ببيانات النسخة:\n" + dlg.FileName +
            "\n\nقبل الاستعادة هيتم أخذ نسخة أمان تلقائية.\nبعد الاستعادة البرنامج هيقفل، وتفتحه تاني.\n\nمتأكد؟",
            "استعادة نسخة احتياطية", System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        IsRestoring = true;
        RestoreStatus = "جاري الاستعادة...";
        try
        {
            var safety = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "safety");
            System.IO.Directory.CreateDirectory(safety);

            var result = await _restore.RestoreAsync(dlg.FileName, safety);

            // النسخة اتاخدت بكلمة سر نسخ مختلفة (جهاز تاني أو كلمة قديمة): بنسأل المستخدم ونجرب تاني.
            if (result.IsFailure && result.Error.Code == "restore.key")
            {
                var prompt = new AllamErp.Wpf.Views.PasswordPromptWindow("كلمة سر النسخة",
                    "النسخة دي مشفّرة بكلمة سر نسخ مختلفة. اكتب كلمة السر اللي كانت مسجلة وقت ما اتعملت النسخة.");
                prompt.Owner = System.Windows.Application.Current?.MainWindow;
                if (prompt.ShowDialog() == true)
                    result = await _restore.RestoreAsync(dlg.FileName, safety, prompt.Value);
            }

            if (result.IsFailure)
            {
                RestoreStatus = "الاستعادة ما تمتش: " + result.Error.Message;
                return;
            }

            RestoreStatus = $"اتعملت الاستعادة. نسخة الأمان: {result.Value}. البرنامج هيقفل الآن — افتحه تاني.";
            System.Windows.MessageBox.Show(RestoreStatus, "الاستعادة تمت", System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            System.Windows.Application.Current?.Shutdown();
        }
        finally
        {
            IsRestoring = false;
        }
    }

    /// <summary>
    /// فتح قسم إعدادات من جوه الشاشة نفسها — بيستخدم شل التنقل عشان ما الشاشة تحتاجش تعرف الشل.
    /// </summary>
    [RelayCommand]
    private void OpenSection(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key))
            AllamErp.Wpf.Navigation.ShellNavigation.Show(key);
    }

    /// <summary>مجلد النسخ الافتراضي: Documents\AllamERP\backups — قابل للكتابة دايمًا للمستخدم.</summary>
    public static string DefaultBackupFolder() =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "AllamERP", "backups");

    /// <summary>
    /// نفس المجلد اللي النسخة بتروح فيه، من غير ما يعمل أي مجلد على القرص.
    /// الافتراضي هنا لازم يطابق افتراضي BackupService (backups جنب ملف القاعدة) —
    /// قبل كده الشاشة كانت تقول Documents والنسخ التلقائي بيروح جنب القاعدة.
    /// </summary>
    private string EffectiveBackupFolderPath()
    {
        if (!string.IsNullOrWhiteSpace(BackupFolder)) return BackupFolder.Trim();
        return string.IsNullOrWhiteSpace(defaultBackupFolder) ? DefaultBackupFolder() : defaultBackupFolder;
    }

    /// <summary>أي تغيير في خانة المجلد بيحدّث سطر «المسار الفعلي» في نفس اللحظة.</summary>
    partial void OnBackupFolderChanged(string value) => BackupFolderPath = EffectiveBackupFolderPath();

    /// <summary>
    /// المجلد اللي النسخة بتتحفظ فيه فعلًا: اللي المستخدم كتبه، أو الافتراضي لو فاضي.
    /// بيتعمل لو مش موجود، ولو مش قابل للكتابة الرسالة بتظهر للمستخدم بدل فشل صامت.
    /// </summary>
    private string EffectiveBackupFolder()
    {
        var folder = EffectiveBackupFolderPath();
        try
        {
            System.IO.Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            StatusMessage = $"مجلد النسخ «{folder}» مش قابل للكتابة: {ex.Message}";
        }
        return folder;
    }

    /// <summary>فتح مجلد النسخ في المستكشف عشان المستخدم يشوف الملفات بنفسه.</summary>
    [RelayCommand]
    private void OpenBackupFolder()
    {
        var folder = EffectiveBackupFolder();
        BackupFolderPath = folder;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            StatusMessage = $"مش قادر أفتح المجلد «{folder}»: {ex.Message}";
        }
    }
}

/// <summary>تنسيق حجم الملف بوحدة مقروءة — مشترك بين كارت آخر نسخة وجدول النسخ.</summary>
internal static class SizeLabels
{
    /// <summary>
    /// حجم مقروء بالوحدة المناسبة: أقل من ميجا بيتكتب ك.ب بدل «0.0 م.ب»،
    /// والصفوف القديمة اللي اتسجلت بحجم صفر بنقرا حجم الملف من القرص بدل ما نقول صفر.
    /// </summary>
    internal static string SizeLabel(long bytes, string? filePath)
    {
        if (bytes <= 0 && !string.IsNullOrWhiteSpace(filePath))
        {
            try { if (System.IO.File.Exists(filePath)) bytes = new System.IO.FileInfo(filePath).Length; }
            catch { /* الملف مقفول أو مش موجود — بنرجع للصفر */ }
        }

        // نفس الدالة اللي شاشة حالة النظام بتستخدمها — وحدة واحدة، وأرقام واحدة.
        return AllamErp.Shared.ByteSizeFormat.Human(bytes);
    }
}
