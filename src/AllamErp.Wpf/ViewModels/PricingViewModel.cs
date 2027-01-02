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
        new("يومي", "يوم واحد", "60", "للتجربة السريعة", false),
        new("30 يوم", "شهر", "600", "يعني 20 في اليوم", false),
        new("ربع سنوي", "3 شهور", "1,500", "يعني 500 في الشهر", false),
        new("سنوي", "12 شهر", "4,800", "يعني 400 في الشهر", true),
        new("دائم", "مرة واحدة", "12,000", "من غير تجديد", false)
    };

    public string TrialTitle => "جرّب 14 يوم مجانًا";
    public string TrialNote => "من غير كارت ومن غير التزام · البرنامج بيفتح كامل، وبياناتك بتفضل زي ما هي لو اشتركت.";
    public string Footnote => "الأسعار بالجنيه المصري قبل ضريبة 14٪ · عدد الأجهزة بيتحدد في السيريال اللي بيصدره المالك (من جهاز لـ20) · الطلب والدفع على واتساب مع المالك.";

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
    private void StartTrial() => OpenWhatsApp("عايز أبدأ التجربة المجانية 14 يوم في علام تكستايل.");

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
