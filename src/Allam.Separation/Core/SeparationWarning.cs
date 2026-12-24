namespace Allam.Separation.Core;

public enum WarningSeverity { Info, Warning, Error }

public sealed record SeparationWarning(WarningSeverity Severity, string Code, string Message)
{
    public override string ToString() => $"[{Severity}] {Code}: {Message}";
}
