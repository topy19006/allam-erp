namespace AllamErp.Domain.Entities;

/// <summary>
/// تحويل داخلي بين قسمين: القسم اللي سلّم الشغل بياخد إيراد، والقسم اللي استلمه بيتحمّل تكلفة.
/// مجموع التحويلات في التقرير = صفر، فالأرباح مش بتتضاعف ولا بتضيع لما الشغل يعدّي على أكتر من قسم.
/// </summary>
public class DepartmentTransfer
{
    public int Id { get; set; }
    public DateOnly TransferDate { get; set; }

    /// <summary>القسم اللي سلّم الشغل — التحويل ليه إيراد.</summary>
    public string FromDepartment { get; set; } = string.Empty;

    /// <summary>القسم اللي استلم الشغل — التحويل عليه تكلفة.</summary>
    public string ToDepartment { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    /// <summary>سند التحويل المخزني اللي التحويل ده اتولد منه — عشان الأثر يتراجع.</summary>
    public int? StockTransferId { get; set; }

    /// <summary>سبب التحويل (طباعة أولية، تشطيب، إلخ) — بيظهر في التقرير.</summary>
    public string? Reason { get; set; }

    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public bool IsDeleted { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}
