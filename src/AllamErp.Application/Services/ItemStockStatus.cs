namespace AllamErp.Application.Services;

/// <summary>حالة الصنف المخزنية — أربع حالات بس، ومفيش حالة خامسة في أي شاشة.</summary>
public enum ItemStockState
{
    /// <summary>الرصيد صفر أو أقل: مش موجود، ومينفعش يتحسب «متاح».</summary>
    OutOfStock,

    /// <summary>فيه رصيد بس محدش حدد حد أدنى — يعني مفيش مقياس نقول عليه «تمام».</summary>
    NoMinimum,

    /// <summary>الرصيد أقل من الحد الأدنى اللي المستخدم حدده.</summary>
    Low,

    /// <summary>الرصيد فوق الحد الأدنى.</summary>
    Available
}

/// <summary>
/// تعريف واحد لحالة الصنف، بتقرأ منه كل الشاشات (المخزون · الأصناف · خامات الطباعة ·
/// المخازن · تغيير السعر). قبل كده كل شاشة كانت بتحسبها بنفسها، فالصنف الواحد كان
/// بيطلع «متاح» في شاشة و«تحت الحد» في شاشة تانية.
/// </summary>
public static class ItemStockStatus
{
    public const string OutOfStockLabel = "نافد";
    public const string NoMinimumLabel = "مفيش حد أدنى محدد";
    public const string LowLabel = "منخفض";
    public const string AvailableLabel = "متاح";

    /// <summary>كل الأسماء اللي الشاشة بتعرضها في فلتر الحالة، بالترتيب.</summary>
    public static IReadOnlyList<string> AllLabels { get; } = new[]
    {
        AvailableLabel, LowLabel, OutOfStockLabel, NoMinimumLabel
    };

    public static ItemStockState Of(decimal qty, decimal minQty)
    {
        if (qty <= 0m) return ItemStockState.OutOfStock;
        if (minQty <= 0m) return ItemStockState.NoMinimum;
        // الوصول للحد الأدنى بالظبط = وقت الطلب، مش «متاح» — عشان الخامة ما تخلصش
        // قبل ما أمر الشراء يوصل.
        return qty <= minQty ? ItemStockState.Low : ItemStockState.Available;
    }

    public static string Label(decimal qty, decimal minQty) => LabelOf(Of(qty, minQty));

    public static string LabelOf(ItemStockState state) => state switch
    {
        ItemStockState.OutOfStock => OutOfStockLabel,
        ItemStockState.NoMinimum => NoMinimumLabel,
        ItemStockState.Low => LowLabel,
        _ => AvailableLabel
    };

    /// <summary>هل الحالة دي محتاجة تدخّل؟ (نافد أو تحت الحد) — الحالات التانية لأ.</summary>
    public static bool NeedsAttention(ItemStockState state) =>
        state is ItemStockState.OutOfStock or ItemStockState.Low;
}
