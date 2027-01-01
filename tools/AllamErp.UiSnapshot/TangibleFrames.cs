using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Theme;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.UiSnapshot;

/// <summary>
/// شرايط فريمات دخول «ملموس» (--tangible-frames): بيدخل الشاشة من جديد ويصوّر أول ثانية
/// من الحركة فريم ورا فريم، عشان اللقطة تبيّن الحركة نفسها مش كلام عنها.
///
/// كل فريم بيتسجّل معاه: الزمن الحقيقي من بداية الدخول، وعدد العناصر المتحركة في اللحظة
/// (<see cref="Effects.LiveAnimated"/>) — رقم بيتقاس من التشغيل، مش مكتوب في النص.
/// أداة عرض بس: مش بتشحن مع البرنامج، ومابتلمسش أي شاشة.
/// </summary>
public static class TangibleFrames
{
    public static int Run(Window window, ShellViewModel shell, string[] args)
    {
        var outDir = ValueOf(args, "--out-dir") ?? "frames";
        var screens = (ValueOf(args, "--screens") ?? ValueOf(args, "--screen") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();
        var step = int.TryParse(ValueOf(args, "--step-ms"), out var parsedStep) ? parsedStep : 60;
        var count = int.TryParse(ValueOf(args, "--frame-count"), out var parsedCount) ? parsedCount : 14;

        if (screens.Count == 0)
        {
            Console.WriteLine("TANGIBLE|no screens");
            return 2;
        }

        Directory.CreateDirectory(outDir);

        // الرانر الحركة مقفولة فيه افتراضيًا (SystemParameters.ClientAreaAnimation) والكارت
        // أحيانًا Tier 0 — بنفرض الحركة مفتوحة عشان الشريط يبيّن اللي المستخدم بيشوفه فعلًا.
        ThemeService.AnimationOverride = true;
        ThemeService.ApplyMotion();
        // false = «مش جهاز بطيء»: الرانر بيرندر بالكارت، والتجاوز ده عشان الحركة تظهر زي ما
        // المستخدم شايفها. القيمة true كانت بتخلي Effects.ReducedMotion = true فتطفي الحركة
        // اللي الأداة جاية تصوّرها — عشان كده كل الفريمات طلعت live=0.
        Effects.SlowDeviceOverride = false;

        // الحركة بتتبطّأ ٥× (٠٫٢) وقت التصوير: كل لقطة بتاخد ~٢٠٠ms، فمن غير التبطيء الكاميرا
        // بتلاقي الحركة خلصت. التبطيء للتصوير بس — البرنامج نفسه بيشتغل بالسرعة الطبيعية.
        // الفريمات دي إثبات إن الحركة موجودة، مش إثبات سرعتها.
        TangibleMotion.ProofSpeedFactor = 0.2;

        var summary = new StringBuilder();
        var problems = 0;

        foreach (var screen in screens)
        {
            // دخول على شاشة تانية الأول، عشان الدخول على الشاشة المطلوبة يبقى تحميل جديد بحركة.
            shell.ShowScreen("Dashboard");
            Pump(500);

            var clock = Stopwatch.StartNew();
            shell.ShowScreen(screen);
            // نفس سبب اللقطات العادية: مفيش حلقة تركيز على أزرار الشاشة في الفريمات.
            System.Windows.Input.Keyboard.ClearFocus();

            var line = new StringBuilder();
            for (var index = 0; index < count; index++)
            {
                Pump(step);
                var elapsed = (int)clock.ElapsedMilliseconds;
                var bitmap = ScreenCapture.Capture(window, 0, out var content);
                var path = Path.Combine(outDir, $"{screen.ToLowerInvariant()}-{index:00}.png");
                ScreenCapture.Save(bitmap, path);
                line.Append($"{index}@{elapsed}ms live={Effects.LiveAnimated} content={content};");
                if (content < 5)
                {
                    problems++;
                    line.Append("BLANK;");
                }
            }

            // الحالة المستقرة بعد ما الحركة تخلص — دي اللي بتتقارن بـ«قبل».
            // (الحركة مبطّأة ٥× وقت التصوير، فبنستنى المدة الكاملة قبل لقطة الاستقرار.)
            Pump(2800);
            var settled = ScreenCapture.Capture(window, 0, out var settledContent);
            ScreenCapture.Save(settled, Path.Combine(outDir, $"{screen.ToLowerInvariant()}-settled.png"));

            Console.WriteLine($"TANGIBLE|screen={screen}|settledContent={settledContent}|frames={line}");
            summary.AppendLine($"{screen}\t{line}\tsettled={settledContent}");
        }

        File.WriteAllText(Path.Combine(outDir, "tangible-frames.txt"), summary.ToString());
        File.WriteAllText(Path.Combine(outDir, "CAPTION.txt"),
            "الفريمات دي متصوّرة بسرعة ٠٫٢ (تبطيء تصوير ٥×) عشان الكاميرا تلحق الحركة.\n"
            + "الغرض: إثبات إن الحركة موجودة — مش إثبات سرعتها. البرنامج بيشتغل بالسرعة الطبيعية (١٫٠).\n");
        Console.WriteLine($"TANGIBLE|screens={screens.Count}|blankFrames={problems}|captureSpeed=0.2");
        return problems > 0 ? 3 : 0;
    }

    private static string? ValueOf(string[] args, string name)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase)) return args[index + 1];
        }

        return null;
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(1, milliseconds))
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
