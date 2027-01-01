using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Purchases.</summary>
public sealed class PurchasesScreen : IScreenRegistration
{
    public string Key => "Purchases";

    public Type ViewType => typeof(PurchasesView);

    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
        new ScreenSnapshotVariant("laptop", new[] { "--width", "1000", "--height", "700" }),
        new ScreenSnapshotVariant("small", new[] { "--width", "1280", "--height", "720" })
    };
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: HelpCatalog.cs (المصدر الرسمي).
    /// </summary>
    public const string ScreenTitle = "المشتريات";
}
