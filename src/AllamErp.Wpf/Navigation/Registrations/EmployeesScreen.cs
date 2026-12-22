using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Employees.</summary>
public sealed class EmployeesScreen : IScreenRegistration
{
    public string Key => "Employees";

    public Type ViewType => typeof(EmployeesView);

    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
        new ScreenSnapshotVariant("laptop", new[] { "--width", "1000", "--height", "700", "--select-row" })
    };
}
