using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>
/// تسجيل شاشة أمر DTF. الأمر بيتعمل من جوه القسم نفسه (زرار «+ أمر DTF جديد» في لوحة القسم)،
/// والشاشة دي بتفتح أمر موجود كمان — مفيش شاشة أوامر مركزية بتعمل أوامر.
/// </summary>
public sealed class DtfOrder : IScreenRegistration
{
    public string Key => "DtfOrder";

    public Type ViewType => typeof(DtfOrderView);
}
