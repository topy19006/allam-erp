using System.Data.Common;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AllamErp.Infrastructure.Performance;

/// <summary>
/// نطاق بيلغي حد زمن الاستعلام — بيتستخدم في الترحيل الجماعي والاستيراد والتقارير السنوية
/// اللي بطبيعتها بتاخد وقت، عشان حد الـ٥ ثواني ما يقطعهاش.
/// </summary>
public static class QueryBudget
{
    private static readonly AsyncLocal<bool> Unlimited = new();

    public static bool IsUnlimited => Unlimited.Value;

    public static IDisposable UnlimitedScope()
    {
        var before = Unlimited.Value;
        Unlimited.Value = true;
        return new Restore(before);
    }

    private sealed class Restore : IDisposable
    {
        private readonly bool _before;
        public Restore(bool before) => _before = before;
        public void Dispose() => Unlimited.Value = _before;
    }
}

/// <summary>
/// عدّاد وحد زمن لكل استعلام (بند ٨٦ و٨٨): بيعدّ الاستعلامات، بيقيس زمنها،
/// وأي استعلام يعدّي الحد الأقصى بيتقطع برسالة عربية مفهومة («الفلتر واسع، ضيّقه»).
/// </summary>
public sealed class QueryPerformanceInterceptor : DbCommandInterceptor
{
    private readonly IPerformanceMonitor _monitor;

    public QueryPerformanceInterceptor(IPerformanceMonitor monitor) => _monitor = monitor;

    /// <summary>الحد الأقصى لأي استعلام (ثواني) — بيتطبّق على مستوى الأمر نفسه.</summary>
    public int TimeoutSeconds { get; set; } = 5;

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Prepare(command);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Prepare(command);
        return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData,
        DbDataReader result)
    {
        Record(command, eventData);
        return base.ReaderExecuted(command, eventData, result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        DbDataReader result, CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        Record(command, eventData);
        return base.NonQueryExecuted(command, eventData, result);
    }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        int result, CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    {
        Record(command, eventData);
        return base.ScalarExecuted(command, eventData, result);
    }

    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        object? result, CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return base.ScalarExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override void CommandFailed(DbCommand command, CommandErrorEventData eventData)
    {
        RecordFailure(command, eventData);
        base.CommandFailed(command, eventData);
    }

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        RecordFailure(command, eventData);
        return base.CommandFailedAsync(command, eventData, cancellationToken);
    }

    private void RecordFailure(DbCommand command, CommandErrorEventData eventData)
    {
        _monitor.RecordQuery(command.CommandText, eventData.Duration.TotalMilliseconds);

        if (QueryBudget.IsUnlimited || TimeoutSeconds <= 0) return;
        if (eventData.Exception is TimeoutException or OperationCanceledException)
            throw new FriendlyErrors.QueryTooSlowException(TimeSpan.FromSeconds(TimeoutSeconds));
    }

    private void Prepare(DbCommand command)
    {
        // كل أمر بياخد حد زمني واضح؛ اللي مش هيخلص في الوقت ده بيتقطع بدل ما البرنامج يهنّج.
        if (!QueryBudget.IsUnlimited && TimeoutSeconds > 0)
            command.CommandTimeout = TimeoutSeconds;
    }

    private void Record(DbCommand command, CommandExecutedEventData eventData)
    {
        _monitor.RecordQuery(command.CommandText, eventData.Duration.TotalMilliseconds);
    }
}
