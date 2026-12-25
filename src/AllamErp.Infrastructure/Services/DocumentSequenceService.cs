using System.Diagnostics;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AllamErp.Infrastructure.Services;

/// <summary>
/// Sequential document numbers per type and year. The UPDATE ... OUTPUT statement is atomic,
/// so two devices can never receive the same number.
/// </summary>
public sealed class DocumentSequenceService : IDocumentSequenceService
{
    private readonly AppDbContext _db;
    private readonly IPerformanceMonitor? _monitor;

    /// <summary>العدّاد اختياري عشان الاختبارات تعمل الخدمة بقاعدة بس.</summary>
    public DocumentSequenceService(AppDbContext db, IPerformanceMonitor? monitor = null)
    {
        _db = db;
        _monitor = monitor;
    }

    public async Task<string> NextAsync(string docType, int year, CancellationToken cancellationToken = default)
    {
        // بند ٨٩: زمن الترقيم بيتقاس لوحده لأنه بيتنفذ مع كل مستند — أي بطء هنا بيبطّأ كل الشاشات.
        var watch = Stopwatch.StartNew();
        try
        {
            return await NextCoreAsync(docType, year, cancellationToken);
        }
        finally
        {
            watch.Stop();
            _monitor?.RecordNumbering(watch.Elapsed.TotalMilliseconds);
        }
    }

    private async Task<string> NextCoreAsync(string docType, int year, CancellationToken cancellationToken)
    {
        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);

        var current = _db.Database.CurrentTransaction?.GetDbTransaction();
        var sequence = _db.Database.IsSqlite()
            ? await NextSqliteAsync(connection, current, docType, year, cancellationToken)
            : await TryNextAsync(connection, current, docType, year, cancellationToken);

        // ١٢.١: بادئة ورقم بداية لكل نوع مستند — لو مفيش قاعدة مسجلة، الشكل القديم زي ما هو.
        var rule = await ReadRuleAsync(docType, cancellationToken);
        if (rule is null) return DocumentNumber.Format(docType, year, sequence);

        var number = sequence + Math.Max(0, rule.StartNumber - 1);
        var padding = Math.Clamp(rule.Padding, 1, 8);
        var suffix = number.ToString(new string('0', padding), System.Globalization.CultureInfo.InvariantCulture);
        return rule.ResetYearly
            ? $"{rule.Prefix}-{year:D4}-{suffix}"
            : $"{rule.Prefix}-{suffix}";
    }

    /// <summary>قاعدة الترقيم من الجدول؛ أي مشكلة في القراءة بترجع للشكل القديم بدل ما توقف الترقيم.</summary>
    private async Task<DocumentNumberRule?> ReadRuleAsync(string docType, CancellationToken cancellationToken)
    {
        try
        {
            var rule = await _db.DocumentNumberRules.AsNoTracking()
                .FirstOrDefaultAsync(r => r.DocType == docType && r.IsActive, cancellationToken);
            return rule is null || string.IsNullOrWhiteSpace(rule.Prefix) ? null : rule;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<int> NextSqliteAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction? transaction, string docType, int year, CancellationToken cancellationToken)
    {
        var parameters = new { d = docType, y = year };

        // الثلاث جمل لازم يكونوا معاملة واحدة: من غيرها اتصالين ممكن يعملوا UPDATE
        // قبل ما واحد فيهم يقرأ، فياخدوا نفس الرقم — وده رقم فاتورة مكرر.
        // لو فيه معاملة مفتوحة من المستدعي بنستخدمها، وإلا بنفتح واحدة هنا.
        var ownTransaction = transaction is null
            ? await connection.BeginTransactionAsync(cancellationToken)
            : null;
        var effective = ownTransaction ?? transaction;
        try
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT OR IGNORE INTO DocSequences (DocType, [Year], LastSeq) VALUES (@d, @y, 0);",
                parameters, effective, cancellationToken: cancellationToken));

            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE DocSequences SET LastSeq = LastSeq + 1 WHERE DocType = @d AND [Year] = @y;",
                parameters, effective, cancellationToken: cancellationToken));

            var sequence = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT LastSeq FROM DocSequences WHERE DocType = @d AND [Year] = @y;",
                parameters, effective, cancellationToken: cancellationToken));

            if (ownTransaction is not null) await ownTransaction.CommitAsync(cancellationToken);
            return sequence;
        }
        finally
        {
            if (ownTransaction is not null) await ownTransaction.DisposeAsync();
        }
    }

    private static async Task<int> TryNextAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction? transaction, string docType, int year, CancellationToken cancellationToken)
    {
        var parameters = new { d = docType, y = year };

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "IF NOT EXISTS (SELECT 1 FROM DocSequences WHERE DocType = @d AND [Year] = @y) " +
                    "INSERT INTO DocSequences (DocType, [Year], LastSeq) VALUES (@d, @y, 0);",
                    parameters, transaction, cancellationToken: cancellationToken));

                var value = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                    "UPDATE DocSequences SET LastSeq = LastSeq + 1 OUTPUT inserted.LastSeq " +
                    "WHERE DocType = @d AND [Year] = @y;",
                    parameters, transaction, cancellationToken: cancellationToken));

                return value;
            }
            catch (Exception) when (attempt < 2)
            {
                // A concurrent insert of the same (type, year) row: retry the update path.
            }
        }

        throw new InvalidOperationException($"could not allocate a document number for {docType}/{year}");
    }
}
