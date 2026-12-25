using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة شيتات تشغيل DTF.</summary>
public sealed class DtfSheets : IScreenRegistration
{
    public string Key => "DtfSheets";

    public Type ViewType => typeof(DtfSheetsView);
}
