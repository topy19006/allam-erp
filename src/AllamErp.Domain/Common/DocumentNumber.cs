namespace AllamErp.Domain.Common;

/// <summary>Document numbers are sequential per document type and year, never derived from the clock.</summary>
public static class DocumentNumber
{
    public const string JournalEntry = "JE";
    public const string Invoice = "INV";
    public const string Quote = "QT";
    public const string CreditNote = "CN";
    public const string PurchaseOrder = "PO";
    public const string GoodsReceipt = "GR";
    public const string MaterialIssue = "MI";
    public const string DeliveryNote = "DN";
    public const string ProductionOrder = "PRD";
    public const string PrintingJob = "PJ";
    public const string SublimationOrder = "SUB";
    public const string Voucher = "VCH";
    public const string StockCount = "SC";
    public const string SupplierBill = "SB";
    public const string SupplierReturn = "SR";
    public const string Expense = "EXP";
    public const string StockTransfer = "TRF";
    public const string WorkshopCustody = "CST";
    public const string PurchaseRequest = "PR";
    public const string StockAdjustment = "ADJ";
    public const string WhtCertificate = "WHT";
    public const string CashCount = "CC";
    public const string FieldReceipt = "FR";
    public const string DtfOrder = "DTF";
    public const string DtfSheet = "DSH";

    public static string Format(string docType, int year, int sequence)
    {
        if (sequence <= 0) throw new DomainException("مسلسل المستندات لازم يكون أكبر من صفر");
        return $"{docType}-{year:D4}-{sequence:D4}";
    }
}
