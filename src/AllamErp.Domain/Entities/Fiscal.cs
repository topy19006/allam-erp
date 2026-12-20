namespace AllamErp.Domain.Entities;

public class FiscalYear
{
    public int Id { get; set; }
    public int YearCode { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Status { get; set; } = FiscalStatus.Open;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<FiscalPeriod> Periods { get; set; } = new List<FiscalPeriod>();
}

public class FiscalPeriod
{
    public int Id { get; set; }
    public int FiscalYearId { get; set; }
    public int PeriodNo { get; set; }
    public string NameAr { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Status { get; set; } = FiscalStatus.Open;
    public string? ReopenReason { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public FiscalYear? FiscalYear { get; set; }
}

public static class FiscalStatus
{
    public const string Open = "open";
    public const string Closed = "closed";
    public const string Locked = "locked";
}
