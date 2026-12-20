namespace AllamErp.Shared;

public interface IClock
{
    DateTime UtcNow { get; }
    DateOnly Today { get; }
}

public sealed class SystemClock : IClock
{
    private readonly TimeZoneInfo _zone;
    public SystemClock() : this(TimeZoneInfo.Local) { }
    public SystemClock(TimeZoneInfo zone) => _zone = zone;
    public DateTime UtcNow => DateTime.UtcNow;
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _zone));
}
