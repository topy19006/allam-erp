using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بند ٣٩: ديالوج تأكيد واحد لكل البرنامج — «متأكد من حذف ...؟» باسم العنصر،
/// وزر التأكيد أحمر وعلى الشمال. بيستخدم توكنز الثيم فبيبان صح في اللايت والدارك.
/// الاستخدام: <c>if (ConfirmDialog.Ask(this, "حذف الصنف", "قطعة قماش")) { ... }</c>
/// </summary>
public static class ConfirmDialog
{
    public static bool Ask(DependencyObject owner, string action, string itemName, string? warning = null)
    {
        var message = string.IsNullOrWhiteSpace(itemName)
            ? $"متأكد إنك عايز {action}؟"
            : $"متأكد إنك عايز {action} «{itemName}»؟";

        return Show(owner, action, message, warning, "أيوه، " + action, "إلغاء", danger: true);
    }

    public static bool Show(DependencyObject owner, string title, string message, string? warning,
        string confirmText, string cancelText, bool danger)
    {
        var window = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.Height,
            Width = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = Resolve<FontFamily>("AppFont") ?? new FontFamily("Segoe UI")
        };

        if (owner is Window ownerWindow && ownerWindow.IsLoaded) window.Owner = ownerWindow;
        else if (global::System.Windows.Application.Current?.MainWindow is { IsLoaded: true } main) window.Owner = main;

        window.SetResourceReference(Window.BackgroundProperty, "CardBrush");

        var root = new StackPanel { Margin = new Thickness(20) };

        var heading = new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8),
            TextWrapping = TextWrapping.Wrap
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        root.Children.Add(heading);

        var body = new TextBlock
        {
            Text = message,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 21
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
        root.Children.Add(body);

        if (!string.IsNullOrWhiteSpace(warning))
        {
            var warn = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 10, 0, 0)
            };
            warn.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
            var warnText = new TextBlock
            {
                Text = warning,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap
            };
            warnText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            warn.Child = warnText;
            root.Children.Add(warn);
        }

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 16, 0, 0)
        };

        var confirm = BuildButton(confirmText, danger ? "DangerButton" : "PrimaryButton", true);
        var cancel = BuildButton(cancelText, "GhostButton", false);
        confirm.Click += (_, _) => { window.DialogResult = true; window.Close(); };
        cancel.Click += (_, _) => { window.DialogResult = false; window.Close(); };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        window.Content = root;
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { window.DialogResult = false; window.Close(); }
        };

        var result = window.ShowDialog();
        return result == true;
    }

    private static Button BuildButton(string text, string styleKey, bool primary)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 110,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(14, 7, 14, 7),
            Cursor = Cursors.Hand
        };
        if (global::System.Windows.Application.Current?.TryFindResource(styleKey) is Style style) button.Style = style;
        if (primary) button.IsDefault = false;
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        return button;
    }

    private static T? Resolve<T>(string key) where T : class =>
        global::System.Windows.Application.Current?.TryFindResource(key) as T;
}
