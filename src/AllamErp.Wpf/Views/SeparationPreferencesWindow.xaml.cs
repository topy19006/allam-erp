using System.Globalization;
using System.Windows;
using Allam.Separation.Separation;

namespace AllamErp.Wpf.Views;

/// <summary>تفضيلات القسم (§8): نفس مفاتيح المواصفة، والقيم بتتقصّ لحدودها وقت الحفظ.</summary>
public partial class SeparationPreferencesWindow : Window
{
    private SeparationSettings _settings;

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
        MarkerSizeBox.Text = s.MarkerSizeInch.ToString(CultureInfo.InvariantCulture);
        MarkerOffsetBox.Text = s.MarkerOffsetInch.ToString(CultureInfo.InvariantCulture);
        LayerNameCheck.IsChecked = s.ShowLayerName;

        SizeCombo.ItemsSource = SeparationSettings.Sizes;
        SizeCombo.SelectedItem = s.PrintSize;
        UnitCombo.ItemsSource = SeparationSettings.Units;
        UnitCombo.SelectedItem = s.PaperUnit;
        MarkerCombo.ItemsSource = SeparationSettings.Markers;
        MarkerCombo.SelectedItem = s.SelectedMarkerId;
        ScaleCombo.ItemsSource = SeparationSettings.Scales;
        ScaleCombo.SelectedItem = SeparationSettings.Scales.Contains(s.UiScale) ? s.UiScale : "عادي";
        KeepRecentCheck.IsChecked = s.KeepRecentFiles;
    }

    private static int Int(string text, int fallback)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static double Num(string text, double fallback)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private void OnDefaults(object sender, RoutedEventArgs e) => Fill(new SeparationSettings());

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnClearRecent(object sender, RoutedEventArgs e)
    {
        _settings.RecentFiles = new List<string>();
        _settings.Save();
        MessageBox.Show("قائمة الملفات الأخيرة اتمسحت.", "الخصوصية",
            MessageBoxButton.OK, MessageBoxImage.Information);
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
            PrintSize = SizeCombo.SelectedItem as string ?? _settings.PrintSize,
            CustomWidthMm = Num(CustomWidthBox.Text, _settings.CustomWidthMm),
            CustomHeightMm = Num(CustomHeightBox.Text, _settings.CustomHeightMm),
            PaperUnit = UnitCombo.SelectedItem as string ?? _settings.PaperUnit,
            SelectedMarkerId = MarkerCombo.SelectedItem as string ?? _settings.SelectedMarkerId,
            MarkerSizeInch = Num(MarkerSizeBox.Text, _settings.MarkerSizeInch),
            MarkerOffsetInch = Num(MarkerOffsetBox.Text, _settings.MarkerOffsetInch),
            ShowLayerName = LayerNameCheck.IsChecked == true,
            PrintWidthMm = _settings.PrintWidthMm,
            UiScale = ScaleCombo.SelectedItem as string ?? _settings.UiScale,
            KeepRecentFiles = KeepRecentCheck.IsChecked == true,
            RecentFiles = KeepRecentCheck.IsChecked == true ? _settings.RecentFiles : new List<string>(),
        }.Clamped();

        s.Save();
        _settings = s;
        DialogResult = true;
    }
}
