using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AllamErp.Wpf.Theme;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Controls;

/// <summary>
/// لوحة حاسبة الهامش المشتركة: أي قسم بيحطها في شاشته ويظبط لها التكلفة والوحدة
/// عن طريق <see cref="AllamErp.Wpf.ViewModels.MarginLadderViewModel.Configure"/>.
///
/// «ملموس»: شرائح سلم الأسعار طولها نسبي لسعر البيع (Transform على المحور الأفقي بس)،
/// بتدخل بـstagger خفيف. مفيش أي حساب هنا — الطول بيتقري من السعر المعروض نفسه،
/// ولو الحركة مقفولة من النظام الشرائح بتظهر على طول.
/// </summary>
public partial class MarginLadderPanel : UserControl
{
    private MarginLadderViewModel? _viewModel;

    public MarginLadderPanel()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        LadderList.ItemContainerGenerator.StatusChanged += OnContainersChanged;
        Unloaded += (_, _) => Detach();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Detach();
        if (e.NewValue is not MarginLadderViewModel viewModel) return;

        _viewModel = viewModel;
        viewModel.Rows.CollectionChanged += OnRowsChanged;
        Schedule();
    }

    private void Detach()
    {
        if (_viewModel is null) return;
        _viewModel.Rows.CollectionChanged -= OnRowsChanged;
        _viewModel = null;
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Schedule();

    private void OnContainersChanged(object? sender, EventArgs e)
    {
        if (LadderList.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated)
            Apply();
    }

    private void Schedule() => Dispatcher.BeginInvoke(new Action(Apply), DispatcherPriority.Loaded);

    /// <summary>بيقرا أسعار الصفوف المعروضة ويظبط طول كل شريحة بالنسبة لأكبر سعر — عرض بس.</summary>
    private void Apply()
    {
        if (_viewModel is null) return;

        var rows = _viewModel.Rows;
        var prices = new decimal[rows.Count];
        var max = 0m;
        for (var i = 0; i < rows.Count; i++)
        {
            prices[i] = Parse(rows[i].Price);
            if (prices[i] > max) max = prices[i];
        }

        for (var i = 0; i < rows.Count; i++)
        {
            if (LadderList.ItemContainerGenerator.ContainerFromIndex(i) is not DependencyObject container) continue;
            if (FindBar(container) is not { } bar) continue;

            var fraction = max > 0m ? (double)(prices[i] / max) : 0d;
            Animate(bar, Math.Clamp(fraction, 0d, 1d), i);
        }
    }

    private static Border? FindBar(DependencyObject root)
    {
        if (root is Border border && border.Name == "LadderBar") return border;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindBar(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        }

        return null;
    }

    private static void Animate(Border bar, double fraction, int index)
    {
        // الـScaleTransform اللي في الـDataTemplate بيتجمّد مع القالب، فالأنيميشن عليه بيرمي.
        // بنستبدله بواحد جديد بتاعنا الأول.
        if (bar.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            scale = new ScaleTransform(fraction, 1);
            bar.RenderTransformOrigin = new Point(1, 0.5);
            bar.RenderTransform = scale;
            return;
        }

        if (!MotionEngine.Enabled)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.ScaleX = fraction;
            return;
        }

        var duration = Resource<Duration>("DurCard", new Duration(TimeSpan.FromMilliseconds(260)));
        var ease = Resource<IEasingFunction>("EaseOut", new CubicEase { EasingMode = EasingMode.EaseOut });
        var animation = new DoubleAnimation(fraction, duration)
        {
            BeginTime = TimeSpan.FromMilliseconds(36 * Math.Min(index, 6)),
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
    }

    private static T Resource<T>(string key, T fallback)
    {
        var value = System.Windows.Application.Current?.TryFindResource(key);
        return value is T typed ? typed : fallback;
    }

    /// <summary>«4.76» أو «1,234.50» أو أرقام عربية — كله لرقم واحد. النص مش رقم = صفر.</summary>
    private static decimal Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0m;

        var buffer = new char[text.Length];
        var length = 0;
        foreach (var character in text)
        {
            if (character is >= '\u0660' and <= '\u0669') buffer[length++] = (char)('0' + (character - '\u0660'));
            else if (character is >= '\u06F0' and <= '\u06F9') buffer[length++] = (char)('0' + (character - '\u06F0'));
            else if (character is >= '0' and <= '9' or '.' or '-' or ',') buffer[length++] = character;
        }

        var cleaned = new string(buffer, 0, length).Replace(",", string.Empty);
        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0m;
    }
}
