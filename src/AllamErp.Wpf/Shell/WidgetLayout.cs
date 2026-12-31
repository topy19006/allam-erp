using System.Text.Json;
using System.Text.Json.Serialization;

namespace AllamErp.Wpf.Shell;

/// <summary>
/// ترتيب كروت لوحة واحدة — منطق خالص من غير WPF عشان يتحاكم من غير شاشة:
/// الترتيب المحفوظ، الترتيب الافتراضي اللي الشاشة بتبنيه، وحالة القفل.
/// القفل بيرجّع الافتراضي في العرض وبيسيب المحفوظ زي ما هو (مش بيتمسح).
/// </summary>
public sealed class WidgetLayout
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>إصدار الشكل — أي تغيير في المعنى بيرفع الرقم.</summary>
    public int Version { get; set; } = 1;

    /// <summary>الترتيب اللي المستخدم عمله (مفاتيح الكروت زي ما ظهرت على الشاشة).</summary>
    public List<string> Order { get; set; } = new();

    /// <summary>الترتيب الافتراضي وقت أول تحميل — القفل بيرجّع له.</summary>
    public List<string> DefaultOrder { get; set; } = new();

    /// <summary>قفل الترتيب: العرض على الافتراضي، والمحفوظ في <see cref="Order"/> بيفضل.</summary>
    public bool Locked { get; set; }

    public WidgetLayout Copy() => new()
    {
        Version = Version,
        Order = new List<string>(Order),
        DefaultOrder = new List<string>(DefaultOrder),
        Locked = Locked
    };

    /// <summary>بيقرا JSON محفوظ؛ أي نص تالف بيرجّع ترتيب فاضي بدل ما يوقع الشاشة.</summary>
    public static WidgetLayout Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new WidgetLayout();
        try
        {
            var parsed = JsonSerializer.Deserialize<WidgetLayout>(json, JsonOptions);
            if (parsed is null) return new WidgetLayout();
            parsed.Order ??= new List<string>();
            parsed.DefaultOrder ??= new List<string>();
            return parsed;
        }
        catch (JsonException)
        {
            return new WidgetLayout();
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>الترتيب اللي بيتعرض دلوقتي: المحفوظ لو مفتوح، والافتراضي لو مقفول.</summary>
    public IReadOnlyList<string> EffectiveOrder() =>
        Locked ? DefaultOrder : Order.Count > 0 ? Order : DefaultOrder;

    /// <summary>
    /// بيرتّب مفاتيح الشاشة الحالية على الترتيب المفضّل: الموجود الأول بترتيب المحفوظ،
    /// وأي كارت جديد (مش في المحفوظ) بيتحط في الآخر بترتيبه الطبيعي — فتحديث الشاشة مش بيضيّع الترتيب.
    /// </summary>
    public static List<string> Arrange(IReadOnlyList<string> natural, IReadOnlyList<string> preferred)
    {
        var result = new List<string>(natural.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var key in preferred)
            if (natural.Contains(key, StringComparer.Ordinal) && seen.Add(key)) result.Add(key);

        foreach (var key in natural)
            if (seen.Add(key)) result.Add(key);

        return result;
    }

    /// <summary>الترتيب الفعلي للشاشة الحالية = Arrange على <see cref="EffectiveOrder"/>.</summary>
    public List<string> Resolve(IReadOnlyList<string> natural) => Arrange(natural, EffectiveOrder());
}
