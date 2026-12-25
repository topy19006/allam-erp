using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Sewing — قسم الخياطة كقسم مستقل بأوامره وتكلفته وربحه.</summary>
public sealed class SewingScreen : IScreenRegistration
{
    public string Key => "Sewing";

    public Type ViewType => typeof(SewingView);

    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
        new ScreenSnapshotVariant("laptop", new[] { "--width", "1280", "--height", "800" })
    };
}
