using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Users (المستخدمون والـPIN ومحاولات الدخول).</summary>
public sealed class UsersScreen : IScreenRegistration
{
    public string Key => "Users";

    public Type ViewType => typeof(UsersView);
}
