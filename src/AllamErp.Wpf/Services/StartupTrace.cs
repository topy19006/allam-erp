using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace AllamErp.Wpf.Services;

/// <summary>
/// توقيتات الإقلاع (بند الأداء): بيقيس من لحظة إنشاء العملية (دبل كليك) لحد ما الشاشة تبقى جاهزة،
/// وبيكتب سطر واحد في السجل:
/// <c>startup summary process=2400ms total=2100ms marks=theme=40,host=600,db=1400,login=1900,shell=2100</c>
///
/// من غير ده أي كلام عن «البرنامج بطيء» بيبقى تخمين: الأرقام دي بتقول الثواني راحت فين بالظبط
/// (تحميل الخطوط والثيم، بناء الحاوية، فتح/ترقية القاعدة، شاشة الدخول، الشاشة الرئيسية).
/// القياس نفسه رخيص (Stopwatch + قايمة صغيرة) ومابيفتحش أي حاجة إضافية.
/// </summary>
public static class StartupTrace
{
    private static readonly Stopwatch Clock = new();
    private static readonly List<(string Name, double Ms)> Marks = new();
    private static readonly object Gate = new();
    private static bool _started;

    /// <summary>بداية القياس — أول سطر في OnStartup.</summary>
    public static void Start()
    {
        lock (Gate)
        {
            if (_started) return;
            _started = true;
            Clock.Start();
        }
    }

    /// <summary>تسجيل لحظة (اسم قصير ثابت، من غير مسافات — عشان يتحلل بسهولة).</summary>
    public static void Mark(string name)
    {
        lock (Gate)
        {
            if (!_started) Start();
            var ms = Math.Round(Clock.Elapsed.TotalMilliseconds, 1);
            Marks.Add((name, ms));
        }

        Write($"startup mark {name} {Ms(Clock.Elapsed.TotalMilliseconds)}");
    }

    /// <summary>
    /// ملخص لحد اللحظة <paramref name="finalName"/>. بيتكتب أكتر من مرة (بعد شاشة الدخول وبعد
    /// الشاشة الرئيسية): على جهاز حقيقي آخر سطر هو المهم، وفي CI اللي بيقف عند شاشة الدخول
    /// بنقدر نقرا سطر الدخول.
    /// </summary>
    public static void Complete(string finalName)
    {
        Mark(finalName);

        string summary;
        lock (Gate)
        {
            var builder = new StringBuilder();
            foreach (var (name, ms) in Marks)
            {
                if (builder.Length > 0) builder.Append(',');
                builder.Append(name).Append('=').Append(Ms(ms));
            }

            summary = $"startup summary process={Ms(ProcessMs())} total={Ms(Clock.Elapsed.TotalMilliseconds)} marks={builder}";
        }

        Write(summary);
    }

    /// <summary>زمن من إنشاء العملية لحد دلوقتي — بيشمل وقت الـruntime وفك الملف التنفيذي المفرد.</summary>
    public static double ProcessMs()
    {
        try
        {
            return (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        }
        catch (Exception)
        {
            // بعض البيئات بتمنع قراءة وقت بداية العملية — بنرجع لزمن الساعة الداخلية.
            return Clock.Elapsed.TotalMilliseconds;
        }
    }

    private static string Ms(double value) => value.ToString("0", CultureInfo.InvariantCulture) + "ms";

    private static void Write(string line)
    {
        try
        {
            Serilog.Log.Information("{StartupLine}", line);
        }
        catch (Exception)
        {
            // السجل لسه مش جاهز (أول لحظات الإقلاع) — الملخص في الآخر بيكتب كل حاجة.
        }
    }
}
