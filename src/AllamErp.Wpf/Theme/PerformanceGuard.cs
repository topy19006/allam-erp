using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// حارس الأداء — القرار الواحد لـ«الجهاز بطيء» اللي بيوقف الحركة الثقيلة.
///
/// القاعدة المعتمدة (ورقة الحركة): جهاز بطيء لو **عدد الأنوية ≤ ٢**، أو **وسيط زمن الإطار
/// في أول ثانيتين أكبر من ٢٤ms** (يعني أقل من ٤٠ إطار/ث). في الحالتين النظام بيرجع لمدد v6
/// (٩٠/١٤٠/٢٢٠) من غير أي تغيير في الشكل.
///
/// الحكم الأولي بيتاخد من الأنوية فورًا (قبل أي فريم)، وبعد ثانيتين من الرسم بيتأكد
/// بالقياس الفعلي — ولو اتغيّر بيتنادى ApplyMotion تاني فالتوكنز تتبدّل والحركة تقف.
/// </summary>
public static class PerformanceGuard
{
    public const int SlowCoreCount = 2;
    public const double SlowFrameMs = 24;
    public const int SampleWindowMs = 2000;

    /// <summary>
    /// تجاوز عدد الأنوية لأغراض الفحص (null = العدد الحقيقي من النظام).
    /// ليه؟ تقييد الـaffinity مش بيغيّر Environment.ProcessorCount على رانر GitHub
    /// (فضل ٤)، فشرط «أنوية ≤ ٢» ماكانش قابل للاختبار. الفحص بيحط ٢ هنا ويتأكد
    /// إن الحارس بيرجع للحركة المخفّضة — والقاعدة نفسها ما اتغيّرتش.
    /// </summary>
    public static int? CoreCountOverride { get; set; }

    /// <summary>عدد الأنوية المتاحة للعملية فعليًا (بيتأثر بـaffinity، أو بالتجاوز في الفحص).</summary>
    public static int CoreCount => CoreCountOverride ?? Environment.ProcessorCount;

    /// <summary>وسيط زمن الإطار المقاس في أول ثانيتين — ‎-1 لو لسه مفيش عيّنة.</summary>
    public static double MedianFrameMs { get; private set; } = -1;

    public static int SampleCount { get; private set; }

    /// <summary>تجاوز الحكم لأغراض الفحص (null = القاعدة زي ما هي).</summary>
    public static bool? Override { get; set; }

    /// <summary>الحكم النهائي: تجاوز صريح، وإلا القاعدة.</summary>
    public static bool SlowDevice => Override ?? Evaluate();

    /// <summary>القاعدة نفسها على القيم الحالية — بيتنادى من الفحص كمان.</summary>
    public static bool Evaluate()
    {
        if (CoreCount <= SlowCoreCount) return true;
        return MedianFrameMs > 0 && MedianFrameMs > SlowFrameMs;
    }

    /// <summary>
    /// بيبدأ من نفسه أول ما أي حد يقرأ من الحارس (أول استدعاء لـThemeService.AnimationsEnabled
    /// عند بدء التطبيق) — من غير ما نضيف سطر في App.OnStartup.
    /// </summary>
    static PerformanceGuard()
    {
        try
        {
            var dispatcher = System.Windows.Application.Current == null ? null : System.Windows.Application.Current.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(Start));
                return;
            }
            Start();
        }
        catch (Exception)
        {
            // مفيش Dispatcher (تشغيل من غير واجهة): الحكم بيفضل على عدد الأنوية.
        }
    }

    /// <summary>بيتنادى مرة عند البدء، قبل ما أي نافذة تفتح.</summary>
    public static void Start()
    {
        if (_started) return;
        _started = true;
        _clock = Stopwatch.StartNew();
        CompositionTarget.Rendering += OnFrame;
        Write($"PERF|guard-start|cores={CoreCount}|initial-slow={Evaluate()}");
    }

    /// <summary>يعيد ضبط العيّنة — للفحص اللي بيغيّر الأنوية أو بيعيد القياس.</summary>
    public static void Restart()
    {
        CompositionTarget.Rendering -= OnFrame;
        _started = false;
        _stamps.Clear();
        MedianFrameMs = -1;
        SampleCount = 0;
        _verdict = null;
        Start();
    }

    static void OnFrame(object sender, EventArgs e)
    {
        if (_clock == null) return;
        var elapsed = _clock.Elapsed.TotalMilliseconds;
        _stamps.Add(elapsed);
        if (elapsed < SampleWindowMs) return;

        CompositionTarget.Rendering -= OnFrame;
        _clock.Stop();
        SampleCount = _stamps.Count;

        var deltas = new List<double>();
        for (var i = 1; i < _stamps.Count; i++) deltas.Add(_stamps[i] - _stamps[i - 1]);
        if (deltas.Count > 0)
        {
            deltas.Sort();
            MedianFrameMs = deltas[deltas.Count / 2];
        }

        var slow = Evaluate();
        Write($"PERF|guard-verdict|cores={CoreCount}|medianFrameMs={MedianFrameMs:0.0}|frames={SampleCount}|slow={slow}");
        if (_verdict == slow) return;

        _verdict = slow;
        // الحكم اتغيّر بعد القياس: نعيد تركيب ورقة الحركة عشان كل حاجة تاخد المدد الجديدة.
        try { ThemeService.ApplyMotion(); } catch (Exception) { Write("PERF|guard-apply-failed"); }
    }

    static bool _started;
    static bool? _verdict;
    static Stopwatch _clock;
    static readonly List<double> _stamps = new();

    static void Write(string line)
    {
        // الكونسول بيتقرأ في تشغيل الفحص، وSerilog في سجل البرنامج العادي.
        try { Console.WriteLine(line); } catch (Exception) { /* مفيش كونسول */ }
        try { Serilog.Log.Information("{Line}", line); } catch (Exception) { /* السجل لسه مش متظبط */ }
    }
}
