using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ProductionLog.</summary>
public sealed class ProductionLogScreen : IScreenRegistration
{
    public string Key => "ProductionLog";

    public Type ViewType => typeof(ProductionLogView);

    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
            new ScreenSnapshotVariant("analytics", new[] { "--analytics" }),
            new ScreenSnapshotVariant("batch", new[] { "--batch" })
    };
}
