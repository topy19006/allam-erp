using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة موظف جديد/تعديل.</summary>
public sealed class EmployeeEditorScreen : IScreenRegistration
{
    public string Key => "EmployeeEditor";

    public Type ViewType => typeof(EmployeeEditorView);

    public IReadOnlyList<ScreenSnapshotVariant> SnapshotVariants => new[]
    {
        new ScreenSnapshotVariant("laptop", new[] { "--width", "1100", "--height", "760" })
    };
}
