using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة SilkJob.</summary>
public sealed class SilkJobScreen : IScreenRegistration
{
    public string Key => "SilkJob";

    public Type ViewType => typeof(SilkJobFormView);

    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
            new ScreenSnapshotVariant("loss", new[] { "--silk-price", "9.50" })
    };
}
