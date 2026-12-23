using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>
/// تصدير شامل للأرشفة (١٣.٣ و١٢.١٠): ملف Excel واحد فيه كل الجداول، مع نسخة كاملة من قاعدة البيانات
/// في نفس المجلد — للمحاسب أو للأرشيف أو للنقل لجهاز تاني.
/// </summary>
public sealed class DataExportService
{
    private readonly AppDbContext _db;
    private readonly BackupService _backups;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;

    public DataExportService(AppDbContext db, BackupService backups, IClock clock, IAuditWriter audit)
    {
        _db = db;
        _backups = backups;
        _clock = clock;
        _audit = audit;
    }

    public sealed record ExportResult(string ExcelPath, string? DatabasePath, int Sheets, int Rows);

    public async Task<Result<ExportResult>> ExportAllAsync(string folder, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Result.Failure<ExportResult>(new Error("export.folder", "المجلد غير موجود"));

        var stamp = _clock.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var excelPath = Path.Combine(folder, $"allam-erp-export-{stamp}.xlsx");

        var sheets = 0;
        var rows = 0;

        using (var workbook = new XLWorkbook())
        {
            foreach (var property in typeof(AppDbContext).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.PropertyType.IsGenericType is false) continue;
                if (property.PropertyType.GetGenericTypeDefinition() != typeof(DbSet<>)) continue;
                if (property.GetValue(_db) is not IQueryable queryable) continue;

                var entityType = property.PropertyType.GetGenericArguments()[0];
                var items = await queryable.Cast<object>().ToListAsync(cancellationToken);
                var sheet = workbook.Worksheets.Add(SheetName(property.Name));

                var properties = entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                    .Where(p => p.PropertyType.IsPrimitive || p.PropertyType.IsEnum
                                || p.PropertyType == typeof(string) || p.PropertyType == typeof(decimal)
                                || p.PropertyType == typeof(DateTime) || p.PropertyType == typeof(DateTime?)
                                || p.PropertyType == typeof(DateOnly) || p.PropertyType == typeof(DateOnly?)
                                || p.PropertyType == typeof(TimeOnly) || p.PropertyType == typeof(TimeOnly?)
                                || p.PropertyType == typeof(byte[]))
                    .ToList();

                for (var column = 0; column < properties.Count; column++)
                {
                    sheet.Cell(1, column + 1).Value = properties[column].Name;
                    sheet.Cell(1, column + 1).Style.Font.Bold = true;
                }

                var rowIndex = 2;
                foreach (var item in items)
                {
                    for (var column = 0; column < properties.Count; column++)
                    {
                        var value = properties[column].GetValue(item);
                        var cell = sheet.Cell(rowIndex, column + 1);
                        switch (value)
                        {
                            case null:
                                break;
                            case decimal number:
                                cell.Value = number;
                                break;
                            case DateTime dateTime:
                                cell.Value = dateTime;
                                cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
                                break;
                            case DateOnly date:
                                cell.Value = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                                break;
                            case TimeOnly time:
                                cell.Value = time.ToString("HH:mm", CultureInfo.InvariantCulture);
                                break;
                            case byte[] bytes:
                                cell.Value = Convert.ToBase64String(bytes);
                                break;
                            case bool flag:
                                cell.Value = flag ? "نعم" : "لا";
                                break;
                            default:
                                cell.Value = value.ToString();
                                break;
                        }
                    }

                    rowIndex++;
                    rows++;
                }

                sheet.SheetView.FreezeRows(1);
                sheet.Columns().AdjustToContents(1, 60);
                sheets++;
            }

            workbook.SaveAs(excelPath);
        }

        var databasePath = Path.Combine(folder, $"allam-erp-database-{stamp}.bak");
        var backup = await _backups.BackupAsync(folder, "export", cancellationToken);

        await _audit.WriteAsync("export.all", nameof(DataExportService), stamp,
            newValueJson: $"{sheets} sheets; {rows} rows", cancellationToken: cancellationToken);

        return Result.Success(new ExportResult(excelPath, backup.IsSuccess ? backup.Value : null, sheets, rows));
    }

    /// <summary>
    /// بند ٦٧: تصدير كامل قابل للاستيراد في نظام تاني — كل جدول في ملف JSON Lines،
    /// مع manifest فيه الإصدار وعدد الصفوف وبصمة كل ملف، والكل مضغوط في zip واحد.
    /// بيشمل السجلات المحذوفة ناعم (بعلم IsDeleted) عشان النسخة تبقى كاملة.
    /// </summary>
    public async Task<Result<string>> ExportBundleAsync(string folder, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Result.Failure<string>(new Error("export.folder", "المجلد غير موجود"));

        var stamp = _clock.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var work = Path.Combine(Path.GetTempPath(), $"allam-bundle-{stamp}");
        Directory.CreateDirectory(work);

        try
        {
            var tables = new List<object>();
            var options = new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

            foreach (var property in typeof(AppDbContext).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!property.PropertyType.IsGenericType) continue;
                if (property.PropertyType.GetGenericTypeDefinition() != typeof(DbSet<>)) continue;
                if (property.GetValue(_db) is not IQueryable queryable) continue;

                var entityType = property.PropertyType.GetGenericArguments()[0];
                var items = await EntityFrameworkQueryableExtensions.ToListAsync(
                    Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(
                        (IQueryable<object>)queryable.Cast<object>()), cancellationToken);

                var file = Path.Combine(work, property.Name + ".jsonl");
                await using (var stream = File.Create(file))
                await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    foreach (var item in items)
                        await writer.WriteLineAsync(JsonSerializer.Serialize(item, entityType, options));
                }

                tables.Add(new
                {
                    table = property.Name,
                    entity = entityType.Name,
                    rows = items.Count,
                    file = Path.GetFileName(file),
                    sha256 = await HashAsync(file, cancellationToken)
                });
            }

            var manifest = new
            {
                product = "ALLAM ERP",
                appVersion = typeof(DataExportService).Assembly.GetName().Version?.ToString(),
                exportedAtUtc = _clock.UtcNow,
                format = "jsonl",
                note = "كل سطر JSON لكيان واحد. الحقول بأسماء الكيانات في الكود. IsDeleted = true يعني سجل محذوف ناعم.",
                tables
            };
            await File.WriteAllTextAsync(Path.Combine(work, "manifest.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
                Encoding.UTF8, cancellationToken);

            var zipPath = Path.Combine(folder, $"allam-erp-bundle-{stamp}.zip");
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(work, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);

            await _audit.WriteAsync("export.bundle", nameof(DataExportService), Path.GetFileName(zipPath),
                newValueJson: $"{tables.Count} tables", cancellationToken: cancellationToken);
            return Result.Success(zipPath);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("export.failed", "التصدير الشامل فشل: " + ex.Message));
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { /* مجلد مؤقت */ }
        }
    }

    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string SheetName(string name) => name.Length <= 31 ? name : name[..31];
}
