using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AllamSetup;

public partial class MainWindow : Window
{
    readonly List<InstallerPage> pages = new();
    readonly WelcomePage welcome = new();
    readonly PricingPage pricing = new();
    readonly LicensePage license = new();
    readonly LocationPage location = new();
    readonly DatabasePage database = new();
    readonly ProgressPage progress = new();
    readonly FinishPage finish = new();
    int index = -1;
    bool installing;
    string installedTo = "";

    /// <summary>وضع اختبار بس: بيتجاهل إعداد الحركة في ويندوز عشان الفيديو واللقطات تبيّن الحركة.</summary>
    public static bool ForceAnimations;

    public static bool AnimationsEnabled => ForceAnimations || SystemParameters.ClientAreaAnimation;

    static bool Animations => AnimationsEnabled;

    public MainWindow()
    {
        InitializeComponent();
        // الإصدار من نفس مصدر البرنامج (Directory.Build.props) — مش نص مكتوب في الواجهة.
        VersionLabel.Text = "· الإصدار " + Installer.Version;
        pages.AddRange(new InstallerPage[] { welcome, pricing, license, location, database, progress, finish });
        Loaded += (s, e) =>
        {
            FadeInWindow();
            Go(0, false);
        };
    }

    public void Start(int page) => Dispatcher.BeginInvoke(() => Go(page, false));

    void FadeInWindow()
    {
        if (!Animations) { Opacity = 1; return; }
        var dur = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur));
        var st = (ScaleTransform)Root.RenderTransform;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, dur) { EasingFunction = ease });
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, dur) { EasingFunction = ease });
    }

    public void Go(int i, bool animate = true)
    {
        if (i >= pages.Count) { Close(); return; }
        if (i < 0) return;
        if (i == 5 && !installing) { BeginInstall(); return; }

        var page = pages[i];
        page.Enter(this);
        index = i;
        Host.Content = page;
        page.Opacity = 1;
        page.RenderTransform = new TranslateTransform(0, 0);

        if (animate && Animations)
        {
            page.Opacity = 0;
            var tt = (TranslateTransform)page.RenderTransform;
            var dur = TimeSpan.FromMilliseconds(250);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur));
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(FlowDirection == FlowDirection.RightToLeft ? 46 : -46, 0, dur) { EasingFunction = ease });
        }

        BandTitle.Text = page.Title;
        BandSub.Text = page.Sub;
        StepText.Text = $"الخطوة {Arabic(page.Step)} من ٧";
        NextBtn.Content = page.NextText;
        NextBtn.Visibility = page.ShowNext ? Visibility.Visible : Visibility.Collapsed;
        BackBtn.Visibility = page.ShowBack ? Visibility.Visible : Visibility.Collapsed;
        NextBtn.IsEnabled = page.CanNext;
        Stagger(page);
    }

    void Stagger(InstallerPage page)
    {
        if (!Animations) return;
        int n = 0;
        foreach (var el in page.StaggerItems())
        {
            if (n >= 10) break;
            el.Opacity = 0;
            var a = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
            { BeginTime = TimeSpan.FromMilliseconds(40 + n * 25), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            el.BeginAnimation(OpacityProperty, a);
            n++;
        }
    }

    void BeginInstall()
    {
        installing = true;
        // بنقرا خصائص الشاشة على خيط الواجهة قبل ما التثبيت يشتغل على خيط تاني
        var target = location.TargetDir;
        var desktop = location.Desktop;
        var startMenu = location.StartMenu;
        var autoStart = location.AutoStart;
        var adminPassword = database.AdminPassword;
        Go(5, false);
        Task.Run(() =>
        {
            try
            {
                Installer.Run(target, desktop, startMenu, autoStart,
                    (pct, msg) => Dispatcher.BeginInvoke(() => progress.Set(pct, msg)), adminPassword);
                Installer.WriteFirstRunSeed(target, adminPassword);
                installedTo = target;
                Dispatcher.BeginInvoke(() =>
                {
                    progress.Done = true;
                    finish.Notes = Installer.Warnings.ToList();
                    Go(6);
                });
            }
            catch (Exception ex)
            {
                Installer.LogError("install", ex);
                Dispatcher.BeginInvoke(() => progress.Set(progress.Done ? 100 : 0, "التثبيت وقف. جرّب تاني، ولو المشكلة كررت ابعت ملف الدعم."));
            }
        });
    }

    void NextBtn_Click(object sender, RoutedEventArgs e) => Go(index + 1);
    void BackBtn_Click(object sender, RoutedEventArgs e) => Go(index - 1);
    void CancelBtn_Click(object sender, RoutedEventArgs e) => Close();
    void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (progress.Done && finish.Launch)
        {
            try
            {
                var dir = installedTo.Length > 0 ? installedTo : location.TargetDir;
                var exe = Path.Combine(dir, Installer.ExeName);
                if (File.Exists(exe)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir });
                else Installer.LogLine("launch app: exe not found at " + exe);
            }
            catch (Exception ex) { Installer.LogError("launch app", ex); }
        }
    }

    static string Arabic(int n)
    {
        var s = "";
        foreach (var c in n.ToString()) s += "٠١٢٣٤٥٦٧٨٩"[c - '0'];
        return s;
    }

    // ---------- وضع اللقطات للاختبار الآلي ----------
    public void CaptureShots(string dir)
    {
        Directory.CreateDirectory(dir);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        int step = 0;
        timer.Tick += (s, e) =>
        {
            Save(Path.Combine(dir, $"page{step + 1}.png"));
            if (step == 5) { Save(Path.Combine(dir, "transition-a.png")); }
            step++;
            if (step >= 7) { timer.Stop(); Application.Current.Shutdown(); return; }
            Go(step);
        };
        timer.Start();
    }

    void Save(string path)
    {
        try
        {
            var w = (int)ActualWidth; var h = (int)ActualHeight;
            if (w <= 0 || h <= 0) return;
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(this);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
        catch (Exception ex) { Installer.LogError("shot " + path, ex); }
    }
}
