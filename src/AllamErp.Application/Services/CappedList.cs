using System.Globalization;

namespace AllamErp.Application.Services;

/// <summary>
/// ليستة بسقف: الشاشة بتعرض أول <see cref="DefaultLimit"/> صف، والباقي بيتصدّر.
/// السقف واحد لكل الشاشات عشان السلوك يبقى واحد: نفس الرقم، ونفس الجملة، ونفس زر التصدير.
/// </summary>
/// <summary>سقف عرض الليستات — رقم واحد لكل الشاشات.</summary>
public static class ListCap
{
    public const int DefaultLimit = 500;
}

public sealed record CappedList<T>(IReadOnlyList<T> Items, int Total, int Limit = ListCap.DefaultLimit)
{
    public bool IsCapped => Total > Items.Count;

    /// <summary>السطر اللي بيتعرض تحت الجدول: «عرض أول ٥٠٠ من ٤٨٬٠٠٠ — الباقي في التصدير».</summary>
    public string Note => IsCapped
        ? "عرض أول " + Items.Count.ToString("N0", CultureInfo.InvariantCulture) +
          " من " + Total.ToString("N0", CultureInfo.InvariantCulture) + " — الباقي في التصدير"
        : string.Empty;

    public static CappedList<T> All(IReadOnlyList<T> items, int limit = ListCap.DefaultLimit) =>
        new(items, items.Count, limit);
}
