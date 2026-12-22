using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Production.</summary>
public sealed class ProductionScreen : IScreenRegistration
{
    public string Key => "Production";

    public Type ViewType => typeof(ProductionView);

    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
        new ScreenSnapshotVariant("laptop", new[] { "--width", "1093", "--height", "614", "--select-row" })
    };
}
