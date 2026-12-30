using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// سطر «الليستة اتقصّت»: بيظهر تحت أي جدول بيعدّي سقف العرض (٥٠٠ صف)، وبيقولا للمستخدم
/// إيه اللي شايفه وإيه اللي لسه في الملف، وجنبه زر تصدير كل الصفوف.
/// الشاشات كلها بتستخدم نفس المكوّن عشان السلوك يبقى واحد.
/// </summary>
public sealed class ListCapNote : Border
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(ListCapNote),
            new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(ListCapNote),
            new PropertyMetadata(null, OnVisualChanged));

    private readonly TextBlock _text = new();
    private readonly Button _button = new();

    public ListCapNote()
    {
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(12, 8, 12, 8);
        Margin = new Thickness(8, 0, 8, 8);
        SetResourceReference(BackgroundProperty, "Surface2Brush");
        SetResourceReference(BorderBrushProperty, "BorderBrushSofter");
        BorderThickness = new Thickness(1);

        _text.FontSize = 12;
        _text.VerticalAlignment = VerticalAlignment.Center;
        _text.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");

        _button.Content = "تصدير الكل";
        _button.Padding = new Thickness(14, 6, 14, 6);
        _button.Cursor = Cursors.Hand;
        _button.Margin = new Thickness(12, 0, 0, 0);
        _button.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButton");
        _button.Click += (_, _) =>
        {
            if (Command?.CanExecute(null) == true) Command.Execute(null);
        };

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(_text);
        panel.Children.Add(_button);
        Child = panel;

        Visibility = Visibility.Collapsed;
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        (d as ListCapNote)?.Refresh();

    private void Refresh()
    {
        _text.Text = Text ?? string.Empty;
        Visibility = string.IsNullOrWhiteSpace(Text) ? Visibility.Collapsed : Visibility.Visible;
        _button.Visibility = Command is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
