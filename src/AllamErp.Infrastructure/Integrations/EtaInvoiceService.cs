using System.Globalization;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

/// <summary>مستند ETA المولّد: UUID داخلي ثابت + JSON + XML بنفس بيانات الفاتورة.</summary>
public sealed record EtaDocument(int InvoiceId, string InvoiceNumber, string Uuid, string Json, string Xml,
    decimal Total, string IssuerName);

public sealed record EtaResult(bool Ok, string Status, string Message, string? Uuid, string? Path);

/// <summary>
/// بند ١٨٥: الفاتورة الإلكترونية (ETA). الشهادة (eSeal) لسه موقوفة، فالشغل الجاهز دلوقتي:
/// تصدير JSON/XML بصيغة ETA لكل فاتورة، UUID داخلي ثابت لكل فاتورة، وسجل إرسال.
/// لما الشهادة تجهز، الرفع بيستخدم نفس المستند — مفيش شغل هيتعمل من الأول.
/// </summary>
public sealed class EtaInvoiceService
{
    private readonly IIntegrationDbContext _db;
    private readonly IntegrationSettingsService _settings;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;
    private readonly HttpClient _http;

    public EtaInvoiceService(IIntegrationDbContext db, IntegrationSettingsService settings, IClock clock, ICurrentUser user,
        HttpClient? http = null)
    {
        _db = db;
        _settings = settings;
        _clock = clock;
        _user = user;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    public static string ExportFolder
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
            var folder = Path.Combine(root, "AllamERP", "eta");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    /// <summary>بيبني مستند ETA من الفاتورة نفسها (بدون أي إدخال يدوي).</summary>
    public async Task<EtaDocument?> BuildAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return null;

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == invoice.CustomerId,
            cancellationToken);
        var lines = await _db.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == invoiceId)
            .OrderBy(l => l.LineNo).ToListAsync(cancellationToken);

        var existing = await _db.EtaSubmissions.FirstOrDefaultAsync(e => e.InvoiceId == invoiceId, cancellationToken);
        var uuid = existing?.Uuid ?? Guid.NewGuid().ToString();
        var config = await _settings.EtaAsync(cancellationToken);

        var issuerName = string.IsNullOrWhiteSpace(config.IssuerName) ? "مطبعة علام" : config.IssuerName!;
        var issuerId = string.IsNullOrWhiteSpace(config.IssuerId) ? "000000000" : config.IssuerId!;

        var document = new
        {
            documentType = "I",
            documentTypeVersion = "1.0",
            dateTimeIssued = invoice.InvoiceDate.ToDateTime(TimeOnly.MinValue).ToString("yyyy-MM-ddTHH:mm:ssZ",
                CultureInfo.InvariantCulture),
            taxpayerActivityCode = "C",
            internalID = invoice.InvoiceNumber,
            invoiceNumber = invoice.InvoiceNumber,
            issuer = new { type = "B", id = issuerId, name = issuerName },
            receiver = new
            {
                type = "B",
                id = customer?.TaxRegNo ?? customer?.CommRegNo ?? customer?.Code ?? "000000000",
                name = customer?.Name ?? "عميل نقدي"
            },
            totalSalesAmount = invoice.Subtotal,
            totalDiscountAmount = invoice.DiscountAmount,
            netAmount = invoice.Subtotal - invoice.DiscountAmount + invoice.AdditionAmount,
            totalAmount = invoice.Total,
            taxTotals = new[] { new { taxType = "T1", amount = invoice.VatAmount } },
            invoiceLines = lines.Select((line, index) => new
            {
                lineNumber = index + 1,
                description = line.Description ?? "بند",
                itemType = "GS1",
                itemCode = line.ItemId?.ToString(CultureInfo.InvariantCulture) ?? "000",
                unitType = "EA",
                quantity = line.Qty,
                unitPrice = line.UnitPrice,
                salesTotal = line.Net,
                discount = new { amount = line.Discount },
                netTotal = line.Net,
                total = line.Total,
                taxAmount = line.Vat
            }).ToArray()
        };

        var json = JsonSerializer.Serialize(new { documents = new[] { document } },
            new JsonSerializerOptions { WriteIndented = true });
        var xml = BuildXml(invoice, customer, lines, issuerName, issuerId);

        return new EtaDocument(invoice.Id, invoice.InvoiceNumber, uuid, json, xml, invoice.Total, issuerName);
    }

    private static string BuildXml(Invoice invoice, Customer? customer, IReadOnlyList<InvoiceLine> lines,
        string issuerName, string issuerId)
    {
        var builder = new StringBuilder();
        builder.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        builder.Append("<Invoice>");
        builder.Append("<DocumentType>I</DocumentType><DocumentTypeVersion>1.0</DocumentTypeVersion>");
        builder.Append($"<DateTimeIssued>{invoice.InvoiceDate:yyyy-MM-dd}T00:00:00Z</DateTimeIssued>");
        builder.Append($"<InternalID>{Escape(invoice.InvoiceNumber)}</InternalID>");
        builder.Append($"<InvoiceNumber>{Escape(invoice.InvoiceNumber)}</InvoiceNumber>");
        builder.Append($"<Issuer><Type>B</Type><Id>{Escape(issuerId)}</Id><Name>{Escape(issuerName)}</Name></Issuer>");
        builder.Append($"<Receiver><Type>B</Type><Id>{Escape(customer?.TaxRegNo ?? customer?.Code ?? "000000000")}</Id>" +
                       $"<Name>{Escape(customer?.Name ?? "عميل نقدي")}</Name></Receiver>");
        builder.Append($"<TotalSalesAmount>{invoice.Subtotal.ToString(CultureInfo.InvariantCulture)}</TotalSalesAmount>");
        builder.Append($"<TotalDiscountAmount>{invoice.DiscountAmount.ToString(CultureInfo.InvariantCulture)}</TotalDiscountAmount>");
        builder.Append($"<NetAmount>{(invoice.Subtotal - invoice.DiscountAmount + invoice.AdditionAmount).ToString(CultureInfo.InvariantCulture)}</NetAmount>");
        builder.Append($"<TotalAmount>{invoice.Total.ToString(CultureInfo.InvariantCulture)}</TotalAmount>");
        builder.Append($"<TaxTotals><TaxTotal><TaxType>T1</TaxType><Amount>{invoice.VatAmount.ToString(CultureInfo.InvariantCulture)}</Amount></TaxTotal></TaxTotals>");
        builder.Append("<InvoiceLines>");
        var index = 1;
        foreach (var line in lines)
        {
            builder.Append("<InvoiceLine>");
            builder.Append($"<LineNumber>{index++}</LineNumber>");
            builder.Append($"<Description>{Escape(line.Description ?? "بند")}</Description>");
            builder.Append("<ItemType>GS1</ItemType>");
            builder.Append($"<ItemCode>{line.ItemId?.ToString(CultureInfo.InvariantCulture) ?? "000"}</ItemCode>");
            builder.Append("<UnitType>EA</UnitType>");
            builder.Append($"<Quantity>{line.Qty.ToString(CultureInfo.InvariantCulture)}</Quantity>");
            builder.Append($"<UnitPrice>{line.UnitPrice.ToString(CultureInfo.InvariantCulture)}</UnitPrice>");
            builder.Append($"<SalesTotal>{line.Net.ToString(CultureInfo.InvariantCulture)}</SalesTotal>");
            builder.Append($"<NetTotal>{line.Net.ToString(CultureInfo.InvariantCulture)}</NetTotal>");
            builder.Append($"<Total>{line.Total.ToString(CultureInfo.InvariantCulture)}</Total>");
            builder.Append($"<TaxAmount>{line.Vat.ToString(CultureInfo.InvariantCulture)}</TaxAmount>");
            builder.Append("</InvoiceLine>");
        }

        builder.Append("</InvoiceLines></Invoice>");
        return builder.ToString();
    }

    private static string Escape(string value) => value
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    /// <summary>بيولّد المستند ويحفظه في مجلد ETA ويسجله في السجل (بدون رفع).</summary>
    public async Task<EtaResult> ExportAsync(int invoiceId, string format = "json",
        CancellationToken cancellationToken = default)
    {
        var document = await BuildAsync(invoiceId, cancellationToken);
        if (document is null) return new EtaResult(false, "failed", "الفاتورة غير موجودة", null, null);

        var extension = format.Equals("xml", StringComparison.OrdinalIgnoreCase) ? "xml" : "json";
        var path = Path.Combine(ExportFolder, $"{Safe(document.InvoiceNumber)}-{document.Uuid[..8]}.{extension}");
        await File.WriteAllTextAsync(path,
            extension == "xml" ? document.Xml : document.Json, new UTF8Encoding(false), cancellationToken);

        await RecordAsync(document, extension, path, "ready", null, cancellationToken);
        return new EtaResult(true, "ready", $"المستند اتحفظ: {path}", document.Uuid, path);
    }

    /// <summary>الرفع لـ ETA — مقفول لحد ما شهادة eSeal تتسجل، والرسالة بتقول الناقص بالظبط.</summary>
    public async Task<EtaResult> SubmitAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var config = await _settings.EtaAsync(cancellationToken);
        var document = await BuildAsync(invoiceId, cancellationToken);
        if (document is null) return new EtaResult(false, "failed", "الفاتورة غير موجودة", null, null);

        if (!config.IsReady)
        {
            await RecordAsync(document, "json", null, "needs-certificate", config.Missing, cancellationToken);
            return new EtaResult(false, "needs-certificate", config.Missing, document.Uuid, null);
        }

        var baseUrl = config.Environment.Equals("production", StringComparison.OrdinalIgnoreCase)
            ? "https://api.invoicing.eta.gov.eg"
            : "https://api.preprod.invoicing.eta.gov.eg";

        try
        {
            using var content = new StringContent(document.Json, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync($"{baseUrl}/api/v1.0/documentsubmissions", content,
                cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                await RecordAsync(document, "json", null, "failed",
                    $"ETA رفضت المستند ({(int)response.StatusCode}): {body}", cancellationToken);
                return new EtaResult(false, "failed", $"ETA رفضت المستند ({(int)response.StatusCode})", document.Uuid, null);
            }

            await RecordAsync(document, "json", null, "submitted", null, cancellationToken);
            return new EtaResult(true, "submitted", "المستند اترفع لـ ETA", document.Uuid, null);
        }
        catch (Exception ex)
        {
            await RecordAsync(document, "json", null, "failed", ex.Message, cancellationToken);
            return new EtaResult(false, "failed", ex.Message, document.Uuid, null);
        }
    }

    private async Task RecordAsync(EtaDocument document, string format, string? path, string status, string? error,
        CancellationToken cancellationToken)
    {
        var row = await _db.EtaSubmissions.FirstOrDefaultAsync(e => e.InvoiceId == document.InvoiceId,
            cancellationToken);
        if (row is null)
        {
            row = new EtaSubmission
            {
                InvoiceId = document.InvoiceId,
                InvoiceNumber = document.InvoiceNumber,
                Uuid = document.Uuid,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _user.UserId
            };
            _db.EtaSubmissions.Add(row);
        }

        row.Format = format;
        row.DocumentPath = path ?? row.DocumentPath;
        row.Total = document.Total;
        row.Status = status;
        row.Error = error;
        if (status == "submitted") row.SubmittedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EtaSubmission>> RecentAsync(int take = 100,
        CancellationToken cancellationToken = default) =>
        await _db.EtaSubmissions.OrderByDescending(e => e.CreatedAt).Take(take).ToListAsync(cancellationToken);

    private static string Safe(string value) =>
        new string(value.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray());
}
