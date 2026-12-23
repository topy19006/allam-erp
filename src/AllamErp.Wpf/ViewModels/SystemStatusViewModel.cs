using System.Collections.ObjectModel;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف في شاشة حالة النظام.</summary>
public sealed record StatusRow(string Area, string Title, string Value, string Status, string Hint)
{
    public bool IsProblem => Status is "warn" or "fail";
    public string Tone => Status switch { "fail" => "danger", "warn" => "warning", _ => "success" };
}

/// <summary>
/// شاشة حالة النظام (بند ١٧٢): إصدار البرنامج والقاعدة، آخر نسخة احتياطية، حجم القاعدة،
/// آخر ١٠ أخطاء، الترخيص، الأداء — وزرار «في مشكلة» بيجمع ملف الدعم من نفس الشاشة.
/// </summary>
public sealed partial class SystemStatusViewModel : ObservableObject
{
    private readonly SystemStatusService _status;
    private readonly MaintenanceService _maintenance;
    private readonly VersionHistoryService _versions;
    private readonly SupportBundleService _bundle;
    private readonly IActivityTrail _trail;
    private readonly AllamErp.Application.Abstractions.ICurrentUser _user;
    private readonly AllamErp.Application.Abstractions.IAppDbContext _db;
    private readonly AllamErp.Application.Abstractions.IPasswordHasher _hasher;
    private readonly DemoDataService _demo;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string headline = "بيتحمّل…";
    [ObservableProperty] private string version = string.Empty;
    [ObservableProperty] private string maintenanceNotes = string.Empty;
    [ObservableProperty] private string rollbackPlan = string.Empty;
    [ObservableProperty] private string bundleMessage = string.Empty;

    public ObservableCollection<StatusRow> Rows { get; } = new();
    public ObservableCollection<string> Errors { get; } = new();

    public SystemStatusViewModel(SystemStatusService status, MaintenanceService maintenance,
        VersionHistoryService versions, SupportBundleService bundle, IActivityTrail trail, ICurrentUser user,
        AllamErp.Application.Abstractions.IAppDbContext db,
        AllamErp.Application.Abstractions.IPasswordHasher hasher, DemoDataService demo)
    {
        _status = status;
        _maintenance = maintenance;
        _versions = versions;
        _bundle = bundle;
        _trail = trail;
        _user = user;
        _db = db;
        _hasher = hasher;
        _demo = demo;
        TrainingState = AllamErp.Wpf.Services.TrainingMode.Describe();
    }

    /// <summary>وضع التدريب: قاعدة تجريبية منفصلة، والتبديل بكلمة مرور المدير (بند ٢٠٠).</summary>
    [ObservableProperty] private string trainingState = string.Empty;

    [ObservableProperty] private string trainingMessage = string.Empty;

    public bool IsTraining => AllamErp.Wpf.Services.TrainingMode.IsEnabled;

    /// <summary>بيفتح/يقفل وضع التدريب بعد تأكيد كلمة المرور، وبعدها يعيد تشغيل البرنامج.</summary>
    [RelayCommand]
    private async Task ToggleTrainingAsync()
    {
        var enabling = !AllamErp.Wpf.Services.TrainingMode.IsEnabled;

        var prompt = new AllamErp.Wpf.Views.PasswordPromptWindow(
            enabling ? "فتح وضع التدريب" : "الرجوع لقاعدة الشغل",
            enabling
                ? "البرنامج هيفتح على قاعدة تجريبية منفصلة. اكتب كلمة مرورك للمتابعة."
                : "هرجع أفتح قاعدة الشغل الحقيقية. اكتب كلمة مرورك للمتابعة.");

        prompt.Owner = System.Windows.Application.Current?.MainWindow;
        if (prompt.ShowDialog() != true) return;

        if (!await PasswordOkAsync(prompt.Value))
        {
            prompt.ShowError("كلمة المرور غلط");
            return;
        }

        if (enabling) AllamErp.Wpf.Services.TrainingMode.Enable();
        else AllamErp.Wpf.Services.TrainingMode.Disable();

        TrainingMessage = enabling
            ? "اتفتح وضع التدريب — البرنامج هيعيد التشغيل على القاعدة التجريبية"
            : "اتقفل وضع التدريب — البرنامج هيعيد التشغيل على قاعدة الشغل";

        await Task.Delay(600);
        AllamErp.Wpf.Services.TrainingMode.Restart();
    }

    /// <summary>بيتحقق من كلمة مرور المستخدم الحالي — مش كلمة مرور محفوظة في الشاشة.</summary>
    private async Task<bool> PasswordOkAsync(string password)
    {
        if (_user.UserId is not int userId) return false;

        var hash = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .FirstOrDefaultAsync(_db.Users.Where(u => u.Id == userId)
                .Select(u => u.PasswordHash));

        return !string.IsNullOrWhiteSpace(hash) && _hasher.Verify(password, hash);
    }

    /// <summary>بيولّد بيانات التدريب (٥٠ عميل، ٢٠٠ صنف، ٣٠٠ أمر) في القاعدة المفتوحة حاليًا.</summary>
    [RelayCommand]
    private async Task SeedDemoAsync()
    {
        var result = await _demo.SeedAsync();
        TrainingMessage = result.IsSuccess
            ? result.Value.Summary
            : FriendlyErrors.Message(new InvalidOperationException(result.Error.Message), "SystemStatus");
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var status = await _status.BuildAsync();
            Version = status.Version;
            Headline = status.Headline;

            Rows.Clear();
            foreach (var item in status.Items)
                Rows.Add(new StatusRow(item.Area, item.Title, item.Value, item.Status, item.Hint ?? string.Empty));

            Errors.Clear();
            foreach (var error in status.LastErrors) Errors.Add(error);
        }
        catch (Exception ex)
        {
            Headline = FriendlyErrors.Message(ex, "SystemStatus");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>تشغيل الصيانة الآن: فحص الصحة + الفهارس + النسخة المستحقة.</summary>
    [RelayCommand]
    private async Task RunMaintenanceAsync()
    {
        var report = await _maintenance.RunStartupAsync();
        var daily = await _maintenance.RunDailyAsync();
        MaintenanceNotes = string.Join(" · ", report.Notes.Concat(daily.Notes).Distinct());
        if (string.IsNullOrWhiteSpace(MaintenanceNotes)) MaintenanceNotes = "مفيش أعمال صيانة مطلوبة";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ShowRollbackAsync()
    {
        var plan = await _versions.RollbackPlanAsync();
        RollbackPlan = plan.IsSuccess ? plan.Value : plan.Error.Message;
    }

    /// <summary>ملف «في مشكلة» من نفس الشاشة (بند ١٧٣).</summary>
    [RelayCommand]
    private async Task BuildBundleAsync()
    {
        _trail.Record("بناء ملف دعم من شاشة حالة النظام");
        var folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "support");
        var result = await _bundle.BuildAsync(new SupportBundleRequest("SystemStatus"), folder);
        BundleMessage = result.IsSuccess
            ? $"ملف الدعم جاهز: {result.Value.Path}"
            : FriendlyErrors.Describe(new InvalidOperationException(result.Error.Message), "SystemStatus").Display;
    }
}
