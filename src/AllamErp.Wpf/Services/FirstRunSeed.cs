using System.IO;
using System.Text.Json;

namespace AllamErp.Wpf.Services;

/// <summary>
/// ملف أول تشغيل اللي المثبّت بيكتبه جنب البرنامج: كلمة سر قاعدة البيانات اللي المثبّت
/// ولّدها، وكلمة سر المدير اللي المستخدم كتبها في الويزارد. البرنامج بيقراه أول تشغيل
/// ويمسحه بعد ما يخلص، فمفيش كلمة سر بتفضل مكتوبة على الجهاز.
/// </summary>
public sealed class FirstRunSeed
{
    public string DatabasePassphrase { get; set; } = string.Empty;

    public string AdminPassword { get; set; } = string.Empty;

    public static string PathFor(string baseDirectory) => Path.Combine(baseDirectory, "firstrun.json");

    /// <summary>بيرجع null لو مفيش ملف أو الملف بايظ — البرنامج بيرجع للشاشات العادية وقتها.</summary>
    public static FirstRunSeed? Load(string? baseDirectory = null)
    {
        try
        {
            var path = PathFor(baseDirectory ?? AppContext.BaseDirectory);
            if (!File.Exists(path)) return null;

            var seed = JsonSerializer.Deserialize<FirstRunSeed>(File.ReadAllText(path));
            return string.IsNullOrWhiteSpace(seed?.DatabasePassphrase) ? null : seed;
        }
        catch
        {
            return null;
        }
    }

    public static void Delete(string? baseDirectory = null)
    {
        try
        {
            var path = PathFor(baseDirectory ?? AppContext.BaseDirectory);
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // الملف ممكن يكون مقفول؛ البرنامج مش هيتوقف عشانه.
        }
    }
}
