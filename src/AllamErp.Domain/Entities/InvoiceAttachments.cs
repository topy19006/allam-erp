namespace AllamErp.Domain.Entities;

/// <summary>
/// مرفق على فاتورة مبيعات: صورة تصميم أو عرض سعر أو مستند تسليم.
/// الملف نفسه بيتخزن في مجلد المرفقات (<c>AttachmentStore</c>) والسجل هنا بيربطه بالفاتورة.
/// </summary>
public class InvoiceAttachment
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    /// <summary>اسم الملف زي ما المستخدم شافه.</summary>
    public string FileName { get; set; } = string.Empty;
    /// <summary>المسار الكامل للملف بعد ما اتحفظ واتضغط.</summary>
    public string StoredPath { get; set; } = string.Empty;
    public long ByteSize { get; set; }
    public DateTime UploadedAt { get; set; }
    public int? UploadedByUserId { get; set; }
}
