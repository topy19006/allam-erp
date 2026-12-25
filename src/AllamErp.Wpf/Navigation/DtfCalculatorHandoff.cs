using AllamErp.Application.Services;

namespace AllamErp.Wpf.Navigation;

/// <summary>
/// تسليم من حاسبة ربحية DTF لشاشة أمر DTF: الأرقام اللي المستخدم ظبطها في الحاسبة
/// (المقاس · الكمية · السعر المختار · التغطية · الهالك · القماش) بتمشي معاه مرة واحدة.
/// الحاسبة نفسها مش بتكتب في القاعدة — الأمر بيتعمل بس لما المستخدم يدوس «اعمل أمر».
/// </summary>
public static class DtfCalculatorHandoff
{
    private static DtfOrderRequest? _pending;

    public static void Set(DtfOrderRequest request) => _pending = request;

    public static DtfOrderRequest? Peek() => _pending;

    public static DtfOrderRequest? Take()
    {
        var request = _pending;
        _pending = null;
        return request;
    }
}
