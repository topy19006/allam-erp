namespace AllamErp.Wpf.Theme;

/// <summary>
/// حارس الأداء: سقف ٤٠ عنصر متحرك في اللحظة، وكشف الجهاز البطيء.
///
/// لو السقف اتعدّى أو الجهاز بطيء، الحركة الجديدة ماتبدأش وبترجع لمدد v6 (90/140/220)
/// بنفس الشكل — الشاشة ماتقفش وماتتهزّش.
///
/// «جهاز بطيء» = ٢٤ إطار متتالي أبطأ من ٣٦ms (أقل من ~٢٨ إطار/ثانية) والحركة شغّالة.
/// القياس على فترات الرندر نفسها، والنتيجة بتتثبّت (latch) — الجهاز مش بيبقى سريع فجأة.
/// </summary>
public static class PerformanceGuard
{
    /// <summary>أقصى عدد عناصر متحركة في اللحظة.</summary>
    public const int MaxAnimatedElements = 40;

    /// <summary>أي إطار أطول من ده (ms) بيتحسب بطيء.</summary>
    public const int SlowFrameMs = 36;

    /// <summary>كام إطار بطيء ورا بعض يعتبروا الجهاز بطيء.</summary>
    public const int SlowFrameStreak = 24;

    static int _slowStreak;
    static bool _slowDevice;
    static int _rejected;
    static long _frames;
    static double _lastFrameMs;
    static double _slowestFrameMs;

    /// <summary>عدد العناصر المتحركة دلوقتي.</summary>
    public static int AnimatedElements => SpringMotion.ActiveElements;

    /// <summary>السقف اتعدّى؟</summary>
    public static bool IsSaturated => AnimatedElements >= MaxAnimatedElements;

    /// <summary>الجهاز اتثبت إنه بطيء.</summary>
    public static bool SlowDevice => _slowDevice;

    /// <summary>كام حركة اترفضت بسبب السقف.</summary>
    public static int Rejected => _rejected;

    /// <summary>إطارات اتقاست.</summary>
    public static long Frames => _frames;

    /// <summary>آخر إطار (ms).</summary>
    public static double LastFrameMs => _lastFrameMs;

    /// <summary>أبطأ إطار اتقاس (ms).</summary>
    public static double SlowestFrameMs => _slowestFrameMs;

    internal static void Observe(TimeSpan dt)
    {
        var milliseconds = dt.TotalMilliseconds;
        if (milliseconds <= 0) return;

        _frames++;
        _lastFrameMs = milliseconds;
        if (milliseconds > _slowestFrameMs) _slowestFrameMs = milliseconds;

        if (milliseconds > SlowFrameMs) _slowStreak++;
        else _slowStreak = 0;

        if (_slowStreak >= SlowFrameStreak) _slowDevice = true;
    }

    internal static void NoteRejected() => _rejected++;

    /// <summary>تصفير للفحص: بيرجّع الحارس لحالته الأولى.</summary>
    internal static void Reset()
    {
        _slowStreak = 0;
        _slowDevice = false;
        _rejected = 0;
        _frames = 0;
        _lastFrameMs = 0;
        _slowestFrameMs = 0;
    }

    /// <summary>تثبيت «جهاز بطيء» من الفحص.</summary>
    internal static void ForceSlowDevice(bool value) => _slowDevice = value;
}
