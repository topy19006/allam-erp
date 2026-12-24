using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة GeneralLedgerView — قسم الحسابات.</summary>
public sealed class GeneralLedgerScreen : IScreenRegistration
{
    public string Key => "GeneralLedger";

    public Type ViewType => typeof(GeneralLedgerView);
}
