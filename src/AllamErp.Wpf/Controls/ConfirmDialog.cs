using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// تأكيد موحّد قبل أي حذف أو إجراء مالي: نافذة صغيرة فيها اسم العنصر،
/// والتأكيد زر أحمر على الشمال، وإلغاء على اليمين — Esc بيلغي وEnter بيأكد.
/// كل الألوان من التوكنز، فالنافذة بتبان صح في الوضع الليلي.
/// </summary>
public static class ConfirmDialog
{
    public static bool Ask(string title, string message, string confirmText = "احذف",
        string cancelText = "إلغاء", bool danger = true)
    {
        var owner = System.Windows.Application.Current?.MainWindow;

        var window = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner is null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            FlowDirection = FlowDirection.RightToLeft,
            WindowStyle = WindowStyle.ToolWindow
        };
        window.SetResourceReference(Control.BackgroundProperty, "BackgroundBrush");

        var heading = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Text = title,
            TextAlignment = TextAlignment.Right
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");

        var body = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            TextAlignment = TextAlignment.Right,
            LineHeight = 21,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");

        var confirm = new Button
        {
            Content = confirmText,
            MinWidth = 108,
            Height = 36,
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = true
        };
        ApplyStyle(confirm, danger ? "DangerButton" : "PrimaryButton");
        confirm.Click += (_, _) => window.DialogResult = true;

        var cancel = new Button
        {
            Content = cancelText,
            MinWidth = 92,
            Height = 36,
            IsCancel = true
        };
        ApplyStyle(cancel, "SecondaryButton");

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 18, 0, 0)
        };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);

        var card = new Border
        {
            Padding = new Thickness(20),
            Margin = new Thickness(12),
            Child = new StackPanel { Children = { heading, body, buttons } }
        };
        ApplyStyle(card, "Card");

        window.Content = card;

        // زر التأكيد هو الافتراضي، وEsc بيرجع بدون تنفيذ.
        window.Loaded += (_, _) => confirm.Focus();

        return window.ShowDialog() == true;
    }

    private static void ApplyStyle(FrameworkElement element, string key)
    {
        if (System.Windows.Application.Current?.TryFindResource(key) is Style style)
            element.Style = style;
    }
}
