using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.UiSnapshot;

/// <summary>
/// إثبات الحركة والأداء (--motion-proof) — بيقيس التشغيل الحقيقي مش الأرقام المكتوبة:
///   • زمن انتقال الشاشة: خروج اللقطة القديمة والدخول الجديد، والتجاوز بالبكسل.
///   • عدد العناصر المتحركة في اللحظة (السقف ٤٠) وهل فيه حركة ليَّاوت ممنوعة.
///   • الـFPS وقت الحركة، زمن أول رسم، والذاكرة قبل وبعد عشر انتقالات.
///   • fallback «تقليل الحركة»: بيتأكد إن الحركة بتقف فعلًا وإن الشكل ما اتغيّرش (مقارنة بكسل).
///   • أرقام السبرينج تحليليًا من (stiffness, damping) — مرجع مستقل عن التنفيذ.
///
/// كل القياسات من إطار الرسم نفسه (CompositionTarget.Rendering)، مش من عدّاد حائط.
/// </summary>
public static class MotionProof
{
    // أرقام المواصفة الملزمة — ورقة الحركة المعتمدة «ملموس»
    const double SpecStiffness = 520;
    const double SpecDampingA = 38;
    const double SpecOvershootB = 4;
    const double SpecScreenMs = 260;      // انتقال الشاشة كامل
    const double SpecScreenExitMs = 90;   // خروج اللقطة القديمة
    const double SpecScreenEnterMs = 170; // دخول الشاشة الجديدة
    const double SpecNavOverlapMs = 40;   // تداخل الدخول
    const double SpecHoverMs = 90;        // تحديث/تحويم
    const double SpecPressMs = 140;       // ضغط
    const double SpecMenuMs = 220;        // قائمة/بنل
    const double SpecCounterMs = 480;     // العدّاد
    const double SpecStaggerMs = 40;      // تأخير البطاقات
    const int SpecMaxMoving = 40;
    const int SpecMaxCards = 6;

    // مدد v6 اللي المفروض الـfallback يرجع لها
    const double FallbackFastMs = 90;
    const double FallbackBaseMs = 140;
    const double FallbackSlowMs = 220;

    sealed class FrameSample
    {
        public double T;
        public double Opacity;
        public double Y;
        public double Scale;
        public double GhostOpacity;
        public bool GhostVisible;
        public int Moving;
    }

    /// <summary>حالة عنصر في لقطة واحدة — بنقارنها باللقطة اللي قبلها عشان نعرف هو اتحرك فعلًا ولا لأ.</summary>
    struct ElementState
    {
        public double Opacity;
        public double X;
        public double Y;
        public double ScaleX;
        public double ScaleY;
    }

    sealed class TransitionRun
    {
        public string From = "";
        public string To = "";
        public string Mode = "motion";
        public List<FrameSample> Frames = new List<FrameSample>();
        public double FirstPaintMs = -1;
        public double GhostGoneMs = -1;
        public double SettleMs = -1;
        public double StartOffsetPx;
        public double OvershootPx;
        public double ScaleOvershoot;
        public int MaxMoving;
        public int LayoutMovers;
        public double MedianFps;
        public double WorstFps;
        public double MedianFrameMs;
        public double MemoryMb;
        public double GhostVisibleAtMs = -1;
    }

    public static int Run(Window window, ShellViewModel shell, string[] args)
    {
        var outDir = ValueOf(args, "--out-dir") ?? "motion-proof";
        Directory.CreateDirectory(outDir);

        var screens = (ValueOf(args, "--screens") ?? "Dashboard,Stock")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();
        var repeats = IntOf(ValueOf(args, "--repeats"), 3);
        var windowMs = IntOf(ValueOf(args, "--window-ms"), 900);
        var gate = args.Contains("--gate");
        var weak = args.Contains("--weak");

        var markdown = new StringBuilder();
        var problems = new List<string>();

        markdown.AppendLine("# إثبات الحركة والأداء — تشغيل حقيقي");
        markdown.AppendLine();
        markdown.AppendLine($"- التاريخ: {DateTime.Now:yyyy-MM-dd HH:mm}");
        markdown.AppendLine($"- الشاشات: {string.Join(", ", screens)} · التكرار: {repeats}");
        markdown.AppendLine("- **البيئة: `windows-latest`، software rendering، من غير GPU** — وأداة القياس نفسها "
            + "بترسم بـ`RenderTargetBitmap` على الـCPU.");
        markdown.AppendLine("- **أرقام الـFPS والزمن حد أعلى لأداء البرنامج، مش قياس لتجربة المستخدم** على جهاز فيه كارت شاشة. "
            + "ممنوع تبني عليها قرار أداء.");
        markdown.AppendLine("- **الأرقام الهندسية موثوقة** (إزاحة البداية، التجاوز، عدد العناصر اللي بتتحرك فعلًا). "
            + "الأرقام الزمنية لأ: اتجاه الفرق بين تشغيلين حقيقي، لكن القيمة المطلقة متضخّمة على الرَنر.");
        markdown.AppendLine($"- جهاز ضعيف محاكى: {(weak ? "أيوه (٢ أنوية + حد ذاكرة من الـworkflow)" : "لأ")}");
        markdown.AppendLine();

        if (weak) ApplyWeakDevice(markdown);

        SpringSection(markdown);

        var host = FindByName<ContentControl>(window, "ScreenHost");
        var ghost = FindByName<Image>(window, "ScreenGhost");
        if (host == null)
        {
            Console.WriteLine("MOTION-PROOF: FAIL — مفيش ScreenHost في الشل");
            return 1;
        }

        // الحركة بتتفرض مفتوحة: الـrunner غالبًا الحركة مقفولة فيه، وإحنا بنقيس الانتقال الكامل.
        // في وضع «جهاز ضعيف» بنسيب القرار لحارس الأداء نفسه ونقيس اللي بيحصل فعلًا.
        if (weak)
        {
            AllamErp.Wpf.Theme.ThemeService.AnimationOverride = null;
            // تقييد الـaffinity لوحده مش بيغيّر عدد الأنوية اللي .NET بيقراه على رانر GitHub،
            // فبنستخدم مفتاح الفحص الصريح عشان شرط «أنوية ≤ ٢» يتغطى فعلًا.
            AllamErp.Wpf.Theme.PerformanceGuard.CoreCountOverride = 2;
            AllamErp.Wpf.Theme.PerformanceGuard.Restart();
            Pump(2400);
            markdown.AppendLine("### حارس الأداء");
            markdown.AppendLine();
            markdown.AppendLine($"- الأنوية الحقيقية: **{Environment.ProcessorCount}** · الأنوية اللي الحارس شايفها: "
                + $"**{AllamErp.Wpf.Theme.PerformanceGuard.CoreCount}** (تجاوز فحص) · وسيط زمن الإطار: "
                + $"**{Fmt(AllamErp.Wpf.Theme.PerformanceGuard.MedianFrameMs)}ms** ({AllamErp.Wpf.Theme.PerformanceGuard.SampleCount} عيّنة) · "
                + $"جهاز بطيء: **{(AllamErp.Wpf.Theme.PerformanceGuard.SlowDevice ? "أيوه" : "لأ")}**");
            markdown.AppendLine();
            if (!AllamErp.Wpf.Theme.PerformanceGuard.SlowDevice)
                problems.Add("وضع الجهاز الضعيف ما اتفعّلش: الحارس شايف الجهاز سريع");
            if (AllamErp.Wpf.Theme.PerformanceGuard.CoreCount > 2)
                problems.Add($"مفتاح الأنوية ما اشتغلش: الحارس شايف {AllamErp.Wpf.Theme.PerformanceGuard.CoreCount}");
        }
        else
        {
            AllamErp.Wpf.Theme.ThemeService.AnimationOverride = true;
            AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
        }
        Pump(200);

        // تسخين: أول فتح للشاشة الثقيلة بيبني الجداول، والقياس على شاشة سخنة.
        shell.ShowScreen(screens[0]);
        Pump(2000);
        if (screens.Count > 1) { shell.ShowScreen(screens[1]); Pump(1200); }

        var runs = new List<TransitionRun>();
        markdown.AppendLine("## انتقال الشاشات");
        markdown.AppendLine();
        markdown.AppendLine("| من | إلى | أول رسم | اللقطة شفافة ١٠٠٪ | استقر | إزاحة البداية | تجاوز | عناصر متحركة | FPS وسيط | أسوأ إطار |");
        markdown.AppendLine("|---|---|---|---|---|---|---|---|---|---|");

        for (var i = 0; i < screens.Count; i++)
        {
            var from = screens[i];
            var to = screens[(i + 1) % screens.Count];
            if (to == from) continue;

            var samples = new List<TransitionRun>();
            for (var r = 0; r < Math.Max(1, repeats); r++)
                samples.Add(Measure(shell, host, ghost, from, to, windowMs));

            var best = samples.OrderBy(s => s.SettleMs).ElementAt(samples.Count / 2);
            runs.Add(best);

            markdown.AppendLine($"| {from} | {to} | {Fmt(best.FirstPaintMs)}ms | {Fmt(best.GhostGoneMs)}ms | "
                + $"{Fmt(best.SettleMs)}ms | {Fmt(best.StartOffsetPx)}px | {Fmt(best.OvershootPx)}px | "
                + $"{best.MaxMoving} | {Fmt(best.MedianFps)} | {Fmt(best.WorstFps)} |");

            // البوابة: الأرقام المتوقعة للاتجاه الجديد. لو المحرك لسه v6 هتفشل — وده المطلوب نعرفه.
            // المعيار: استقرار السبرينج المحسوب من أرقامه (MotionTokens)، مش رقم الورقة 260.
            // 260ms مدة الانتقال المعلنة، والتنفيذ بيستقر عند ~٢١٦ms — الفرق مش «حركة بتتقص».
            var expectedSettleMs = AllamErp.Wpf.Theme.MotionTokens.SettleMs(AllamErp.Wpf.Theme.SpringProfile.Screen);
            var settleTolerance = Math.Max(45, expectedSettleMs * 0.2);
            if (!weak && Math.Abs(best.SettleMs - expectedSettleMs) > settleTolerance)
                problems.Add($"{to}: الانتقال استقر عند {Fmt(best.SettleMs)}ms — المتوقع استقرار السبرينج {expectedSettleMs}ms (±{settleTolerance:0})");
            if (!weak && best.GhostGoneMs > 0 && Math.Abs(best.GhostGoneMs - SpecScreenExitMs) > 40)
                problems.Add($"{to}: اللقطة القديمة اختفت عند {Fmt(best.GhostGoneMs)}ms — المتوقع {SpecScreenExitMs}ms ±٤٠");
            if (best.OvershootPx > 1.0)
                problems.Add($"{to}: انتقال الشاشة بيتجاوز {Fmt(best.OvershootPx)}px — سبرينج A بدون تجاوز");
            if (best.MaxMoving > SpecMaxMoving)
                problems.Add($"{to}: {best.MaxMoving} عنصر متحرك في اللحظة — السقف {SpecMaxMoving}");
            if (best.LayoutMovers > 0)
                problems.Add($"{to}: {best.LayoutMovers} عنصر بيتحرك بتغيير مقاس (ممنوع — Transform وOpacity بس)");
            if (best.FirstPaintMs < 0)
                problems.Add($"{to}: مفيش ولا إطار رسم بعد الانتقال");
        }
        markdown.AppendLine();

        // ===== fallback «تقليل الحركة» =====
        markdown.AppendLine("## fallback: تقليل الحركة");
        markdown.AppendLine();
        var reducedTarget = screens.Count > 1 ? screens[1] : screens[0];
        var reducedFrom = screens[0];

        // الشكل في الوضع العادي (الحركة مفتوحة) — مرجع المقارنة
        AllamErp.Wpf.Theme.ThemeService.AnimationOverride = true;
        AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
        shell.ShowScreen(reducedTarget);
        Pump(1200);
        var normalShot = CaptureShot(window);
        var normalPixels = PixelsOf(normalShot);
        ScreenCapture.Save(normalShot, Path.Combine(outDir, "shape-normal.png"));

        AllamErp.Wpf.Theme.ThemeService.AnimationOverride = false;
        AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
        Pump(150);
        var reducedRun = Measure(shell, host, ghost, reducedFrom, reducedTarget, windowMs);
        var reducedShot = CaptureShot(window);
        var reducedPixels = PixelsOf(reducedShot);
        ScreenCapture.Save(reducedShot, Path.Combine(outDir, "shape-reduced.png"));

        var reducedOffset = reducedRun.Frames.Count == 0 ? 0 : reducedRun.Frames.Max(f => Math.Abs(f.Y));
        var reducedScale = reducedRun.Frames.Count == 0 ? 0 : reducedRun.Frames.Max(f => Math.Abs(f.Scale - 1));
        var reducedGhost = reducedRun.Frames.Any(f => f.GhostVisible);
        var shapeDiff = DiffPercent(normalPixels, reducedPixels);

        markdown.AppendLine($"- أقصى إزاحة رأسية في وضع تقليل الحركة: **{Fmt(reducedOffset)}px** (المطلوب ٠)");
        markdown.AppendLine($"- أقصى تغيّر مقاس في وضع تقليل الحركة: **{Fmt(reducedScale * 100)}%** (المطلوب ٠)");
        markdown.AppendLine($"- لقطة قديمة ظهرت في وضع تقليل الحركة: **{(reducedGhost ? "أيوه" : "لأ")}**");
        markdown.AppendLine($"- زمن الظهور في وضع تقليل الحركة: **{Fmt(reducedRun.SettleMs)}ms** (مدد v6: ٩٠/١٤٠/٢٢٠)");
        markdown.AppendLine($"- فرق الشكل عن الوضع العادي: **{Fmt(shapeDiff)}%** من البكسلات (المسموح ≤ ٠٫٢٪)");
        markdown.AppendLine();

        if (reducedOffset > 0.6) problems.Add($"تقليل الحركة لسه بتحرك الشاشة {Fmt(reducedOffset)}px");
        if (reducedScale > 0.002) problems.Add($"تقليل الحركة لسه بتغيّر المقاس {Fmt(reducedScale * 100)}%");
        if (reducedGhost) problems.Add("تقليل الحركة لسه بتاخد لقطة للشاشة القديمة");
        if (shapeDiff > 0.2) problems.Add($"تقليل الحركة غيّر الشكل: {Fmt(shapeDiff)}% من البكسلات مختلفة");
        if (reducedRun.SettleMs > FallbackSlowMs + 60)
            problems.Add($"تقليل الحركة بتاخد {Fmt(reducedRun.SettleMs)}ms — مدد v6 ٩٠/١٤٠/٢٢٠");

        // ===== تقليل الحركة (إعدادات ويندوز): الانتقال بيتقفل خالص، مش بيقصر =====
        AllamErp.Wpf.Navigation.ShellMotionSpec.ReducedMotionOverride = true;
        Pump(150);
        var offRun = Measure(shell, host, ghost, reducedFrom, reducedTarget, windowMs);
        AllamErp.Wpf.Navigation.ShellMotionSpec.ReducedMotionOverride = null;
        markdown.AppendLine($"- تقليل الحركة: زمن الظهور **{Fmt(offRun.SettleMs)}ms** (المطلوب ٠) · لقطة قديمة ظهرت: **{(offRun.Frames.Any(f => f.GhostVisible) ? "أيوه" : "لأ")}**");
        markdown.AppendLine();
        if (offRun.SettleMs > 60)
            problems.Add($"تقليل الحركة لسه بتاخد {Fmt(offRun.SettleMs)}ms — المفروض فوري (٠ms)");
        if (offRun.Frames.Any(f => f.GhostVisible))
            problems.Add("تقليل الحركة لسه بتعرض لقطة الشاشة القديمة");

        AllamErp.Wpf.Theme.ThemeService.AnimationOverride = null;
        AllamErp.Wpf.Theme.ThemeService.ApplyMotion();

        // ===== الذاكرة: عشر انتقالات =====
        markdown.AppendLine("## الذاكرة");
        markdown.AppendLine();
        var process = Process.GetCurrentProcess();
        process.Refresh();
        var beforeMb = process.WorkingSet64 / 1024.0 / 1024.0;
        for (var i = 0; i < 10; i++)
        {
            shell.ShowScreen(screens[i % screens.Count]);
            Pump(420);
        }
        process.Refresh();
        var afterMb = process.WorkingSet64 / 1024.0 / 1024.0;
        markdown.AppendLine($"- working set قبل عشر انتقالات: **{beforeMb:0.0} ميجا** · بعدها: **{afterMb:0.0} ميجا** "
            + $"· الفرق **{(afterMb - beforeMb):+0.0;-0.0;0.0} ميجا**");
        markdown.AppendLine();
        if (afterMb - beforeMb > 120)
            problems.Add($"الذاكرة زادت {afterMb - beforeMb:0} ميجا بعد عشر انتقالات — تسريب محتمل");

        // ===== الخلاصة =====
        markdown.AppendLine("## النتيجة");
        markdown.AppendLine();
        if (problems.Count == 0)
        {
            markdown.AppendLine("**MOTION-PROOF: PASS** — كل القياسات جوه الحد.");
        }
        else
        {
            markdown.AppendLine($"**MOTION-PROOF: FAIL ({problems.Count})**");
            markdown.AppendLine();
            foreach (var problem in problems) markdown.AppendLine($"- {problem}");
        }

        File.WriteAllText(Path.Combine(outDir, "motion-proof.md"), markdown.ToString(), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "motion-proof.json"), BuildJson(runs, reducedRun, shapeDiff, problems, weak), Encoding.UTF8);

        Console.WriteLine(markdown.ToString());
        foreach (var problem in problems) Console.WriteLine($"MOTION-PROOF-FAIL: {problem}");
        Console.WriteLine(problems.Count == 0 ? "MOTION-PROOF: PASS" : $"MOTION-PROOF: FAIL ({problems.Count})");

        return gate && problems.Count > 0 ? 1 : 0;
    }

    /// <summary>انتقال واحد مقاس بالإطارات: بيبدأ التسجيل، بيتنقل، وبيسيب الـdispatcher يرسم.</summary>
    static TransitionRun Measure(ShellViewModel shell, ContentControl host, Image ghost, string from, string to, int windowMs)
    {
        shell.ShowScreen(from);
        Pump(1000);

        var result = new TransitionRun { From = from, To = to };
        var frames = new List<FrameSample>();
        var bounds = new Dictionary<DependencyObject, Rect>();
        var states = new Dictionary<DependencyObject, ElementState>();
        var layoutMovers = new HashSet<DependencyObject>();
        var watch = new Stopwatch();
        var sampling = false;
        var tick = 0;

        EventHandler onFrame = (_, __) =>
        {
            if (!sampling) return;
            var sample = new FrameSample { T = watch.Elapsed.TotalMilliseconds, Opacity = host.Opacity };
            HostMotion(host, out var y, out var scale);
            sample.Y = y;
            sample.Scale = scale;
            if (ghost != null)
            {
                sample.GhostOpacity = ghost.Opacity;
                sample.GhostVisible = ghost.Visibility == Visibility.Visible && ghost.Source != null;
            }

            // العدّ بيتعمل كل إطار: لو اتخطّى إطار، الحركة اللي بتخلص في أول ٦٠ms (الستاجر)
            // بتضيع والرقم يطلع صفر. تكلفة المشي على الشجرة مقبولة، وده نفس اللي كان بيتعمل
            // كل تاني إطار قبل كده.
            tick++;
            sample.Moving = CountMoving(host, bounds, layoutMovers, states);
            frames.Add(sample);
        };

        CompositionTarget.Rendering += onFrame;
        sampling = true;
        watch.Start();
        shell.ShowScreen(to);
        Pump(windowMs);
        sampling = false;
        watch.Stop();
        CompositionTarget.Rendering -= onFrame;

        result.Frames = frames;
        result.LayoutMovers = layoutMovers.Count;

        if (frames.Count == 0) return result;

        result.FirstPaintMs = frames[0].T;
        result.MaxMoving = frames.Max(f => f.Moving);
        result.StartOffsetPx = frames.Max(f => Math.Abs(f.Y));
        result.OvershootPx = frames.Max(f => f.Y);
        result.ScaleOvershoot = frames.Max(f => f.Scale) - 1;

        // «اللقطة اختفت» = شفافيتها وصلت صفر (٩٠ms في المواصفة).
        // قياس اختفاء العنصر نفسه بيحصل بعد ما الستوري بورد كله يخلص، فبيقرا أطول من الحقيقة.
        var faded = frames.FirstOrDefault(f => f.GhostVisible && f.GhostOpacity <= 0.02);
        if (faded != null)
        {
            result.GhostGoneMs = faded.T;
        }
        else
        {
            var gone = frames.FirstOrDefault(f => !f.GhostVisible && f.T > 20);
            result.GhostGoneMs = gone == null ? -1 : gone.T;
        }
        var ghostSeen = frames.FirstOrDefault(f => f.GhostVisible);
        result.GhostVisibleAtMs = ghostSeen == null ? -1 : ghostSeen.T;

        var settled = frames.LastOrDefault(f => Math.Abs(f.Y) > 0.5 || Math.Abs(f.Scale - 1) > 0.002 || f.Opacity < 0.995);
        result.SettleMs = settled == null ? frames[0].T : settled.T;

        var deltas = new List<double>();
        for (var i = 1; i < frames.Count; i++) deltas.Add(frames[i].T - frames[i - 1].T);
        if (deltas.Count > 0)
        {
            deltas.Sort();
            result.MedianFrameMs = deltas[deltas.Count / 2];
            result.MedianFps = result.MedianFrameMs > 0.01 ? 1000.0 / result.MedianFrameMs : 0;
            var worst = deltas[deltas.Count - 1];
            result.WorstFps = worst > 0.01 ? 1000.0 / worst : 0;
        }

        result.MemoryMb = Process.GetCurrentProcess().WorkingSet64 / 1024.0 / 1024.0;
        return result;
    }

    /// <summary>
    /// عدد العناصر اللي **بتتحرك فعلًا** بين اللقطة دي واللي قبلها.
    ///
    /// قبل كده كان بيعتبر أي عنصر عليه `RenderTransform` مش حيادي «متحرك» — يعني ترانسفورم ثابت
    /// زي `TranslateTransform Y=12` كان بيتحسب حركة، والرقم كان بيطلع أكبر من الحقيقة
    /// (Stock طلع ٣٧ وهو مش كده). دلوقتي بنقارن شفافية وإزاحة وتكبير كل عنصر باللقطة اللي فاتت،
    /// والعنصر بيتحسب بس لو اتغيّر فعلًا. أول لقطة مابتتحسبش (مفيش اللي نقارن بيه).
    /// </summary>
    static int CountMoving(DependencyObject root, Dictionary<DependencyObject, Rect> bounds,
        HashSet<DependencyObject> layoutMovers, Dictionary<DependencyObject, ElementState> states)
    {
        var moving = 0;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element)
            {
                var current = new ElementState { Opacity = element.Opacity };
                var transform = element.RenderTransform;
                if (transform is TranslateTransform translate)
                {
                    current.X = translate.X;
                    current.Y = translate.Y;
                    current.ScaleX = 1;
                    current.ScaleY = 1;
                }
                else if (transform is ScaleTransform scaleTransform)
                {
                    current.ScaleX = scaleTransform.ScaleX;
                    current.ScaleY = scaleTransform.ScaleY;
                }
                else if (transform is TransformGroup group)
                {
                    foreach (var inner in group.Children)
                    {
                        if (inner is TranslateTransform t)
                        {
                            current.X += t.X;
                            current.Y += t.Y;
                        }
                        else if (inner is ScaleTransform sc)
                        {
                            current.ScaleX = sc.ScaleX;
                            current.ScaleY = sc.ScaleY;
                        }
                    }
                }

                var isMoving = false;
                if (states.TryGetValue(element, out var previous))
                {
                    isMoving = Math.Abs(previous.Opacity - current.Opacity) > 0.001
                               || Math.Abs(previous.X - current.X) > 0.05
                               || Math.Abs(previous.Y - current.Y) > 0.05
                               || Math.Abs(previous.ScaleX - current.ScaleX) > 0.0005
                               || Math.Abs(previous.ScaleY - current.ScaleY) > 0.0005;
                }

                states[element] = current;

                if (isMoving)
                {
                    moving++;
                    var box = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
                    if (bounds.TryGetValue(element, out var previousBox))
                    {
                        if (Math.Abs(previousBox.Width - box.Width) > 1 || Math.Abs(previousBox.Height - box.Height) > 1)
                            layoutMovers.Add(element);
                    }
                    bounds[element] = box;
                }
            }

            moving += CountMoving(child, bounds, layoutMovers, states);
        }

        return moving;
    }

    static bool HasMotion(Transform transform)
    {
        if (transform == null || transform == Transform.Identity) return false;
        if (transform is TranslateTransform translate)
            return Math.Abs(translate.X) > 0.5 || Math.Abs(translate.Y) > 0.5;
        if (transform is ScaleTransform scale)
            return Math.Abs(scale.ScaleX - 1) > 0.005 || Math.Abs(scale.ScaleY - 1) > 0.005;
        if (transform is MatrixTransform matrix)
        {
            var m = matrix.Matrix;
            return Math.Abs(m.M11 - 1) > 0.005 || Math.Abs(m.M22 - 1) > 0.005
                || Math.Abs(m.OffsetX) > 0.5 || Math.Abs(m.OffsetY) > 0.5;
        }
        if (transform is TransformGroup group)
        {
            foreach (var child in group.Children)
                if (HasMotion(child)) return true;
        }
        return false;
    }

    /// <summary>
    /// حركة الشاشة الحالية: إزاحة رأسية + مقياس. بتقرا TransformGroup (ترانسليت + سكيل)
    /// وأي شكل تاني (MatrixTransform / ترانسفورم واحد) من المصفوفة الناتجة — عشان القياس
    /// ما يبقاش مربوط بشكل ترانسفورم معيّن.
    /// </summary>
    static void HostMotion(ContentControl host, out double y, out double scale)
    {
        y = 0;
        scale = 1;
        var transform = host.RenderTransform;
        if (transform == null || transform == Transform.Identity) return;

        if (transform is TransformGroup group && group.Children.Count >= 2)
        {
            if (group.Children[0] is TranslateTransform translate) y = translate.Y;
            if (group.Children[1] is ScaleTransform scaleTransform) scale = scaleTransform.ScaleX;
            return;
        }

        var matrix = transform.Value;
        y = matrix.OffsetY;
        scale = matrix.M11;
    }

    static BitmapSource CaptureShot(Window window) => ScreenCapture.Capture(window, 0, out _);

    static byte[] PixelsOf(BitmapSource shot)
    {
        var stride = shot.PixelWidth * 4;
        var buffer = new byte[stride * shot.PixelHeight];
        shot.CopyPixels(buffer, stride, 0);
        return buffer;
    }

    static double DiffPercent(byte[] a, byte[] b)
    {
        var length = Math.Min(a.Length, b.Length);
        if (length == 0) return 100;
        var different = 0;
        var total = 0;
        for (var i = 0; i + 3 < length; i += 4)
        {
            total++;
            if (Math.Abs(a[i] - b[i]) > 8 || Math.Abs(a[i + 1] - b[i + 1]) > 8 || Math.Abs(a[i + 2] - b[i + 2]) > 8)
                different++;
        }
        return total == 0 ? 100 : different * 100.0 / total;
    }

    /// <summary>حساب السبرينج تحليليًا — مرجع مستقل عن التنفيذ، بيتقارن بيه القياس.</summary>
    static void SpringSection(StringBuilder markdown)
    {
        var a = SpringStats(SpecStiffness, SpecDampingA);
        var dampingForB = DampingForOvershoot(SpecStiffness, SpecOvershootB);
        var b = SpringStats(SpecStiffness, dampingForB);

        markdown.AppendLine("## أرقام السبرينج (تحليلي)");
        markdown.AppendLine();
        markdown.AppendLine("| السبرينج | k | c | ζ | التجاوز | استقرار ١٪ | استقرار ٠٫٥٪ |");
        markdown.AppendLine("|---|---|---|---|---|---|---|");
        markdown.AppendLine($"| A (أسطح وانتقالات) | {SpecStiffness} | {SpecDampingA} | {a[0]:0.000} | {a[1]:0.00}% | {a[2]:0}ms | {a[3]:0}ms |");
        markdown.AppendLine($"| B (أزرار، تجاوز {SpecOvershootB}%) | {SpecStiffness} | {dampingForB:0.0} | {b[0]:0.000} | {b[1]:0.00}% | {b[2]:0}ms | {b[3]:0}ms |");
        markdown.AppendLine();
        markdown.AppendLine($"- سبرينج B بتجاوز {SpecOvershootB}٪ محتاج **damping ≈ {dampingForB:0.0}** — نفس الـstiffness، سرعة الاستقرار {b[2]:0}ms مقابل {a[2]:0}ms لـA.");
        markdown.AppendLine($"- الهدف المعلن {SpecScreenMs}ms (ورقة الحركة) أقرب لاستقرار ١٪ لـA ({a[2]:0}ms)؛ لو المطلوب ٠٫٥٪ فالرقم {a[3]:0}ms.");
        markdown.AppendLine();
    }

    static double[] SpringStats(double stiffness, double damping, double mass = 1.0)
    {
        var omega = Math.Sqrt(stiffness / mass);
        var zeta = damping / (2 * Math.Sqrt(stiffness * mass));
        var overshoot = 0.0;
        if (zeta < 1) overshoot = Math.Exp(-Math.PI * zeta / Math.Sqrt(1 - zeta * zeta)) * 100;
        var settleOne = Math.Log(100.0) / (zeta * omega) * 1000;
        var settleHalf = Math.Log(200.0) / (zeta * omega) * 1000;
        return new[] { zeta, overshoot, settleOne, settleHalf };
    }

    static double DampingForOvershoot(double stiffness, double overshootPercent)
    {
        var ratio = overshootPercent / 100.0;
        var ln = Math.Log(ratio);
        var zeta = -ln / Math.Sqrt(Math.PI * Math.PI + ln * ln);
        return 2 * zeta * Math.Sqrt(stiffness);
    }

    static void ApplyWeakDevice(StringBuilder markdown)
    {
        try
        {
            Process.GetCurrentProcess().ProcessorAffinity = (IntPtr)3; // أول نواتين بس
            markdown.AppendLine("- الأنوية المتاحة للعملية: ٢ (affinity) — محاكاة جهاز ضعيف.");
        }
        catch (Exception exception)
        {
            markdown.AppendLine($"- تعذّر تقييد الأنوية: {exception.Message}");
        }

        var limit = Environment.GetEnvironmentVariable("DOTNET_GCHeapHardLimit");
        var limitMb = -1.0;
        if (!string.IsNullOrWhiteSpace(limit))
        {
            var hex = limit.Trim();
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(2);
            if (long.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var bytes))
                limitMb = bytes / 1024.0 / 1024.0;
        }
        markdown.AppendLine(limitMb > 0
            ? $"- حد الذاكرة (GC heap): {limitMb:0} ميجا."
            : "- حد الذاكرة: مش مضبوط (شغّل من الـworkflow بـDOTNET_GCHeapHardLimit).");
        markdown.AppendLine();
    }

    static string BuildJson(List<TransitionRun> runs, TransitionRun reduced, double shapeDiff, List<string> problems, bool weak)
    {
        var builder = new StringBuilder();
        builder.Append("{\"weak\":").Append(weak ? "true" : "false");
        builder.Append(",\"runs\":[");
        for (var i = 0; i < runs.Count; i++)
        {
            if (i > 0) builder.Append(',');
            var run = runs[i];
            builder.Append('{')
                .Append("\"from\":\"").Append(run.From).Append("\",")
                .Append("\"to\":\"").Append(run.To).Append("\",")
                .Append("\"firstPaintMs\":").Append(Fmt(run.FirstPaintMs)).Append(',')
                .Append("\"ghostGoneMs\":").Append(Fmt(run.GhostGoneMs)).Append(',')
                .Append("\"settleMs\":").Append(Fmt(run.SettleMs)).Append(',')
                .Append("\"startOffsetPx\":").Append(Fmt(run.StartOffsetPx)).Append(',')
                .Append("\"overshootPx\":").Append(Fmt(run.OvershootPx)).Append(',')
                .Append("\"maxMoving\":").Append(run.MaxMoving).Append(',')
                .Append("\"layoutMovers\":").Append(run.LayoutMovers).Append(',')
                .Append("\"medianFps\":").Append(Fmt(run.MedianFps)).Append(',')
                .Append("\"worstFps\":").Append(Fmt(run.WorstFps)).Append(',')
                .Append("\"frames\":").Append(run.Frames.Count)
                .Append('}');
        }
        builder.Append("],\"reduced\":{")
            .Append("\"settleMs\":").Append(Fmt(reduced.SettleMs)).Append(',')
            .Append("\"offsetPx\":").Append(Fmt(reduced.Frames.Count == 0 ? 0 : reduced.Frames.Max(f => Math.Abs(f.Y)))).Append(',')
            .Append("\"shapeDiffPercent\":").Append(Fmt(shapeDiff))
            .Append("},\"problems\":[");
        for (var i = 0; i < problems.Count; i++)
        {
            if (i > 0) builder.Append(',');
            builder.Append('"').Append(problems[i].Replace("\\", "/").Replace("\"", "'")).Append('"');
        }
        builder.Append("]}");
        return builder.ToString();
    }

    static string Fmt(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "0";
        return value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
    }

    static T FindByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        if (root is T element && element.Name == name) return element;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindByName<T>(VisualTreeHelper.GetChild(root, i), name);
            if (found != null) return found;
        }
        return null;
    }

    static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(Math.Max(1, milliseconds)),
            DispatcherPriority.Background,
            (_, __) => frame.Continue = false,
            Dispatcher.CurrentDispatcher);
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    static string ValueOf(string[] args, string name)
    {
        var index = Array.LastIndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    static int IntOf(string text, int fallback)
    {
        return int.TryParse(text, out var value) && value > 0 ? value : fallback;
    }
}
