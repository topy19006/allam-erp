using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة قيد اليومية (بند ١٤٤).</summary>
public sealed class JournalEntryScreen : IScreenRegistration
{
    public string Key => "JournalEntry";

    public Type ViewType => typeof(JournalEntryView);

    // لقطتين للبند ١٤٤: متوازن (أخضر والحفظ شغال) وغير متوازن (أحمر والحفظ مقفول).
    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
        new ScreenSnapshotVariant("balanced", new[] { "--journal-balanced" }),
        new ScreenSnapshotVariant("unbalanced", new[] { "--journal-unbalanced" })
    };
}
