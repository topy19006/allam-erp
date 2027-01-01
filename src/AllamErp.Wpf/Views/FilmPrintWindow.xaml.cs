using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AllamErp.Wpf.Views;

public sealed partial class FilmPrintRow : System.ComponentModel.INotifyPropertyChanged
{
    private bool _selected = true;
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";

    public bool Selected
    {
        get => _selected;
        set { _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// حوار طباعة الفيلم (§S11): قائمة الأفلام + معاينة + تحذير الدرايفر بسطرين + زر واحد
/// بيتحول لـ«طباعة الكل» لما يكون أكتر من فيلم محدد. الطباعة من طابور ويندوز بصفحة ثابتة.
/// </summary>
public partial class FilmPrintWindow : Window
{
    private readonly ObservableCollection<FilmPrintRow> _rows;

    public FilmPrintWindow(IEnumerable<(string Name, string Path)> films, string paper, bool marks)
    {
        InitializeComponent();
        _rows = new ObservableCollection<FilmPrintRow>(films.Select(f => new FilmPrintRow { Name = f.Name, Path = f.Path }));
        FilmList.ItemsSource = _rows;
        MarksLine.Text = marks ? "العلامات: 6 مواضع" : "العلامات: مقفولة";
        Paper = paper;
        FilmList.SelectionChanged += (_, _) => ShowPreview();
        ShowPreview();
        UpdateButton();
        foreach (var row in _rows) row.PropertyChanged += (_, _) => UpdateButton();
    }

    public string Paper { get; }
    public IReadOnlyList<string> SelectedPaths => _rows.Where(r => r.Selected).Select(r => r.Path).ToList();

    private void ShowPreview()
    {
        var path = (FilmList.SelectedItem as FilmPrintRow)?.Path ?? _rows.FirstOrDefault()?.Path;
        if (path is null || !File.Exists(path)) return;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();
        Preview.Source = image;
    }

    private void UpdateButton()
    {
        var count = _rows.Count(r => r.Selected);
        PrintButton.Content = count > 1 ? "طباعة الكل" : "طباعة";
        PrintButton.IsEnabled = count > 0;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnPrint(object sender, RoutedEventArgs e)
    {
        var paths = SelectedPaths;
        if (paths.Count == 0) return;
        try
        {
            var printed = Services.FilmPrintService.Print(paths, Paper, out var warnings);
            if (printed == 0) return;
            if (warnings.Count > 0)
            {
                // الفيلم اتبعت، بس فيه حاجة لازم الفني يشوفها — الديالوج بيفضل مفتوح.
                PrintMessage.Text = string.Join(Environment.NewLine, warnings);
                PrintMessage.Visibility = Visibility.Visible;
                return;
            }

            DialogResult = true;
        }
        catch (Exception ex)
        {
            // الرسالة في الديالوج نفسه بدل MessageBox فوق النافذة
            PrintMessage.Text = $"الطباعة وقفت: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
            PrintMessage.Visibility = Visibility.Visible;
        }
    }
}
