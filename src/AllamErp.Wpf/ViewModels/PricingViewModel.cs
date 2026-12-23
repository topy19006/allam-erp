using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// شاشة الأسعار جوه البرنامج (زي شاشة المثبّت بالظبط).
/// الأرقام من قرارات الترخيص: يومي ٦٠ · ٣٠ يوم ٦٠٠ · ربع سنوي ١٥٠٠ · سنوي ٤٨٠٠ · دائم ١٢٠٠٠،
/// كلها بالجنيه وقبل ضريبة ١٤٪. الطلب والدفع على واتساب مع المالك.
/// </summary>
public partial class PricingViewModel : ObservableObject
{
    /// <summary>رقم المالك اللي الطلبات بتوصله.</summary>
    public const string OwnerWhatsApp = "201012379950";

    public sealed record Plan(string Name, string Duration, string Price, string Note, bool Highlighted);

    public IReadOnlyList<Plan> Plans { get; } = new List<Plan>
    {
        new("يومي", "يوم واحد", "٦٠", "للتجربة السريعة", false),
        new("٣٠ يوم", "شهر", "٦٠٠", "يعني ٢٠ في اليوم", false),
        new("ربع سنوي", "٣ شهور", "١٬٥٠٠", "يعني ٥٠٠ في الشهر", false),
        new("سنوي", "١٢ شهر", "٤٬٨٠٠", "يعني ٤٠٠ في الشهر", true),
        new("دائم", "مرة واحدة", "١٢٬٠٠٠", "من غير تجديد", false)
    };

    public string TrialTitle => "جرّب ١٤ يوم مجانًا";
    public string TrialNote => "من غير كارت ومن غير التزام · البرنامج بيفتح كامل، وبياناتك بتفضل زي ما هي لو اشتركت.";
    public string Footnote => "الأسعار بالجنيه المصري قبل ضريبة ١٤٪ · الترخيص مربوط بجهاز واحد · الطلب والدفع على واتساب مع المالك.";

    public sealed record Include(string Title, string Sub);

    public IReadOnlyList<Include> Included { get; } = new List<Include>
    {
        new("كل الشاشات", "من غير حدود"),
        new("كل التقارير", "وتحليلات المالك"),
        new("النسخ الاحتياطي", "نسخة يومية"),
        new("التحديثات", "مجانًا"),
        new("الدعم", "واتساب")
    };

    [RelayCommand]
    private void Order(Plan? plan)
    {
        var name = plan?.Name ?? "غير محددة";
        OpenWhatsApp($"عايز أشترك في علام تكستايل، خطة {name}.");
    }

    [RelayCommand]
    private void StartTrial() => OpenWhatsApp("عايز أبدأ التجربة المجانية ١٤ يوم في علام تكستايل.");

    internal static void OpenWhatsApp(string message)
    {
        try
        {
            var text = Uri.EscapeDataString(message);
            Process.Start(new ProcessStartInfo($"https://wa.me/{OwnerWhatsApp}?text={text}") { UseShellExecute = true });
        }
        catch
        {
            // المتصفح مش متاح — المستخدم يقدر يفتح واتساب بنفسه، الرقم ظاهر في الشاشة.
        }
    }
}
