using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أرباح الأقسام — كل قسم مركز ربح قائم بذاته.</summary>
public sealed class DepartmentProfitsScreen : IScreenRegistration
{
    public string Key => "DepartmentProfits";

    public Type ViewType => typeof(DepartmentProfitsView);
}
