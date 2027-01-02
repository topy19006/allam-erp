using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AllamSetup;

static class Wa
{
    public const string N1 = "201012379950", N2 = "201551659399";
    public const string Pricing = "عايز أعرف أكتر عن برنامج علام تكستايل";
    public const string Trial = "عايز أبدأ تجربة ١٤ يوم لبرنامج علام تكستايل";
    public static void Open(string number, string message)
    {
        var url = $"https://wa.me/{number}?text={Uri.EscapeDataString(message)}";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}

abstract class InstallerPage : UserControl
{
    public string Title = "", Sub = "";
    public int Step = 1;
    public bool ShowNext = true, ShowBack = true, CanNext = true;
    public string NextText = "التالي";
    public virtual void Enter(MainWindow shell) { }

    protected static TextBlock T(string text, string style = "Body")
    {
        var t = new TextBlock { Text = text };
        if (Application.Current.Resources[style] is Style s) t.Style = s;
        return t;
    }

    protected static Border Card(UIElement child, string style = "Card", Thickness? pad = null)
    {
        var b = new Border { Child = child, Padding = pad ?? new Thickness(16, 12, 16, 12) };
        if (Application.Current.Resources[style] is Style s) b.Style = s;
        return b;
    }

    /// <summary>العناصر اللي بتظهر بالتدريج أول ما الصفحة تفتح.</summary>
    public virtual IEnumerable<UIElement> StaggerItems() => Enumerable.Empty<UIElement>();
}

sealed class WelcomePage : InstallerPage
{
    readonly StackPanel root = new();
    public WelcomePage()
    {
        Title = "أهلاً بيك في مثبّت علام تكستايل";
        Sub = "البرنامج هيتثبّت على الجهاز ده في دقيقتين، من غير إنترنت ومن غير حساب.";
        Step = 1;
        Content = root;
    }

    public override void Enter(MainWindow shell)
    {
        if (root.Children.Count > 0) return;
        var hero = new StackPanel();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel();
        var name = T("علام تكستايل", "H1"); name.FontSize = 28;
        var latin = T("ALLAM TEXTILE ERP", "Muted");
        var body = T("برنامج إدارة الطباعة والخياطة والمخازن والحسابات.\nشغّال على الجهاز ده لوحده، من غير إنترنت.\nبيانات المصنع كلها بتفضل عندك.");
        texts.Children.Add(name); texts.Children.Add(latin); texts.Children.Add(body);
        Grid.SetColumn(texts, 0);
        var tile = new Border { Width = 62, Height = 62, CornerRadius = new CornerRadius(16), Background = (Brush)Application.Current.Resources["PrimaryBrush"], Margin = new Thickness(16, 0, 0, 0) };
        var cube = new Path
        {
            Data = Geometry.Parse("M 20 2 L 36 11 L 36 29 L 20 38 L 4 29 L 4 11 Z M 20 2 L 20 20 M 4 11 L 20 20 L 36 11"),
            Stroke = Brushes.White, StrokeThickness = 2.2, Stretch = Stretch.Uniform, Margin = new Thickness(14)
        };
        tile.Child = cube;
        Grid.SetColumn(tile, 1);
        head.Children.Add(texts); head.Children.Add(tile);
        hero.Children.Add(head);
        var heroCard = Card(hero, "SoftCard", new Thickness(18, 14, 18, 16));

        var chips = new UniformGrid { Columns = 4, Margin = new Thickness(0, 12, 0, 0) };
        var data = new (string, string)[] { ($"الإصدار {Installer.Version}", "win-x64"), ("ويندوز 10 و 11", "64 بت"), ("١٠٠ ميجا", "المساحة المطلوبة"), ("دقيقتين", "وقت التثبيت") };
        foreach (var (a, b) in data)
        {
            var sp = new StackPanel();
            var t1 = T(a, "H2"); t1.FontSize = 12.5;
            sp.Children.Add(t1); sp.Children.Add(T(b, "Muted"));
            chips.Children.Add(Card(sp, "Card", new Thickness(12, 8, 12, 8)));
        }

        var steps = new StackPanel();
        steps.Children.Add(T("الخطوات", "Muted"));
        foreach (var line in new[] { "الأسعار", "الترخيص والتفعيل", "مكان التثبيت والاختصارات", "كلمة سر قاعدة البيانات", "التثبيت", "خلصنا" })
            steps.Children.Add(T("• " + line, "Body"));
        var stepsCard = Card(steps, "Card", new Thickness(18, 12, 18, 14));
        stepsCard.Margin = new Thickness(0, 12, 0, 0);

        root.Children.Add(heroCard);
        root.Children.Add(chips);
        root.Children.Add(stepsCard);
    }

    public override IEnumerable<UIElement> StaggerItems() => ((StackPanel)Content).Children.Cast<UIElement>();
}

sealed class PricingPage : InstallerPage
{
    readonly StackPanel root = new();
    readonly (string name, string dur, string price, string note, bool hot)[] plans =
    {
        ("يومي", "يوم واحد", "٦٠", "للتجربة السريعة", false),
        ("٣٠ يوم", "شهر", "٦٠٠", "يعني ٢٠ في اليوم", false),
        ("ربع سنوي", "٣ شهور", "١٬٥٠٠", "يعني ٥٠٠ في الشهر", false),
        ("سنوي", "١٢ شهر", "٤٬٨٠٠", "يعني ٤٠٠ في الشهر", true),
        ("دائم", "مرة واحدة", "١٢٬٠٠٠", "من غير تجديد", false),
    };

    public PricingPage()
    {
        Title = "أسعار الترخيص";
        Sub = "كل الخطط بتفتح البرنامج كامل. الفرق في المدة بس. الأسعار قبل ضريبة ١٤٪.";
        Step = 2;
        Content = root;
    }

    public override void Enter(MainWindow shell)
    {
        if (root.Children.Count > 0) return;
        var grid = new UniformGrid { Columns = 5, Margin = new Thickness(0) };
        foreach (var p in plans)
        {
            var sp = new StackPanel();
            var badge = new Border
            {
                Background = (Brush)Application.Current.Resources["PrimaryBrush"], CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = p.hot ? Visibility.Visible : Visibility.Collapsed,
                Child = new TextBlock { Text = "الأكثر اختيارًا", FontSize = 9.5, Foreground = Brushes.White, FontFamily = (FontFamily)Application.Current.Resources["AppFont"] }
            };
            sp.Children.Add(badge);
            var n = T(p.name, "H2"); n.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(n);
            sp.Children.Add(T(p.dur, "Muted"));
            var priceRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            priceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            priceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var pr = T(p.price, "H1"); pr.FontSize = 26; pr.TextWrapping = TextWrapping.NoWrap;
            var cur = T("ج.م", "Muted"); cur.VerticalAlignment = VerticalAlignment.Bottom; cur.Margin = new Thickness(8, 0, 0, 7);
            Grid.SetColumn(pr, 0); Grid.SetColumn(cur, 1);
            priceRow.Children.Add(pr); priceRow.Children.Add(cur);
            sp.Children.Add(priceRow);
            var note = T(p.note, "Muted"); note.Margin = new Thickness(0, 4, 0, 10); sp.Children.Add(note);
            var order = new Button { Content = "اطلب على واتساب", Style = (Style)Application.Current.Resources[p.hot ? "PrimaryBtn" : "SecondaryBtn"], Height = 34, FontSize = 11.5 };
            order.Click += (s, e) => Wa.Open(Wa.N1, $"{Wa.Pricing}، خطة {p.name}");
            sp.Children.Add(order);
            var card = Card(sp, p.hot ? "SoftCard" : "Card", new Thickness(12, 10, 12, 12));
            card.Margin = new Thickness(4);
            if (p.hot) card.BorderBrush = (Brush)Application.Current.Resources["PrimaryBrush"];
            // hover: الكارت بيطلع شوية
            card.RenderTransform = new TranslateTransform();
            card.MouseEnter += (s, e) => Animate(card, -4);
            card.MouseLeave += (s, e) => Animate(card, 0);
            grid.Children.Add(card);
        }

        var trial = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        trial.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        trial.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var trialText = new StackPanel();
        var tt = T("جرّب ١٤ يوم مجانًا", "H2"); tt.Foreground = (Brush)Application.Current.Resources["PrimaryBrush"];
        trialText.Children.Add(tt);
        trialText.Children.Add(T("من غير كارت ومن غير التزام. البرنامج بيفتح كامل، وبياناتك بتفضل زي ما هي لو اشتركت.", "Body"));
        var trialBtn = new Button { Content = "ابدأ التجربة", Style = (Style)Application.Current.Resources["SecondaryBtn"], Height = 38, Padding = new Thickness(18, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        trialBtn.Click += (s, e) => Wa.Open(Wa.N1, Wa.Trial);
        Grid.SetColumn(trialText, 0); Grid.SetColumn(trialBtn, 1);
        trial.Children.Add(trialText); trial.Children.Add(trialBtn);
        var trialCard = Card(trial, "SoftCard", new Thickness(16, 12, 16, 12));
        trialCard.BorderBrush = (Brush)Application.Current.Resources["PrimaryBrush"];

        var inc = new UniformGrid { Columns = 5, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (a, b) in new (string, string)[] { ("كل الشاشات", "من غير حدود"), ("كل التقارير", "وتحليلات المالك"), ("النسخ الاحتياطي", "نسخة يومية"), ("التحديثات", "مجانًا"), ("الدعم", "واتساب") })
        {
            var sp = new StackPanel();
            var t1 = T(a, "H2"); t1.FontSize = 12;
            sp.Children.Add(t1); sp.Children.Add(T(b, "Muted"));
            var c = Card(sp, "Card", new Thickness(10, 8, 10, 8)); c.Margin = new Thickness(4);
            inc.Children.Add(c);
        }

        var foot = T("الأسعار بالجنيه المصري قبل ضريبة ١٤٪. عدد الأجهزة بيتحدد في السيريال اللي بيصدره المالك (من جهاز لـ٢٠). الطلب والدفع على واتساب مع المالك.", "Muted");
        foot.Margin = new Thickness(0, 10, 0, 0);

        root.Children.Add(grid);
        root.Children.Add(trialCard);
        root.Children.Add(inc);
        root.Children.Add(foot);
    }

    static void Animate(Border card, double to)
    {
        if (!MainWindow.AnimationsEnabled) { ((TranslateTransform)card.RenderTransform).Y = to; return; }
        var tt = (TranslateTransform)card.RenderTransform;
        tt.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(160))
        { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
    }

    public override IEnumerable<UIElement> StaggerItems() => ((StackPanel)Content).Children.Cast<UIElement>();
}

sealed class LicensePage : InstallerPage
{
    readonly StackPanel root = new();
    public readonly TextBox KeyBox = new() { Height = 34, Margin = new Thickness(0, 6, 0, 0), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
    public LicensePage()
    {
        Title = "الترخيص والتفعيل";
        Sub = "اقرأ الشروط. التفعيل اختياري دلوقتي وبيتم كمان من جوه البرنامج.";
        Step = 3;
        Content = root;
    }

    public override void Enter(MainWindow shell)
    {
        if (root.Children.Count > 0) return;
        var clauses = new StackPanel();
        clauses.Children.Add(T($"اتفاقية ترخيص الاستخدام، علام تكستايل {Installer.Version}", "H2"));
        foreach (var c in new[]
        {
            "١. الترخيص. البرنامج مرخّص لمصنع واحد، وممنوع إعادة بيعه أو تأجيره أو توزيعه من غير إذن كتابي من المالك.",
            "٢. بياناتك ملكك. كل اللي بتدخله ملكك إنت، وبيتحفظ على جهازك بس. مفيش حاجة بتتبعت لأي جهة.",
            "٣. النسخ الاحتياطي. إنت المسؤول عن النسخة الاحتياطية الدورية لقاعدة البيانات.",
            "٤. التحديثات. بتتثبّت فوق نسختك من غير ما تلمس بياناتك.",
            "٥. الدعم. على واتساب، وبيشمم التركيب والتدريب على حساب الترخيص الساري.",
        })
        {
            var t = T(c, "Body"); t.Margin = new Thickness(0, 8, 0, 0);
            clauses.Children.Add(t);
        }
        var keyPanel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        keyPanel.Children.Add(T("مفتاح التفعيل (اختياري)", "H2"));
        keyPanel.Children.Add(KeyBox);
        keyPanel.Children.Add(T("مش معاك مفتاح؟ سيب الخانة فاضية، البرنامج بيفتح عادي وتفعّله بعدين من شاشة الدخول.", "Muted"));
        root.Children.Add(Card(clauses, "Card", new Thickness(18, 14, 18, 16)));
        root.Children.Add(keyPanel);
    }

    public override IEnumerable<UIElement> StaggerItems() => ((StackPanel)Content).Children.Cast<UIElement>();
}

sealed class LocationPage : InstallerPage
{
    readonly StackPanel root = new();
    public readonly TextBox PathBox = new() { Height = 34, FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
    public readonly CheckBox DesktopBox = new() { Content = "اختصار على الديسكتوب", IsChecked = true };
    public readonly CheckBox StartBox = new() { Content = "اختصار في قائمة ابدأ", IsChecked = true };
    public readonly CheckBox AutoBox = new() { Content = "فتح البرنامج مع تشغيل ويندوز", IsChecked = false };
    public LocationPage()
    {
        Title = "مكان التثبيت والاختصارات";
        Sub = "اختار مكان البرنامج على الجهاز، وحدّد الاختصارات اللي عايزها.";
        Step = 4;
        Content = root;
    }

    public override void Enter(MainWindow shell)
    {
        if (root.Children.Count > 0) return;
        if (string.IsNullOrWhiteSpace(PathBox.Text)) PathBox.Text = Installer.DefaultDir;
        var pathRow = new Grid();
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var browse = new Button { Content = "تغيير", Style = (Style)Application.Current.Resources["SecondaryBtn"], Height = 34, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += (s, e) => Browse();
        Grid.SetColumn(PathBox, 0); Grid.SetColumn(browse, 1);
        pathRow.Children.Add(PathBox); pathRow.Children.Add(browse);

        var scope = new StackPanel();
        var st = T(Installer.PerUserMode ? "التثبيت لمستخدم الجهاز الحالي" : "التثبيت لكل مستخدمين الجهاز", "H2");
        st.Foreground = (Brush)Application.Current.Resources["PrimaryBrush"];
        scope.Children.Add(st);
        scope.Children.Add(T(Installer.PerUserMode
            ? "البرنامج هيتسطب في مجلدك انت، ومش محتاج صلاحية مدير. باقي المستخدمين يثبتوه لوحدهم."
            : "المصنع كله يستخدم نفس البرنامج، ومحتاج صلاحية مدير عند التثبيت.", "Body"));
        var scopeCard = Card(scope, "SoftCard", new Thickness(16, 10, 16, 12));
        scopeCard.BorderBrush = (Brush)Application.Current.Resources["PrimaryBrush"];

        var shortcuts = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        shortcuts.Children.Add(T("الاختصارات", "H2"));
        shortcuts.Children.Add(DesktopBox);
        shortcuts.Children.Add(StartBox);
        shortcuts.Children.Add(AutoBox);

        var note = new StackPanel();
        note.Children.Add(T("لو فيه نسخة قديمة مثبّتة، بتتشال الأول وبتتحل مكانها.", "Body"));
        note.Children.Add(T("قاعدة البيانات وبياناتك بتفضل زي ما هي.", "H2"));

        root.Children.Add(T("مكان تثبيت البرنامج", "H2"));
        root.Children.Add(pathRow);
        root.Children.Add(T("المساحة المطلوبة ١٠٠ ميجا.", "Muted"));
        root.Children.Add(scopeCard);
        root.Children.Add(shortcuts);
        root.Children.Add(Card(note, "SoftCard", new Thickness(16, 10, 16, 12)));
    }

    void Browse()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "مكان التثبيت" };
        if (dlg.ShowDialog() == true) PathBox.Text = dlg.FolderName;
    }

    public string TargetDir => string.IsNullOrWhiteSpace(PathBox.Text) ? Installer.DefaultDir : PathBox.Text.Trim();
    public bool Desktop => DesktopBox.IsChecked == true;
    public bool StartMenu => StartBox.IsChecked == true;
    public bool AutoStart => AutoBox.IsChecked == true;
}

sealed class DatabasePage : InstallerPage
{
    readonly StackPanel root = new();

    /// <summary>كلمة سر المدير — ظاهرة (مش نجوم) عشان المستخدم يقدر يكتبها في مكان آمن.</summary>
    public readonly TextBox AdminPassBox = new()
    {
        Height = 34,
        FontSize = 12.5,
        VerticalContentAlignment = VerticalAlignment.Center,
        FlowDirection = FlowDirection.LeftToRight,
        FontFamily = new FontFamily("Consolas")
    };

    public string AdminPassword => AdminPassBox.Text.Trim();

    public static string DefaultAdminPassword()
    {
        // من غير «;» لأنها بتتعارض مع نص اتصال قاعدة البيانات، ومن غير حروف متشابهة.
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789@#!";
        var buffer = new char[12];
        for (var i = 0; i < buffer.Length; i++)
            buffer[i] = alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)];
        return new string(buffer);
    }
    public DatabasePage()
    {
        Title = "كلمة سر قاعدة البيانات";
        Sub = "قاعدة البيانات بتتشفّر. كلمة السر بتتحدد أول ما تفتح البرنامج، مرة واحدة.";
        Step = 5;
        Content = root;
    }

    public override void Enter(MainWindow shell)
    {
        if (root.Children.Count > 0) return;

        // مكان القاعدة: بيتعرض للمعلومة، والبرنامج بيعملها أول تشغيل.
        var dbPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "allam.db");
        var pathCard = new StackPanel();
        pathCard.Children.Add(T("مكان قاعدة البيانات", "H2"));
        var pathText = T(dbPath, "Body");
        pathText.FlowDirection = FlowDirection.LeftToRight;
        pathText.FontFamily = new FontFamily("Consolas");
        pathCard.Children.Add(pathText);
        pathCard.Children.Add(T("بيتحدد تلقائي في مجلد بيانات المستخدم — مفيش داعي تغيّره.", "Muted"));

        var passCard = new StackPanel();
        passCard.Children.Add(T("كلمة سر المدير", "H2"));
        passCard.Children.Add(T("دي كلمة سر الدخول للبرنامج كمدير. مكتوبة بلون واضح عشان تكتبها في مكان آمن.", "Body"));
        AdminPassBox.Text = DefaultAdminPassword();
        AdminPassBox.Margin = new Thickness(0, 8, 0, 8);
        passCard.Children.Add(AdminPassBox);

        var defaultBtn = new Button
        {
            Content = "استخدام الإعداد الافتراضي",
            Style = (Style)Application.Current.Resources["SecondaryBtn"],
            Height = 34,
            Padding = new Thickness(16, 0, 16, 0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        defaultBtn.Click += (_, _) =>
        {
            AdminPassBox.Text = DefaultAdminPassword();
        };
        passCard.Children.Add(defaultBtn);
        passCard.Children.Add(T("تقدر تغيّرها وتكتب واحدة من عندك — ٨ حروف على الأقل.", "Muted"));

        root.Children.Add(Card(pathCard, "SoftCard", new Thickness(16, 12, 16, 14)));
        var passHost = Card(passCard, "Card", new Thickness(16, 12, 16, 14));
        passHost.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(passHost);

        var top = new StackPanel();
        top.Children.Add(T("المثبّت مش بياخد كلمة السر", "H1"));
        top.Children.Add(T("أول ما تفتح البرنامج هتظهرلك شاشة تعمل فيها حاجتين: تحدد كلمة سر قاعدة البيانات، وتاخد كود الاسترجاع.", "Body"));
        top.Children.Add(T("بعد كده كل مرة تفتح البرنامج بتدخل كلمة السر دي عشان تفتح البيانات.", "Muted"));
        var steps = new StackPanel();
        foreach (var line in new[]
        {
            "• البرنامج بيطلب كلمة سر، ٨ حروف على الأقل.",
            "• بيعرض كود استرجاع مرة واحدة بس، اكتبه في مكان آمن.",
            "• كلمة السر مش بترجع، وكود الاسترجاع هو طريقك الوحيد لو نسيتها.",
        }) { var t = T(line, "Body"); t.Margin = new Thickness(0, 4, 0, 0); steps.Children.Add(t); }
        var warn = new StackPanel();
        var wt = T("لو ضاع كود الاسترجاع ونسيت كلمة السر، البيانات مش بتفتح. مفيش طريقة تانية.", "H2");
        wt.Foreground = (Brush)Application.Current.Resources["DangerBrush"];
        warn.Children.Add(wt);
        var warnCard = Card(warn, "Card", new Thickness(16, 12, 16, 12));
        warnCard.Background = (Brush)Application.Current.Resources["DangerSoftBrush"];
        warnCard.BorderBrush = (Brush)Application.Current.Resources["DangerBrush"];
        root.Children.Add(Card(top, "Card", new Thickness(18, 14, 18, 16)));
        var sc = Card(steps, "SoftCard", new Thickness(18, 12, 18, 14)); sc.Margin = new Thickness(0, 12, 0, 0);
        warnCard.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(sc);
        root.Children.Add(warnCard);
    }

    public override IEnumerable<UIElement> StaggerItems() => ((StackPanel)Content).Children.Cast<UIElement>();
}

sealed class ProgressPage : InstallerPage
{
    readonly StackPanel root = new();
    readonly ProgressBar bar = new() { Height = 14, Minimum = 0, Maximum = 100, Foreground = (Brush)Application.Current.Resources["PrimaryBrush"], Background = (Brush)Application.Current.Resources["Surface2Brush"], BorderThickness = new Thickness(0) };
    readonly TextBlock status = new() { FontSize = 14, FontWeight = FontWeights.Bold };
    readonly TextBlock percent = new() { FontSize = 12 };
    readonly StackPanel log = new();
    public bool Done;
    double target;

    public ProgressPage()
    {
        Title = "بيتم تثبيت البرنامج";
        Sub = "استنى لحد ما التثبيت يخلص، ومتقفلش الجهاز ولا الشاشة.";
        Step = 6;
        ShowNext = false; ShowBack = false;
        status.Style = (Style)Application.Current.Resources["Body"];
        status.FontSize = 14; status.FontWeight = FontWeights.Bold;
        percent.Style = (Style)Application.Current.Resources["Muted"];
        Content = root;
    }

    public override void Enter(MainWindow shell)
    {
        if (root.Children.Count > 0) return;
        root.Children.Add(status);
        root.Children.Add(bar);
        root.Children.Add(percent);
        var logCard = Card(log, "SoftCard", new Thickness(16, 10, 16, 10));
        logCard.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(logCard);
    }

    public void Set(double pct, string msg)
    {
        target = pct;
        status.Text = msg;
        var anim = new System.Windows.Media.Animation.DoubleAnimation(pct, TimeSpan.FromMilliseconds(220))
        { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
        if (MainWindow.AnimationsEnabled) bar.BeginAnimation(ProgressBar.ValueProperty, anim);
        else bar.Value = pct;
        percent.Text = Ar((int)pct) + "٪";
        if (!msg.StartsWith("بيتم فك ملفات البرنامج"))
        {
            log.Children.Insert(0, T(msg, "Muted"));
            while (log.Children.Count > 8) log.Children.RemoveAt(log.Children.Count - 1);
        }
    }

    static string Ar(int n) { var s = ""; foreach (var c in n.ToString()) s += "٠١٢٣٤٥٦٧٨٩"[c - '0']; return s; }
}

sealed class FinishPage : InstallerPage
{
    readonly StackPanel root = new();
    public readonly CheckBox RunBox = new() { Content = "افتح البرنامج دلوقتي", IsChecked = true };
    public List<string> Notes = new();
    readonly Path tick = new() { Stroke = (Brush)Application.Current.Resources["PrimaryBrush"], StrokeThickness = 3.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Stretch = Stretch.Uniform, Margin = new Thickness(16), Data = Geometry.Parse("M 4 20 L 16 32 L 40 6") };
    public FinishPage()
    {
        Title = "تم التثبيت بنجاح";
        Sub = "علام تكستايل جاهز على الجهاز ده. ابدأ بتفعيل البرنامج ودخول أول مستخدم.";
        Step = 7;
        ShowBack = false;
        NextText = "إنهاء";
        Content = root;
    }

    public override void Enter(MainWindow shell)
    {
        if (root.Children.Count > 0) return;
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var txt = new StackPanel();
        txt.Children.Add(T("اللي جاي", "H2"));
        foreach (var l in new[]
        {
            "• البرنامج هيفتح على شاشة التفعيل، وبيا خد كود الجهاز.",
            "• بعده هتحدد كلمة سر قاعدة البيانات وتاخد كود الاسترجاع.",
            "• الترخيص بيتطلب بعد كده، والتجربة ١٤ يوم.",
        }) txt.Children.Add(T(l, "Body"));
        var badge = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(16), Background = (Brush)Application.Current.Resources["PrimarySoftBrush"] };
        badge.Child = tick;
        Grid.SetColumn(txt, 0); Grid.SetColumn(badge, 1);
        head.Children.Add(txt); head.Children.Add(badge);
        root.Children.Add(Card(head, "Card", new Thickness(18, 14, 18, 16)));

        if (Notes.Count > 0)
        {
            var warn = new StackPanel();
            var wt = T("اتعمل التثبيت، بس:", "H2");
            wt.Foreground = (Brush)Application.Current.Resources["DangerBrush"];
            warn.Children.Add(wt);
            foreach (var n in Notes) warn.Children.Add(T("· " + n, "Body"));
            var wc = Card(warn, "Card", new Thickness(16, 10, 16, 12));
            wc.Background = (Brush)Application.Current.Resources["DangerSoftBrush"];
            wc.Margin = new Thickness(0, 12, 0, 0);
            root.Children.Add(wc);
        }
        RunBox.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(RunBox);

        // علامة الصح بتترسم
        if (MainWindow.AnimationsEnabled)
        {
            var len = 60.0;
            tick.StrokeDashArray = new DoubleCollection { len, len };
            tick.StrokeDashOffset = len;
            var a = new System.Windows.Media.Animation.DoubleAnimation(len, 0, TimeSpan.FromMilliseconds(420))
            { BeginTime = TimeSpan.FromMilliseconds(120), EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
            tick.BeginAnimation(Shape.StrokeDashOffsetProperty, a);
            badge.RenderTransform = new ScaleTransform(0.8, 0.8);
            badge.RenderTransformOrigin = new Point(0.5, 0.5);
            var s = new System.Windows.Media.Animation.DoubleAnimation(0.8, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(120) };
            ((ScaleTransform)badge.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, s);
            ((ScaleTransform)badge.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, s);
        }
    }

    public bool Launch => RunBox.IsChecked == true;
}
