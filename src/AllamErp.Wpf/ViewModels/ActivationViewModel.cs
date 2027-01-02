using AllamErp.Application.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public partial class ActivationViewModel : ObservableObject
{
    private readonly ILicenseService _license;

    [ObservableProperty] private string machineId;
    [ObservableProperty] private string code = string.Empty;
    [ObservableProperty] private string serial = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string? expiryText;
    [ObservableProperty] private string licenseStateText = "بيتم التحقق…";
    [ObservableProperty] private string licenseDetail = string.Empty;
    [ObservableProperty] private string serialStateText = "مفيش سيريال سحابي على الجهاز";
    [ObservableProperty] private string serialDetail = string.Empty;
    [ObservableProperty] private bool isBusy;

    /// <summary>
    /// شريط التقدّم في كارت الحالة: بيتحسب من أيام الترخيص الحقيقية.
    /// لو مفيش أيام (مفيش ترخيص/انتهى) بيختفي — مش بيتقفل على نسبة ثابتة.
    /// </summary>
    [ObservableProperty] private int daysLeft;
    [ObservableProperty] private int totalDays;
    [ObservableProperty] private double progressPercent;
    [ObservableProperty] private bool showProgress;

    /// <summary>إصدار البرنامج من الأسمبلي — مش رقم مكتوب في XAML.</summary>
    public string VersionLabel => AllamErp.Wpf.Services.AppVersion.Label;

    /// <summary>
    /// سطر عدد الأجهزة في كارت «خطة الترخيص». الرقم **من السيرفر** (المالك بيحدده لكل سيريال
    /// من ١ لـ٢٠)، مش من الخطة ومش رقم مكتوب هنا. لو السيرفر مارجّعش (نسخة قديمة أو أوفلاين)
    /// بنقولها صريح بدل ما نخترع رقم — قبل كده كان مكتوب «٥ أجهزة» ثابت لكل العملاء.
    /// </summary>
    /// <summary>
    /// السطر الكبير في كارت «خطة الترخيص»: اسم الخطة **من السيرفر** (نفس اللي المالك أصدره).
    /// قبل كده كان «4,800 ج.م سنوي» مكتوب بالإيد، فعميل على ٣٠ يوم أو ربع سنوي كان بيشوف
    /// سعر ومدة مش بتاعته. مفيش سعر هنا خالص: السعر مش في رد السيرفر، واختراعه أسوأ من سكوته.
    /// </summary>
    public string PlanTitleText
        => _license.CloudSummary?.Plan switch
        {
            "daily" => "يومي",
            "monthly" => "30 يوم",
            "quarterly" => "ربع سنوي",
            "annual" => "سنوي",
            "perpetual" => "دائم — من غير تجديد",
            _ => "خطة الترخيص"
        };

    public string PlanDevicesText
        => _license.CloudSummary?.MaxDevices is int devices && devices > 0
            ? $"اشتراك سنوي — {devices} أجهزة"
            : "عدد الأجهزة حسب السيريال";

    public ActivationViewModel(ILicenseService license)
    {
        _license = license;
        machineId = license.MachineId;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    private async Task LoadAsync()
    {
        var stored = await _license.GetStoredLicenseAsync();
        LoadSerialState();

        if (stored is null)
        {
            StatusMessage = _license.ReadOnlyReason
                            ?? "لا يوجد ترخيص مسجل على هذا الجهاز. فعّل بسيريال من المالك، أو استورد ملف .lic.";
            ExpiryText = null;
            LicenseStateText = _license.TrialDaysLeft is { } left ? $"نسخة تجريبية — باقي {left} يوم" : "مفيش ترخيص مسجل";
            LicenseDetail = _license.TrialDaysLeft is { } days
                ? $"البرنامج شغال تجربة {days} يوم كاملة المزايا. بعد كده بيبقى قراءة وطباعة بس. ابعت كود الجهاز للمالك لتفعيله."
                : "التجربة خلصت. البرنامج في وضع القراءة فقط — فعّله بكود أو سيريال من المالك.";

            // التجربة: الباقي من الخدمة، والإجمالي هو طول التجربة نفسه (مش رقم مخترع).
            SetProgress(_license.TrialDaysLeft, AllamErp.Infrastructure.Licensing.LicenseService.TrialDays);
            return;
        }

        var expired = stored.IsExpired(DateTime.UtcNow);
        ExpiryText = $"صالح حتى {stored.ExpiresAt:dd/MM/yyyy}";
        LicenseStateText = expired ? "الترخيص منتهي" : "الترخيص ساري";
        LicenseDetail = expired
            ? "البرنامج في وضع القراءة فقط، والتصدير والنسخ الاحتياطي متاحان."
            : "الترخيص مربوط بالجهاز ده ومش بيتنقل لغيره.";
        StatusMessage = _license.ReadOnlyReason ?? (expired
            ? "انتهت صلاحية الترخيص — البرنامج في وضع القراءة فقط، والتصدير والنسخ الاحتياطي متاحان."
            : "الترخيص ساري على هذا الجهاز.");

        // الترخيص: الباقي من تاريخ الانتهاء، والإجمالي من مدة الترخيص نفسها (إصدار ← انتهاء).
        SetProgress(
            (int)Math.Floor((stored.ExpiresAt - DateTime.UtcNow).TotalDays),
            (int)Math.Round((stored.ExpiresAt - stored.IssuedAt).TotalDays));
    }

    /// <summary>
    /// بيضبط شريط التقدّم من أرقام حقيقية. الشريط بيختفي لو مفيش أيام متبقية
    /// أو مدة غير معروفة — عرض شريط ثابت على شاشة ترخيص = رقم مزيّف.
    /// </summary>
    private void SetProgress(int? left, int total)
    {
        DaysLeft = left ?? 0;
        TotalDays = total;

        var known = left is > 0 && total > 0;
        ShowProgress = known;
        ProgressPercent = known ? Math.Clamp(DaysLeft * 100d / TotalDays, 0d, 100d) : 0d;
    }

    /// <summary>ملخص السيريال السحابي: الحالة وآخر اتصال بالسيرفر والمهلة.</summary>
    private void LoadSerialState()
    {
        OnPropertyChanged(nameof(PlanDevicesText));
        OnPropertyChanged(nameof(PlanTitleText));
        var summary = _license.CloudSummary;
        if (summary is null)
        {
            // جهاز جديد مستعيد من نسخة: السيريال موجود في القاعدة كمعلومة، بنعبّيه تلقائيًا
            // وبنسيب للمستخدم دوسة واحدة — التفعيل نفسه بيتم على السيرفر.
            var remembered = _license.StoredSerialAsync().GetAwaiter().GetResult();
            if (!string.IsNullOrWhiteSpace(remembered))
            {
                Serial = remembered!;
                SerialStateText = $"سيريال النسخة المستعادة: {remembered}";
                SerialDetail = "الجهاز ده لسه مش مفعّل. اضغط «تفعيل أونلاين» مرة واحدة، والسيرفر هيأكد إن فيه مكان للجهاز.";
                return;
            }

            SerialStateText = "مفيش سيريال سحابي على الجهاز";
            SerialDetail = "لو المالك بعتلك سيريال (ALLAM-XXXX-XXXX-XXXX)، اكتبه فوق واضغط «تفعيل أونلاين».";
            return;
        }

        Serial = summary.Serial;
        var status = summary.Status switch
        {
            "active" => "ساري",
            "revoked" => "ملغي",
            "suspended" => "موقوف مؤقتًا",
            "expired" => "منتهي",
            _ => summary.Status
        };

        SerialStateText = $"السيريال {summary.Serial} — {status}";
        var lastCheck = summary.LastCheckUtc is { } at
            ? $"آخر اتصال بالسيرفر: {at.ToLocalTime():dd/MM/yyyy HH:mm}"
            : "لسه ما اتصلش بالسيرفر";
        SerialDetail = $"{lastCheck} · مسموح تشتغل من غير نت {summary.GraceDays} يوم بعد آخر اتصال"
                       + (summary.CustomerName is { Length: > 0 } name ? $" · {name}" : string.Empty);
    }

    /// <summary>بيكتب بصمة الجهاز في الحافظة عشان العميل يبعتها للمالك بسهولة.</summary>
    [RelayCommand]
    private void CopyMachineId()
    {
        try
        {
            System.Windows.Clipboard.SetText(MachineId);
            StatusMessage = "اتنسخت بصمة الجهاز — ابعتها للمالك وهو هيبعتلك السيريال.";
        }
        catch (Exception)
        {
            StatusMessage = "مش قادر أنسخ. اكتب البصمة بإيدك.";
        }
    }

    /// <summary>تفعيل بالسيريال السحابي: بيسأل السيرفر، بيتحقق من التوقيع أوفلاين، ويخزن.</summary>
    [RelayCommand]
    private async Task ActivateSerialAsync()
    {
        if (string.IsNullOrWhiteSpace(Serial))
        {
            StatusMessage = "اكتب السيريال الأول (زي ALLAM-7K3M-9QRT-2WXZ).";
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _license.ActivateSerialAsync(Serial.Trim());
            StatusMessage = result.IsSuccess
                ? $"تم تفعيل السيريال. صالح حتى {result.Value.ExpiresAt:dd/MM/yyyy}."
                : result.Error.Message;
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>فحص فوري مع السيرفر (بيجيب التمديد أو بيقول إن السيريال اتلغى).</summary>
    [RelayCommand]
    private async Task CheckSerialAsync()
    {
        IsBusy = true;
        try
        {
            var result = await _license.RefreshCloudAsync();
            StatusMessage = result.IsSuccess
                ? "تم الفحص مع السيرفر — الترخيص محدّث."
                : result.Error.Message;
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>تفعيل بالكود المكتوب — بيتحقق أوفلاين ومربوط بالجهاز.</summary>
    [RelayCommand]
    private async Task ActivateAsync()
    {
        if (string.IsNullOrWhiteSpace(Code))
        {
            StatusMessage = "اكتب كود التفعيل الأول.";
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _license.ActivateAsync(Code.Trim());
            StatusMessage = result.IsSuccess ? "تم تفعيل البرنامج بالكود." : result.Error.Message;
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>واتساب المالك برسالة جاهزة فيها كود الجهاز.</summary>
    [RelayCommand]
    private void ContactOwner()
    {
        try
        {
            var message = $"محتاج تفعيل علام تكستايل.\nكود الجهاز: {MachineId}\nحالة الترخيص: {LicenseStateText}";
            var text = Uri.EscapeDataString(message);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                $"https://wa.me/{PricingViewModel.OwnerWhatsApp}?text={text}") { UseShellExecute = true });
        }
        catch (Exception)
        {
            StatusMessage = "مش قادر أفتح واتساب. ابعت كود الجهاز للمالك على 01012379950.";
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "اختر ملف الترخيص",
            Filter = "ملف ترخيص (*.lic)|*.lic|كل الملفات (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        IsBusy = true;
        try
        {
            var result = await _license.ImportAsync(dialog.FileName);
            StatusMessage = result.IsSuccess ? "تم تفعيل الترخيص بنجاح." : result.Error.Message;
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }
}
