using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Purchases.</summary>
public sealed class PurchasesScreen : IScreenRegistration
{
    public string Key => "Purchases";

    public Type ViewType => typeof(PurchasesView);

    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
        new ScreenSnapshotVariant("laptop", new[] { "--width", "1093", "--height", "614" }),
        new ScreenSnapshotVariant("small", new[] { "--width", "1280", "--height", "720" })
    };
}
