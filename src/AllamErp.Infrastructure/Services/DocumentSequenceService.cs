using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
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

    public DocumentSequenceService(AppDbContext db) => _db = db;

    public async Task<string> NextAsync(string docType, int year, CancellationToken cancellationToken = default)
    {
        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);

        var current = _db.Database.CurrentTransaction?.GetDbTransaction();
        var sequence = _db.Database.IsSqlite()
            ? await NextSqliteAsync(connection, current, docType, year, cancellationToken)
            : await TryNextAsync(connection, current, docType, year, cancellationToken);
        return DocumentNumber.Format(docType, year, sequence);
    }

    private static async Task<int> NextSqliteAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction? transaction, string docType, int year, CancellationToken cancellationToken)
    {
        var parameters = new { d = docType, y = year };

        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT OR IGNORE INTO DocSequences (DocType, [Year], LastSeq) VALUES (@d, @y, 0);",
            parameters, transaction, cancellationToken: cancellationToken));

        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE DocSequences SET LastSeq = LastSeq + 1 WHERE DocType = @d AND [Year] = @y;",
            parameters, transaction, cancellationToken: cancellationToken));

        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT LastSeq FROM DocSequences WHERE DocType = @d AND [Year] = @y;",
            parameters, transaction, cancellationToken: cancellationToken));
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
