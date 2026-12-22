using System.IO;
using System.Text.Json;

namespace AllamErp.Wpf.Services;

/// <summary>
/// ذاكرة صغيرة لحالة الشاشات اللي لازم تفضل مع المستخدم وهو بيتنقل:
/// آخر بحث، فلتر الفترة، وعرض الجرد السريع. بتتحفظ في ملف واحد جوه مجلد البرنامج
/// عشان تفضل موجودة بعد ما يقفل البرنامج ويفتحه تاني.
/// </summary>
public static class UiState
{
    private static readonly object Gate = new();
    private static Dictionary<string, string>? _values;

    private static string FilePath
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
            var folder = Path.Combine(root, "AllamERP");
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, "ui-state.json");
        }
    }

    private static Dictionary<string, string> Values
    {
        get
        {
            if (_values is not null) return _values;

            lock (Gate)
            {
                if (_values is not null) return _values;
                try
                {
                    _values = File.Exists(FilePath)
                        ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath))
                          ?? new Dictionary<string, string>()
                        : new Dictionary<string, string>();
                }
                catch
                {
                    // ملف تالف مايمنعش البرنامج من الفتح — بنبدأ من جديد.
                    _values = new Dictionary<string, string>();
                }

                return _values;
            }
        }
    }

    public static string Get(string key, string fallback = "")
    {
        lock (Gate)
        {
            return Values.TryGetValue(key, out var value) && value.Length > 0 ? value : fallback;
        }
    }

    public static void Set(string key, string? value)
    {
        lock (Gate)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (!Values.Remove(key)) return;
            }
            else
            {
                if (Values.TryGetValue(key, out var current) && current == value) return;
                Values[key] = value;
            }

            Save();
        }
    }

    public static bool GetBool(string key, bool fallback = false) =>
        Get(key, fallback ? "1" : "0") == "1";

    public static void SetBool(string key, bool value) => Set(key, value ? "1" : "0");

    public static int GetInt(string key, int fallback) =>
        int.TryParse(Get(key, string.Empty), out var parsed) ? parsed : fallback;

    public static void SetInt(string key, int value) => Set(key, value.ToString());

    private static void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Values));
        }
        catch
        {
            // الحالة تحسين مش شرط — لو الملف مقفول بنكمل من غير حفظ.
        }
    }
}
