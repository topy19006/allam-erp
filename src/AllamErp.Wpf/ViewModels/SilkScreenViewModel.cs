using CommunityToolkit.Mvvm.ComponentModel;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// قسم السلك سكرين: ١٢ تبويب بترتيب النظام القديم (الحساب والتسعير ← التشغيل اليومي ←
/// الخامات والمعدات ← الصيانة). الحاسبة بتحمّل شاشتها الكاملة، والباقي بيتبني واحد واحد.
/// </summary>
public sealed partial class SilkScreenViewModel : ObservableObject
{
    [ObservableProperty] private int selectedTabIndex;

    public string Title => "السلك سكرين";
    public string Subtitle => "حاسبة التسعير · الأوامر · صالة التشغيل · الخامات والمعدات · الصيانة";
}
