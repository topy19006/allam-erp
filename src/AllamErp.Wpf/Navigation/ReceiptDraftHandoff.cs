namespace AllamErp.Wpf.Navigation;

/// <summary>
/// بند ١٤٦: شيك محصّل بيتسلّم لشاشة السندات عشان سند القبض يفتح معبأ —
/// العميل والمبلغ والتاريخ وملاحظة فيها رقم الشيك. الترحيل بيحصل لما المستخدم يعتمد السند،
/// عشان التحصيل نفسه بيرحّل قيده ومحدش يترحّل مرتين.
/// </summary>
public sealed record ReceiptDraft(int PartyId, string PartyName, decimal Amount, string Date, string Notes);

public static class ReceiptDraftHandoff
{
    private static ReceiptDraft? _draft;

    public static void Put(ReceiptDraft draft) => _draft = draft;

    /// <summary>بياخد المسودة مرة واحدة ويفضّي الخانة عشان ما تتكررش.</summary>
    public static ReceiptDraft? Take()
    {
        var draft = _draft;
        _draft = null;
        return draft;
    }
}
