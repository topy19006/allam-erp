using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// ديالوج تأكيد موحّد قبل أي عملية مش سهلة الرجوع (حذف، صرف، إعادة فتح، تسليم جماعي).
/// بياخد عنوان وسطر شرح وقائمة تفاصيل، وبيرجع true لو المستخدم أكّد.
/// </summary>
public static class ConfirmSheet
{
    public static bool Ask(string title, string message, string confirmText = "تأكيد", bool danger = true)
        => Ask(title, message, Array.Empty<string>(), confirmText, danger);

    public static bool Ask(string title, string message, IReadOnlyList<string> details,
        string confirmText = "تأكيد", bool danger = true)
    {
        var owner = System.Windows.Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                    ?? System.Windows.Application.Current?.MainWindow;

        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height,
            Width = 470,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            FlowDirection = FlowDirection.RightToLeft,
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(22, 20, 22, 18),
            Margin = new Thickness(18),
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrushSoft");
        card.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Colors.Black, Opacity = 0.28, BlurRadius = 26, ShadowDepth = 8, Direction = 270
        };

        var panel = new StackPanel();

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var iconBadge = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        iconBadge.SetResourceReference(Border.BackgroundProperty, danger ? "DangerSoftBrush" : "PrimarySoftBrush");
        var icon = new TextBlock
        {
            Text = danger ? "\uE7BA" : "\uE946",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetResourceReference(TextBlock.ForegroundProperty, danger ? "DangerBrush" : "PrimaryBrush");
        iconBadge.Child = icon;
        head.Children.Add(iconBadge);

        var titleText = new TextBlock
        {
            Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        head.Children.Add(titleText);
        panel.Children.Add(head);

        if (!string.IsNullOrWhiteSpace(message))
        {
            var body = new TextBlock
            {
                Text = message, FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0), LineHeight = 21, LineStackingStrategy = LineStackingStrategy.BlockLineHeight
            };
            body.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
            panel.Children.Add(body);
        }

        if (details.Count > 0)
        {
            var list = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 12, 0, 0)
            };
            list.SetResourceReference(Border.BackgroundProperty, "Surface2Brush");
            var stack = new StackPanel();
            foreach (var line in details)
            {
                var row = new TextBlock
                {
                    Text = line, FontSize = 12, Margin = new Thickness(0, 2, 0, 2),
                    TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.RightToLeft
                };
                row.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
                stack.Children.Add(row);
            }

            list.Child = stack;
            panel.Children.Add(list);
        }

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 18, 0, 0)
        };

        var cancel = new Button { Content = "إلغاء", MinWidth = 96, Height = 34, Margin = new Thickness(0, 0, 8, 0) };
        cancel.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButton");
        cancel.Click += (_, _) => { window.DialogResult = false; window.Close(); };

        var ok = new Button { Content = confirmText, MinWidth = 120, Height = 34 };
        ok.SetResourceReference(FrameworkElement.StyleProperty, danger ? "DangerButton" : "PrimaryButton");
        ok.Click += (_, _) => { window.DialogResult = true; window.Close(); };
        AutomationPropertiesSetter(ok, title);

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);

        card.Child = panel;
        window.Content = card;
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { window.DialogResult = false; window.Close(); }
            else if (e.Key == Key.Enter) { window.DialogResult = true; window.Close(); }
        };

        if (owner is not null) window.Owner = owner;
        return window.ShowDialog() == true;
    }

    private static void AutomationPropertiesSetter(DependencyObject target, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(target, name);
}
