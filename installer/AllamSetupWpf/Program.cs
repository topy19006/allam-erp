using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace AllamSetup;

static class Program
{
    internal static int Run(string[] args)
    {
        if (args.Contains("--uninstall")) { Installer.Uninstall(); return 0; }
        if (args.Contains("--silent")) return Silent(args);

        if (args.Contains("--force-animations")) MainWindow.ForceAnimations = true;

        // --no-elevate للاختبار الآلي بس: على الـrunner طلب الصلاحية بيفتح نافذة UAC مفيش حد يضغطها
        var debugRun = args.Contains("--page") || args.Contains("--shots") || args.Contains("--force-animations") || args.Contains("--no-elevate");
        if (!debugRun && !args.Contains("--elevated") && !Installer.IsElevated && Installer.TryElevate(args))
            return 0;

        var win = new MainWindow();
        if (args.Contains("--shots"))
        {
            var dir = args.SkipWhile(a => a != "--shots").Skip(1).FirstOrDefault()
                      ?? Path.Combine(AppContext.BaseDirectory, "shots");
            win.Loaded += (s, e) => win.CaptureShots(dir);
        }
        var pageArg = Array.IndexOf(args, "--page");
        if (pageArg >= 0 && pageArg + 1 < args.Length && int.TryParse(args[pageArg + 1], out var n))
            win.Loaded += (s, e) => win.Start(Math.Clamp(n - 1, 0, 6));
        win.Show();
        return int.MinValue;
    }

    static int Silent(string[] args)
    {
        try
        {
            string Arg(string name, string fallback)
            {
                var i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
            }
            var dir = Arg("--dir", Installer.DefaultDir);
            Installer.Run(dir, !args.Contains("--no-desktop"), !args.Contains("--no-startmenu"), args.Contains("--autostart"),
                (pct, msg) => Installer.LogLine($"silent {pct}% {msg}"));
            var report = new System.Text.StringBuilder();
            report.AppendLine("dir=" + dir);
            report.AppendLine("files=" + Installer.InstalledFileCount);
            report.AppendLine("warnings=" + Installer.Warnings.Count);
            foreach (var w in Installer.Warnings) report.AppendLine("warning=" + w);
            report.AppendLine("desktop=" + Installer.DesktopDir);
            report.AppendLine("startmenu=" + Path.Combine(Installer.StartMenuDir, Installer.AppName));
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "allam-silent-result.txt"), report.ToString(), System.Text.Encoding.UTF8);
            Installer.LogLine("silent done\n" + report);
            return Installer.Warnings.Count == 0 ? 0 : 2;
        }
        catch (Exception ex)
        {
            Installer.LogError("silent", ex);
            return 1;
        }
    }
}
