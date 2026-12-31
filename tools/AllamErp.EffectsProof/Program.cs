using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AllamErp.Wpf.Controls;

namespace AllamErp.EffectsProof;

/// <summary>
/// لقطات دليل مؤثرات «ملموس» من نفس ثيم البرنامج الحقيقي (Tokens + Controls + Typography):
/// كروت KPI باللمعة، الزر الأساسي بالشيمر، والهيكل الرمادي للجدول والكارت.
///
/// <c>--effects on</c> بيرسم المؤثر في وضع ثابت (ShowAt / PlayAt) عشان الصورة تبقى حتمية
/// وقابلة للمقارنة، و<c>--effects off</c> بيرسم نفس التخطيط من غير المؤثر — الفرق بين
/// اللقطتين هو المؤثر نفسه، مش حاجة تانية.
/// </summary>
public static class Program
{
    private const string Pack = "pack://application:,,,/AllamErp;component/Theme/{0}.xaml";

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var output = Value(args, "--out") ?? "effects.png";
            var theme = (Value(args, "--theme") ?? "light").ToLowerInvariant();
            var effects = (Value(args, "--effects") ?? "on").ToLowerInvariant() == "on";
            var width = Number(args, "--width", 1180);
            var height = Number(args, "--height", 780);

            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Merge(application, theme == "dark" ? "TokensDark" : "Tokens");
            Merge(application, "Controls");
            Merge(application, "Typography");
            Merge(application, "Motion");

            // رانر الـCI بيرندر بالكارت (Tier 0)؛ إحنا عايزين اللقطة زي ما بتظهر على جهاز المستخدم
            Effects.SlowDeviceOverride = false;

            var cards = new List<Border>();
            var buttons = new List<Button>();
            var stage = Build(effects, cards, buttons);

            var window = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Width = width,
                Height = height,
                Content = stage
            };
            window.SetResourceReference(Window.BackgroundProperty, "BackgroundBrush");
            window.Show();
            Pump(window.Dispatcher, 500);
            window.UpdateLayout();

            if (effects)
            {
                for (var index = 0; index < cards.Count; index++)
                {
                    var card = cards[index];
                    var point = new Point(card.ActualWidth * (0.35 + (0.15 * index)), card.ActualHeight * 0.42);
                    Spotlight.ShowAt(card, point, 1.0);
                }

                foreach (var button in buttons) Shimmer.PlayAt(button, 0.45);

                Pump(window.Dispatcher, 250);
                window.UpdateLayout();
            }

            var bitmap = new RenderTargetBitmap(
                Math.Max(1, (int)Math.Round(window.ActualWidth)),
                Math.Max(1, (int)Math.Round(window.ActualHeight)),
                96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);

            var directory = Path.GetDirectoryName(Path.GetFullPath(output));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(output)) encoder.Save(stream);

            var bytes = new FileInfo(output).Length;
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "captured {0} {1}x{2} {3} bytes effects={4} theme={5}",
                output, bitmap.PixelWidth, bitmap.PixelHeight, bytes, effects ? "on" : "off", theme));

            return bytes > 20000 ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAILED: " + ex);
            return 1;
        }
    }

    private static FrameworkElement Build(bool effects, List<Border> cards, List<Button> buttons)
    {
        var stage = new StackPanel
        {
            Margin = new Thickness(28),
            FlowDirection = FlowDirection.RightToLeft
        };

        stage.Children.Add(Label("مؤثرات «ملموس» — لقطات الدليل", "ScreenTitle"));
        stage.Children.Add(Label("لمعة على كروت الـKPI · شيمر مرة واحدة على الزر الأساسي · هيكل رمادي للجدول والكارت", "Secondary"));

        var kpis = new UniformGrid { Columns = 3, Margin = new Thickness(0, 20, 0, 22) };
        kpis.Children.Add(Kpi("المبيعات المحققة", "486,320", "ج.م — النهاردة", effects, cards));
        kpis.Children.Add(Kpi("محتاج انتباهك", "4", "بنود محتاجة قرار", effects, cards));
        kpis.Children.Add(Kpi("قيمة المخزون", "942,180", "ج.م — 12 مستودع", effects, cards));
        stage.Children.Add(kpis);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 26)
        };
        actions.Children.Add(Action("فاتورة بيع جديدة", "PrimaryButton", effects, buttons));
        actions.Children.Add(Action("تصدير Excel", "SecondaryButton", false, buttons));
        stage.Children.Add(actions);

        var skeletons = new Grid();
        skeletons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        skeletons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

        var table = new Skeleton { Rows = 5, RowHeight = 34, Height = 300, Margin = new Thickness(0, 0, 16, 0) };
        Grid.SetColumn(table, 0);
        skeletons.Children.Add(table);

        var card = new Skeleton { Variant = SkeletonVariant.Card, RowHeight = 34, Height = 300 };
        Grid.SetColumn(card, 1);
        skeletons.Children.Add(card);

        stage.Children.Add(skeletons);
        return stage;
    }

    private static Border Kpi(string title, string value, string hint, bool effects, List<Border> cards)
    {
        var panel = new StackPanel();
        panel.Children.Add(Label(title, "CardTitle"));
        panel.Children.Add(Label(value, "CardNumber"));
        panel.Children.Add(Label(hint, "Secondary"));

        var card = new Border { Height = 132, Margin = new Thickness(0, 0, 14, 0), Child = panel };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Card");

        if (effects) Spotlight.SetOn(card, true);
        cards.Add(card);
        return card;
    }

    private static Button Action(string text, string style, bool effects, List<Button> buttons)
    {
        var button = new Button { Content = text, Width = 190, Height = 42, Margin = new Thickness(0, 0, 12, 0) };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);

        // مفيش Once هنا: الشيمر التلقائي بيخلص قبل اللقطة، واللقطة بتثبّت الشريط بنفسها
        _ = effects;
        buttons.Add(button);
        return button;
    }

    private static TextBlock Label(string text, string style)
    {
        var block = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 6) };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        return block;
    }

    private static void Merge(System.Windows.Application application, string name) =>
        application.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(string.Format(Pack, name), UriKind.Absolute)
        });

    private static void Pump(Dispatcher dispatcher, int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(milliseconds)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static string? Value(string[] args, string name)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase)) return args[index + 1];
        }

        return null;
    }

    private static int Number(string[] args, string name, int fallback) =>
        int.TryParse(Value(args, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
}
