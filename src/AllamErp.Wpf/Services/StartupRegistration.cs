using System;
using System.IO;
using Microsoft.Win32;

namespace AllamErp.Wpf.Services;

/// <summary>
/// تشغيل البرنامج مع ويندوز: مفتاح واحد في HKCU\...\Run بنفس الاسم اللي المثبّت بيستخدمه،
/// عشان الإعدادات والمثبّت مايتعارضوش. مقفول افتراضيًا: محدش طلب إن البرنامج يفتح لوحده،
/// والمستخدم بيقرر من الإعدادات.
/// </summary>
public static class StartupRegistration
{
    /// <summary>نفس القيمة اللي المثبّت بيكتبها — متغيرة الاسم تعني إدخالين في الريجستري.</summary>
    public const string ValueName = "AllamTextileERP";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(ValueName) is string value && value.Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null) return;

            if (enabled)
            {
                var exe = Environment.ProcessPath
                          ?? Path.Combine(AppContext.BaseDirectory, "AllamErp.exe");
                key.SetValue(ValueName, "\"" + exe + "\"");
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }
        }
        catch (Exception ex)
        {
            // فشل الكتابة في الريجستري مش سبب يكسر شاشة الإعدادات — الخيار بيرجع لحالته.
            // مش catch فاضي: الفشل بيتسجّل عشان يبان لو حد شكا إن الخيار مش بيثبت.
            AllamErp.Application.Services.Swallow.Note(ex, "startup:registry-autostart");
        }
    }
}
