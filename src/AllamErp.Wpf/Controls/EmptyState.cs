using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// حالة فاضي موحّدة: أيقونة + سطر + شرح + زر «أضف أول واحد».
/// كل الشاشات بتستخدم نفس الشكل، فالفراغ بيبان مقصود مش ناقص.
/// </summary>
public sealed class EmptyState : Border
{
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(string), typeof(EmptyState),
            new PropertyMetadata("\uE7B8", OnVisualChanged));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(EmptyState),
            new PropertyMetadata("مفيش حاجة هنا", OnVisualChanged));

    public static readonly DependencyProperty HintProperty =
        DependencyProperty.Register(nameof(Hint), typeof(string), typeof(EmptyState),
            new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty ActionTextProperty =
        DependencyProperty.Register(nameof(ActionText), typeof(string), typeof(EmptyState),
            new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty ActionCommandProperty =
        DependencyProperty.Register(nameof(ActionCommand), typeof(ICommand), typeof(EmptyState),
            new PropertyMetadata(null, OnVisualChanged));

    private readonly TextBlock _icon = new();
    private readonly TextBlock _title = new();
    private readonly TextBlock _hint = new();
    private readonly Button _action = new();

    public EmptyState()
    {
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(24);
        MinHeight = 220;
        SetResourceReference(BackgroundProperty, "CardBrush");
        SetResourceReference(BorderBrushProperty, "BorderBrushSofter");
        BorderThickness = new Thickness(1);

        _icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
        _icon.FontSize = 34;
        _icon.HorizontalAlignment = HorizontalAlignment.Center;
        _icon.SetResourceReference(TextBlock.ForegroundProperty, "Ink4Brush");

        _title.FontSize = 14;
        _title.FontWeight = FontWeights.SemiBold;
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        _title.Margin = new Thickness(0, 12, 0, 0);
        _title.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");

        _hint.FontSize = 11;
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.TextAlignment = TextAlignment.Center;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.Margin = new Thickness(0, 6, 0, 0);
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");

        _action.HorizontalAlignment = HorizontalAlignment.Center;
        _action.Margin = new Thickness(0, 16, 0, 0);
        _action.Padding = new Thickness(16, 7, 16, 7);
        _action.Cursor = Cursors.Hand;
        _action.SetResourceReference(BackgroundProperty, "PrimaryBrush");
        _action.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "WhiteBrush");
        _action.Click += (_, _) =>
        {
            if (ActionCommand?.CanExecute(null) == true) ActionCommand.Execute(null);
        };

        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(_icon);
        panel.Children.Add(_title);
        panel.Children.Add(_hint);
        panel.Children.Add(_action);
        Child = panel;

        Refresh();
    }

    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Hint { get => (string)GetValue(HintProperty); set => SetValue(HintProperty, value); }
    public string ActionText { get => (string)GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }
    public ICommand? ActionCommand { get => (ICommand?)GetValue(ActionCommandProperty); set => SetValue(ActionCommandProperty, value); }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        (d as EmptyState)?.Refresh();

    private void Refresh()
    {
        _icon.Text = Icon;
        _title.Text = Title;
        _hint.Text = Hint;
        _hint.Visibility = string.IsNullOrWhiteSpace(Hint) ? Visibility.Collapsed : Visibility.Visible;
        _action.Content = ActionText;
        _action.Visibility = string.IsNullOrWhiteSpace(ActionText) ? Visibility.Collapsed : Visibility.Visible;
    }
}
