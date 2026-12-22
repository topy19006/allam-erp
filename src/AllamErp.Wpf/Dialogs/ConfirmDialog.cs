using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AllamErp.Wpf.Dialogs;

/// <summary>
/// ديالوج تأكيد واحد للبرنامج كله بدل ما كل شاشة تعمل حاجة من عندها:
/// بيقول اسم العنصر اللي هيتحذف، وزر التأكيد أحمر على الشمال، وزر الرجوع على اليمين،
/// والكيبورد: Esc يلغي، وEnter مايعملش الحذف بالغلط.
/// </summary>
public static class ConfirmDialog
{
    public static bool Show(string message, string title = "تأكيد", string confirmText = "تأكيد",
        bool danger = false, Window? owner = null)
    {
        owner ??= System.Windows.Application.Current?.MainWindow;

        var window = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.SingleBorderWindow,
            ShowInTaskbar = false,
            FlowDirection = FlowDirection.RightToLeft,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        window.SetResourceReference(Window.BackgroundProperty, "BackgroundBrush");
        if (owner is not null && !ReferenceEquals(owner, window)) window.Owner = owner;

        var root = new Grid { Margin = new Thickness(22, 20, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heading = new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        heading.SetResourceReference(TextBlock.FontFamilyProperty, "AppFont");
        Grid.SetRow(heading, 0);
        root.Children.Add(heading);

        var body = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            LineHeight = 21,
            Margin = new Thickness(0, 0, 0, 18)
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
        body.SetResourceReference(TextBlock.FontFamilyProperty, "AppFont");
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var confirm = new Button
        {
            Content = confirmText,
            MinWidth = 110,
            Height = 36,
            IsDefault = false,
            Style = StyleFor(danger ? "DangerButton" : "PrimaryButton")
        };
        AutomationName(confirm, confirmText);
        confirm.Click += (_, _) => { window.DialogResult = true; window.Close(); };
        Grid.SetColumn(confirm, 0); // الشمال في RTL = العمود الأول
        buttons.Children.Add(confirm);

        var cancel = new Button
        {
            Content = "رجوع",
            MinWidth = 96,
            Height = 36,
            IsCancel = true,
            Style = StyleFor("SecondaryButton")
        };
        AutomationName(cancel, "رجوع وإلغاء");
        cancel.Click += (_, _) => { window.DialogResult = false; window.Close(); };
        Grid.SetColumn(cancel, 2);
        buttons.Children.Add(cancel);

        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);

        window.Content = root;
        window.Loaded += (_, _) => cancel.Focus();
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                window.DialogResult = false;
                window.Close();
            }
        };

        return window.ShowDialog() == true;
    }

    private static Style? StyleFor(string key) =>
        System.Windows.Application.Current?.TryFindResource(key) as Style;

    private static void AutomationName(UIElement element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);
}
