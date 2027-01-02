using System.Globalization;
using System.Windows;
using Allam.Separation.Separation;

namespace AllamErp.Wpf.Views;

/// <summary>تفضيلات القسم (§8): نفس مفاتيح المواصفة، والقيم بتتقصّ لحدودها وقت الحفظ.</summary>
public partial class SeparationPreferencesWindow : Window
{
    private SeparationSettings _settings;

    /// <summary>«امسح الملفات الأخيرة» مابيمسحش وقت الضغط — بيتسجل هنا وبيتنفذ مع «حفظ».</summary>
    private bool _clearRecent;

    // القيم اللي بتتخزن في الملف إنجليزي (a4 / marker-1 / mm)، واللي بيتعرض للمستخدم عربي.
    private static readonly (string Label, string Value)[] SizeOptions =
    {
        ("A4", "a4"), ("A3", "a3"), ("A3 بلس", "a3plus"), ("مخصص", "custom")
    };

    private static readonly (string Label, string Value)[] MarkerOptions =
    {
        ("علامة 1", "marker-1"), ("علامة 2", "marker-2"), ("علامة 3", "marker-3"),
        ("علامة 4", "marker-4"), ("علامة 5", "marker-5"), ("علامة 6", "marker-6"),
        ("بدون", "none")
    };

    private const double MmPerInch = 25.4;

    private static string LabelOf((string Label, string Value)[] options, string? value)
        => options.FirstOrDefault(o => o.Value == value).Label ?? options[0].Label;

    private static string ValueOf((string Label, string Value)[] options, object? selected, string fallback)
        => options.FirstOrDefault(o => o.Label == selected as string).Value ?? fallback;

    public SeparationPreferencesWindow() : this(SeparationSettings.Load())
    {
    }

    public SeparationPreferencesWindow(SeparationSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        Fill(settings);
    }

    public SeparationSettings Result => _settings;

    private void Fill(SeparationSettings s)
    {
        CyanAngleBox.Text = s.CyanAngle.ToString(CultureInfo.InvariantCulture);
        MagentaAngleBox.Text = s.MagentaAngle.ToString(CultureInfo.InvariantCulture);
        YellowAngleBox.Text = s.YellowAngle.ToString(CultureInfo.InvariantCulture);
        BlackAngleBox.Text = s.BlackAngle.ToString(CultureInfo.InvariantCulture);
        LpiBox.Text = s.LinePerInch.ToString(CultureInfo.InvariantCulture);
        DpiBox.Text = s.Dpi.ToString(CultureInfo.InvariantCulture);
        CustomWidthBox.Text = s.CustomWidthMm.ToString(CultureInfo.InvariantCulture);
        CustomHeightBox.Text = s.CustomHeightMm.ToString(CultureInfo.InvariantCulture);
        MarkerSizeBox.Text = (s.MarkerSizeInch * MmPerInch).ToString("0.##", CultureInfo.InvariantCulture);
        MarkerOffsetBox.Text = (s.MarkerOffsetInch * MmPerInch).ToString("0.##", CultureInfo.InvariantCulture);
        LayerNameCheck.IsChecked = s.ShowLayerName;

        SizeCombo.ItemsSource = SizeOptions.Select(o => o.Label).ToList();
        SizeCombo.SelectedItem = LabelOf(SizeOptions, s.PrintSize);
        MarkerCombo.ItemsSource = MarkerOptions.Select(o => o.Label).ToList();
        MarkerCombo.SelectedItem = LabelOf(MarkerOptions, s.SelectedMarkerId);
        ScaleCombo.ItemsSource = SeparationSettings.Scales;
        ScaleCombo.SelectedItem = SeparationSettings.Scales.Contains(s.UiScale) ? s.UiScale : "عادي";
        KeepRecentCheck.IsChecked = s.KeepRecentFiles;
    }

    private static int Int(string text, int fallback)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static double Num(string text, double fallback)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private void OnDefaults(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "إرجاع كل إعدادات الفصل للافتراضي؟ اللي كتبته في الخانات هيتلغي.",
            "إرجاع الافتراضي",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        _clearRecent = false;
        Fill(new SeparationSettings());
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnClearRecent(object sender, RoutedEventArgs e)
    {
        // الإجراء ده مدمّر ومفيش رجعة فيه، وكان قبل كده بيمسح **ويحفظ فورًا** قبل ما المستخدم
        // يدوس «حفظ» — يعني ضغطة على زر جانبي بتتلف عالـ«إلغاء». بقى بيأكد، وبيتنفذ مع الحفظ بس.
        var answer = MessageBox.Show(
            $"مسح {_settings.RecentFiles.Count} ملف من قائمة الملفات الأخيرة؟ مش هيترجع.",
            "مسح الملفات الأخيرة",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        _clearRecent = true;
        PrefsMessage.Text = "القائمة هتتمسح لما تدوس «حفظ» — «إلغاء» بيسيبها زي ما هي.";
        PrefsMessage.Visibility = Visibility.Visible;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var s = new SeparationSettings
        {
            CyanAngle = Int(CyanAngleBox.Text, _settings.CyanAngle),
            MagentaAngle = Int(MagentaAngleBox.Text, _settings.MagentaAngle),
            YellowAngle = Int(YellowAngleBox.Text, _settings.YellowAngle),
            BlackAngle = Int(BlackAngleBox.Text, _settings.BlackAngle),
            LinePerInch = Int(LpiBox.Text, _settings.LinePerInch),
            Dpi = Num(DpiBox.Text, _settings.Dpi),
            PrintSize = ValueOf(SizeOptions, SizeCombo.SelectedItem, _settings.PrintSize),
            CustomWidthMm = Num(CustomWidthBox.Text, _settings.CustomWidthMm),
            CustomHeightMm = Num(CustomHeightBox.Text, _settings.CustomHeightMm),
            PaperUnit = "mm",
            SelectedMarkerId = ValueOf(MarkerOptions, MarkerCombo.SelectedItem, _settings.SelectedMarkerId),
            MarkerSizeInch = Num(MarkerSizeBox.Text, _settings.MarkerSizeInch * MmPerInch) / MmPerInch,
            MarkerOffsetInch = Num(MarkerOffsetBox.Text, _settings.MarkerOffsetInch * MmPerInch) / MmPerInch,
            ShowLayerName = LayerNameCheck.IsChecked == true,
            PrintWidthMm = _settings.PrintWidthMm,
            UiScale = ScaleCombo.SelectedItem as string ?? _settings.UiScale,
            KeepRecentFiles = KeepRecentCheck.IsChecked == true,
            RecentFiles = KeepRecentCheck.IsChecked == true && !_clearRecent
                ? _settings.RecentFiles
                : new List<string>(),
        }.Clamped();

        s.Save();
        _settings = s;
        DialogResult = true;
    }
}
