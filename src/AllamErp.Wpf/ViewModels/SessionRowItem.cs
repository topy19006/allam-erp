namespace AllamErp.Wpf.ViewModels;

/// <summary>صف في جدول «الجلسات المفتوحة»: مين داخل، من أنهي جهاز، وآخر نشاط.</summary>
public sealed class SessionRowItem
{
    public SessionRowItem(AllamErp.Application.Security.ActiveSessionRow row)
    {
        Id = row.Id;
        UserName = row.UserName;
        Machine = row.MachineName;
        IsCurrentMachine = string.Equals(row.MachineName, Environment.MachineName,
            StringComparison.OrdinalIgnoreCase);
        Where = IsCurrentMachine ? $"الجهاز ده ({row.MachineName})" : row.MachineName;
        Started = row.StartedAt.ToLocalTime().ToString("MM-dd HH:mm");
        LastSeen = row.LastSeenAt.ToLocalTime().ToString("MM-dd HH:mm");
    }

    public int Id { get; }
    public string UserName { get; }
    public string Machine { get; }
    public string Where { get; }
    public string Started { get; }
    public string LastSeen { get; }
    public bool IsCurrentMachine { get; }
}
