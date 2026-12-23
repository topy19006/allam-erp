using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record StatementRow(DateOnly Date, string? Reference, string? Description, decimal Amount, string? MatchNote,
    int? SuggestedJournalEntryId);

public sealed record StatementImportPreview(IReadOnlyList<StatementRow> Rows, IReadOnlyList<string> Errors, int Total,
    int Matched);

public sealed record StatementImportResult(int Imported, int Matched, int Skipped, IReadOnlyList<string> Errors);

/// <summary>
/// بند ١٨٧: استيراد كشف البنك (CSV/Excel) ومطابقة آلية بالحركات المقترحة
/// (نفس المبلغ وتاريخ قريب ±٣ أيام، أو نفس المرجع) بدل الإدخال اليدوي.
/// </summary>
public sealed class BankStatementImportService
{
    private readonly IAppDbContext _db;

    public BankStatementImportService(IAppDbContext db) => _db = db;

    public async Task<StatementImportPreview> PreviewAsync(int reconciliationId, string filePath,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        var rows = ReadFile(filePath, errors);
        var bankCode = await _db.BankReconciliations.Where(r => r.Id == reconciliationId)
            .Select(r => r.BankAccountCode).FirstOrDefaultAsync(cancellationToken);

        var suggestions = await SuggestedEntriesAsync(bankCode, rows, cancellationToken);
        var preview = rows.Select(row =>
        {
            var match = suggestions.FirstOrDefault(s => s.EntryId is not null
                                                        && s.Amount == row.Amount
                                                        && Math.Abs(s.Date.DayNumber - row.Date.DayNumber) <= 3
                                                        && (string.IsNullOrWhiteSpace(row.Reference)
                                                            || (s.Reference ?? string.Empty).Contains(row.Reference!,
                                                                StringComparison.OrdinalIgnoreCase)));
            return row with
            {
                SuggestedJournalEntryId = match?.EntryId,
                MatchNote = match?.EntryId is null
                    ? "مفيش حركة مطابقة — هيتسجل كمطابقة يدوية"
                    : $"حركة #{match.EntryId} بتاريخ {match.Date:dd/MM/yyyy}"
            };
        }).ToList();

        return new StatementImportPreview(preview, errors, preview.Count,
            preview.Count(r => r.SuggestedJournalEntryId is not null));
    }

    public async Task<StatementImportResult> ImportAsync(int reconciliationId, string filePath,
        bool matchAutomatically = true, CancellationToken cancellationToken = default)
    {
        var preview = await PreviewAsync(reconciliationId, filePath, cancellationToken);
        if (preview.Total == 0)
            return new StatementImportResult(0, 0, 0, preview.Errors);

        var existing = await _db.BankStatementLines.Where(l => l.ReconciliationId == reconciliationId)
            .Select(l => new { l.TxDate, l.Amount, l.Reference }).ToListAsync(cancellationToken);

        var imported = 0;
        var matched = 0;
        var skipped = 0;
        foreach (var row in preview.Rows)
        {
            // منع التكرار: نفس التاريخ والمبلغ والمرجع مش بيتسجل مرتين.
            if (existing.Any(e => e.TxDate == row.Date && e.Amount == row.Amount
                                  && string.Equals(e.Reference, row.Reference, StringComparison.OrdinalIgnoreCase)))
            {
                skipped++;
                continue;
            }

            var line = new BankStatementLine
            {
                ReconciliationId = reconciliationId,
                TxDate = row.Date,
                Reference = row.Reference,
                Description = row.Description,
                Amount = row.Amount,
                MatchedJournalEntryId = matchAutomatically ? row.SuggestedJournalEntryId : null,
                IsCleared = matchAutomatically && row.SuggestedJournalEntryId is not null,
                MatchType = row.SuggestedJournalEntryId is null ? null : "auto"
            };
            _db.BankStatementLines.Add(line);
            imported++;
            if (line.IsCleared) matched++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new StatementImportResult(imported, matched, skipped, preview.Errors);
    }

    private static List<StatementRow> ReadFile(string filePath, List<string> errors)
    {
        var rows = new List<StatementRow>();
        if (!File.Exists(filePath))
        {
            errors.Add("الملف غير موجود");
            return rows;
        }

        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        if (extension is ".xlsx" or ".xls")
        {
            using var workbook = new XLWorkbook(filePath);
            var sheet = workbook.Worksheets.First();
            var used = sheet.RangeUsed();
            if (used is null)
            {
                errors.Add("الملف فاضي");
                return rows;
            }

            var headerRow = used.FirstRow().RowNumber();
            var columnCount = used.ColumnCount();
            for (var rowNo = headerRow + 1; rowNo <= used.LastRow().RowNumber(); rowNo++)
            {
                var cells = Enumerable.Range(1, columnCount).Select(c => sheet.Cell(rowNo, c).GetString()).ToArray();
                if (cells.All(string.IsNullOrWhiteSpace)) continue;
                if (!TryParse(cells, rowNo, rows, errors)) continue;
            }
        }
        else
        {
            var lines = File.ReadAllLines(filePath);
            var start = lines.Length > 0 && LooksLikeHeader(lines[0]) ? 1 : 0;
            for (var i = start; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cells = SplitCsv(lines[i]);
                TryParse(cells, i + 1, rows, errors);
            }
        }

        return rows;
    }

    private static bool LooksLikeHeader(string line) =>
        line.Contains("تاريخ", StringComparison.Ordinal) || line.Contains("date", StringComparison.OrdinalIgnoreCase);

    private static string[] SplitCsv(string line)
    {
        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var character in line)
        {
            if (character == '"') { quoted = !quoted; continue; }
            if (character == ',' && !quoted) { cells.Add(current.ToString().Trim()); current.Clear(); continue; }
            current.Append(character);
        }

        cells.Add(current.ToString().Trim());
        return cells.ToArray();
    }

    /// <summary>الأعمدة: التاريخ، البيان، المرجع، مدين، دائن — أو التاريخ والبيان والمبلغ.</summary>
    private static bool TryParse(string[] cells, int rowNo, List<StatementRow> rows, List<string> errors)
    {
        if (cells.Length < 3)
        {
            errors.Add($"صف {rowNo}: عدد الأعمدة أقل من المطلوب");
            return false;
        }

        if (!TryDate(cells[0], out var date))
        {
            errors.Add($"صف {rowNo}: التاريخ غير مفهوم ({cells[0]})");
            return false;
        }

        decimal amount = 0m;
        string? reference = null;
        string? description = cells[1];
        if (cells.Length >= 5)
        {
            reference = string.IsNullOrWhiteSpace(cells[2]) ? null : cells[2];
            decimal.TryParse(cells[3], NumberStyles.Any, CultureInfo.InvariantCulture, out var debit);
            decimal.TryParse(cells[4], NumberStyles.Any, CultureInfo.InvariantCulture, out var credit);
            amount = credit - debit;
        }
        else
        {
            reference = string.IsNullOrWhiteSpace(cells[2]) ? null : cells[2];
            if (!decimal.TryParse(cells[2], NumberStyles.Any, CultureInfo.InvariantCulture, out amount))
            {
                errors.Add($"صف {rowNo}: المبلغ غير مفهوم ({cells[2]})");
                return false;
            }
        }

        if (amount == 0m)
        {
            errors.Add($"صف {rowNo}: المبلغ صفر");
            return false;
        }

        rows.Add(new StatementRow(date, reference, description, amount, null, null));
        return true;
    }

    private static bool TryDate(string value, out DateOnly date)
    {
        if (DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return true;
        if (DateOnly.TryParse(value, new CultureInfo("ar-EG"), DateTimeStyles.None, out date)) return true;
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateTime))
        {
            date = DateOnly.FromDateTime(dateTime);
            return true;
        }

        return false;
    }

    private sealed record Suggestion(int? EntryId, decimal Amount, DateOnly Date, string? Reference);

    /// <summary>الحركات المقترحة: قيود البنك في الفترة (±٥ أيام) بنفس الحساب.</summary>
    private async Task<List<Suggestion>> SuggestedEntriesAsync(string? bankAccountCode, IReadOnlyList<StatementRow> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0) return new List<Suggestion>();

        var from = rows.Min(r => r.Date).AddDays(-5);
        var to = rows.Max(r => r.Date).AddDays(5);
        var accountId = await _db.Accounts.Where(a => a.Code == bankAccountCode).Select(a => (int?)a.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var lines = await _db.JournalLines
            .Where(l => l.JournalEntry!.EntryDate >= from && l.JournalEntry.EntryDate <= to
                        && (accountId == null || l.AccountId == accountId))
            .Select(l => new { l.JournalEntryId, l.JournalEntry!.EntryDate, l.Debit, l.Credit, l.JournalEntry.ReferenceType })
            .ToListAsync(cancellationToken);

        return lines.Select(l => new Suggestion(l.JournalEntryId, l.Debit - l.Credit, l.EntryDate, l.ReferenceType)).ToList();
    }
}
