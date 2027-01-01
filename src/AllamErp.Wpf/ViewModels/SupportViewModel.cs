using System.IO;
using System.Diagnostics;
using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using AllamErp.Wpf.Services;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// شاشة «في مشكلة»: بتجمع اللي الدعم محتاجه في مكان واحد (إصدار البرنامج، كود الجهاز، حالة الترخيص)
/// وتبعت رسالة واتساب جاهزة، أو تحفظ ملف الدعم (ZIP فيه سجل الأخطاء وآخر الخطوات وحالة النظام)
/// من غير أي بيانات عملاء أو فواتير أو أسعار.
/// </summary>
public partial class SupportViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveSupportFileCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly ILicenseService _license;
    private readonly IServiceScopeFactory _scopes;

    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool isBusy;

    public SupportViewModel(ILicenseService license, IServiceScopeFactory scopes)
    {
        _license = license;
        _scopes = scopes;
        MachineCode = license.MachineId;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadLicenseStateAsync);
    }

    public string MachineCode { get; }

    public string Version => ArFormat.Isolate(Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0") + " · win-x64";

    public string LicenseState { get; private set; } = "بيتم التحقق…";

    public string WhatsAppNumber => "01012379950";

    public string Body =>
        "اضغط «كلّم الدعم على واتساب»، والرسالة بتتكتب لوحدها فيها اللي محتاجينه. " +
        "لو النت مش متاح، احفظ ملف الدعم وابعته بعدين.";

    public string FileNote =>
        "ملف الدعم فيه سجل الأخطاء وإصدار ويندوز واسم الجهاز، من غير أي بيانات عملاء أو فواتير أو أسعار.";

    private async Task LoadLicenseStateAsync()
    {
        try
        {
            var stored = await _license.GetStoredLicenseAsync();
            LicenseState = stored is null
                ? "مفيش ترخيص مسجل"
                : stored.IsExpired(DateTime.UtcNow)
                    ? "الترخيص منتهي"
                    : $"ساري لحد {stored.ExpiresAt:dd/MM/yyyy}";
        }
        catch
        {
            LicenseState = "مش قادر أقرأ حالة الترخيص";
        }

        OnPropertyChanged(nameof(LicenseState));
    }

    /// <summary>رسالة واتساب جاهزة فيها كل اللي الدعم محتاجه من غير ما المستخدم يكتب حاجة.</summary>
    [RelayCommand]
    private void ContactSupport()
    {
        var message =
            "محتاج مساعدة في علام تكستايل." +
            $"\nإصدار البرنامج: {Version}" +
            $"\nكود الجهاز: {MachineCode}" +
            $"\nحالة الترخيص: {LicenseState}" +
            "\nالمشكلة: ";
        OpenWhatsApp(message);
    }

    /// <summary>ملف الدعم: نفس اللي بيتبعت في الرسالة + سجل الأخطاء وحالة النظام.</summary>
    [RelayCommand]
    private async Task SaveSupportFileAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "بيتم تجهيز ملف الدعم…";
        try
        {
            using var scope = _scopes.CreateScope();
            var bundle = scope.ServiceProvider.GetService(typeof(SupportBundleService)) as SupportBundleService;
            if (bundle is null)
            {
                StatusMessage = "مش قادر أجهّز ملف الدعم دلوقتي. جرّب تاني بعد شوية.";
                return;
            }

            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "support");
            var result = await bundle.BuildAsync(new SupportBundleRequest("Support", null, null), folder);
            StatusMessage = result.IsSuccess
                ? $"ملف الدعم جاهز: {result.Value.FileName} — ابعته على واتساب."
                : "تعذر تجهيز ملف الدعم: " + result.Error.Message;
        }
        catch (Exception)
        {
            StatusMessage = "حصلت مشكلة وأنا بجهّز ملف الدعم. جرّب تاني، أو كلّم الدعم على واتساب.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static void OpenWhatsApp(string message)
    {
        try
        {
            var text = Uri.EscapeDataString(message);
            Process.Start(new ProcessStartInfo($"https://wa.me/{PricingViewModel.OwnerWhatsApp}?text={text}") { UseShellExecute = true });
        }
        catch
        {
            // المتصفح مش متاح — الرقم ظاهر على الشاشة والمستخدم يفتح واتساب بنفسه.
        }
    }
}
