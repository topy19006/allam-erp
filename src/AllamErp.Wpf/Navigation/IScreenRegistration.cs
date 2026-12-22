namespace AllamErp.Wpf.Navigation;

/// <summary>
/// تسجيل شاشة واحدة: المفتاح اللي بيتنقل بيه + نوع الشاشة.
/// كل شاشة ليها ملف تسجيل لوحدها، فإضافة شاشة جديدة مش بتلمس أي ملف مشترك.
/// </summary>
public interface IScreenRegistration
{
    /// <summary>مفتاح التنقل، زي Dashboard أو Stock.</summary>
    string Key { get; }

    /// <summary>نوع الشاشة (UserControl).</summary>
    Type ViewType { get; }

    /// <summary>نسخ إضافية للقطة الشاشة (تاب أو حالة معينة)، زي analytics.</summary>
    IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => Array.Empty<ScreenSnapshotVariant>();
}

/// <summary>نسخة إضافية من الشاشة تترندر لوحدها في اللقطات.</summary>
public sealed record ScreenSnapshotVariant(string Suffix, string[] Args);
