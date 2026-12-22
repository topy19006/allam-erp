using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Dashboard.</summary>
public sealed class DashboardScreen : IScreenRegistration
{
    public string Key => "Dashboard";

    public Type ViewType => typeof(DashboardView);

    /// <summary>نسخة بالوضع الليلي عشان نتحقق إن الشاشة بتتلوّن فورًا.</summary>
    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
        new ScreenSnapshotVariant("dark", new[] { "--theme", "dark" })
    };
}
