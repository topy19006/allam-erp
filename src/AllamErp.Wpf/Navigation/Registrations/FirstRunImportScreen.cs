using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة FirstRunImport — استيراد العملاء والموردين والأصناف والأرصدة (بند ١٨٤).</summary>
public sealed class FirstRunImportScreen : IScreenRegistration
{
    public string Key => "FirstRunImport";

    public Type ViewType => typeof(FirstRunImportView);
}
