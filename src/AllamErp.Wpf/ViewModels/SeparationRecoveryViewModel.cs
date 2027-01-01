using System.Collections.ObjectModel;
using Allam.Separation.Separation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// شاشة الاسترداد: بعد قفل غير طبيعي (crash أو قفل كهربا) بنعرض اللقطات اللي اتكتبت
/// على القرص، والفني يختار واحدة تستعيد التصميم والإعدادات، أو يبدأ من جديد.
/// نفس منطق البرنامج المرجعي: القرار قراره، ومفيش استرجاع تلقائي من غير ما يشوف.
/// </summary>
public sealed partial class SeparationRecoveryViewModel : ObservableObject
{
    private readonly SeparationRecoveryStore _store;

    public SeparationRecoveryViewModel() : this(new SeparationRecoveryStore())
    {
    }

    public SeparationRecoveryViewModel(SeparationRecoveryStore store)
    {
        _store = store;
        Snapshots = new ObservableCollection<RecoverySnapshot>(store.List());
        SelectedSnapshot = Snapshots.FirstOrDefault();
        RefreshBanner();
    }

    public ObservableCollection<RecoverySnapshot> Snapshots { get; }

    [ObservableProperty]
    private RecoverySnapshot? _selectedSnapshot;

    [ObservableProperty]
    private string _status = string.Empty;

    public bool HasSnapshots => Snapshots.Count > 0;

    public string Title => "استرداد شغل فصل التصميمات";

    private void RefreshBanner()
    {
        Status = HasSnapshots
            ? $"لقينا {Snapshots.Count} نسخة من جلسة ما اتقفلتش صح — اختار اللي تحب ترجعلها"
            : "مفيش نسخ محفوظة — ابدأ من جديد";
        OnPropertyChanged(nameof(HasSnapshots));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    public string EmptyMessage =>
        "مفيش نسخة استرداد محفوظة. أول ما تشتغل في القسم، البرنامج بيحفظ نسخة أول بأول — ابدأ شغل في القسم وارجع هنا، أو اضغط «تحديث».";

    [RelayCommand]
    private void Refresh()
    {
        Snapshots.Clear();
        foreach (var snapshot in _store.List()) Snapshots.Add(snapshot);
        SelectedSnapshot = Snapshots.FirstOrDefault();
        RefreshBanner();
    }

    /// <summary>
    /// الاستعادة: الإعدادات والتصميم بيرجعوا من اللقطة، وبعدها بنفتح مساحة العمل.
    /// </summary>
    [RelayCommand]
    private void Restore(RecoverySnapshot? snapshot)
    {
        var target = snapshot ?? SelectedSnapshot;
        if (target is null)
        {
            Status = "اختار نسخة الأول";
            return;
        }

        var settings = SeparationSettings.Load();
        settings.LastDesignPath = target.DesignPath;
        settings.PrintWidthMm = target.PrintWidthMm;
        settings.LinePerInch = (int)Math.Round(target.LinePerInch);
        settings.Dpi = target.Dpi;
        settings.LastPaper = target.Paper switch
        {
            "A4" => "a4",
            "A3" => "a3",
            "A3 Plus" => "a3plus",
            "مخصص" => "custom",
            _ => settings.LastPaper,
        };
        settings.Save();

        // الاستعادة بترجّع الإعدادات والتصميم — مش الأفلام. الكلام لازم يقول الحقيقة دي.
        Status = $"اترجع: {target.DesignName} — {target.SavedAtLabel}. "
                 + "الإعدادات والتصميم رجعوا؛ الأفلام محتاجة إعادة توليد.";
        AllamErp.Wpf.Navigation.ShellNavigation.Show("SeparationWorkspace");
    }

    [RelayCommand]
    private void StartFresh()
    {
        _store.EndSession();
        AllamErp.Wpf.Navigation.ShellNavigation.Show("SeparationWorkspace");
    }

    [RelayCommand]
    private void DiscardAll()
    {
        _store.DiscardAll();
        Refresh();
        Status = "اتمسحت كل نسخ الاسترداد";
    }

    [RelayCommand]
    private void DeleteOne(RecoverySnapshot? snapshot)
    {
        var target = snapshot ?? SelectedSnapshot;
        if (target is null) return;
        _store.Delete(target.Id);
        Refresh();
        Status = $"اتمسحت النسخة: {target.SavedAtLabel}";
    }
}
