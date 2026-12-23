using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة تبادل البيانات (بنك، محاسب، تحصيل، متجر).</summary>
public sealed class DataExchangeScreen : IScreenRegistration
{
    public string Key => "DataExchange";

    public Type ViewType => typeof(DataExchangeView);
}
