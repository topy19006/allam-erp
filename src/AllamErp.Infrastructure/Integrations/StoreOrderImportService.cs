using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record StoreOrderLine(string Sku, decimal Qty, decimal UnitPrice, string? Description);

public sealed record StoreOrder(string Reference, string CustomerName, string? Phone, DateOnly Date,
    List<StoreOrderLine> Lines);

public sealed record StoreImportIssue(string Reference, string Message);

public sealed record StoreImportResult(int QuotesCreated, int LinesMatched, int LinesUnmatched,
    IReadOnlyList<StoreImportIssue> Issues, IReadOnlyList<string> QuoteNumbers);

/// <summary>
/// بند ١٩١: استيراد طلبات من متجر أو كتالوج واتساب (ملف تصدير) كعروض أسعار،
/// مع مطابقة الأصناف بالـSKU، ورسالة تأكيد للعميل على القناة المتاحة.
/// </summary>
public sealed class StoreOrderImportService
{
    private readonly IIntegrationDbContext _db;
    private readonly IDocumentSequenceService _sequence;
    private readonly OutboundMessagingService _messaging;
    private readonly IntegrationSettingsService _settings;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public StoreOrderImportService(IIntegrationDbContext db, IDocumentSequenceService sequence,
        OutboundMessagingService messaging, IntegrationSettingsService settings, IClock clock, ICurrentUser user)
    {
        _db = db;
        _sequence = sequence;
        _messaging = messaging;
        _settings = settings;
        _clock = clock;
        _user = user;
    }

    /// <summary>قراءة الملف بدون حفظ — للمعاينة: الأصناف اللي هتتطابق واللي مش موجودة.</summary>
    public async Task<(IReadOnlyList<StoreOrder> Orders, IReadOnlyList<StoreImportIssue> Issues)> PreviewAsync(
        string filePath, CancellationToken cancellationToken = default)
    {
        var issues = new List<StoreImportIssue>();
        var orders = ReadOrders(filePath, issues);
        var skus = orders.SelectMany(o => o.Lines).Select(l => l.Sku).Distinct().ToList();
        var known = await _db.Items.Where(i => !i.IsDeleted && skus.Contains(i.Sku)).Select(i => i.Sku)
            .ToListAsync(cancellationToken);
        foreach (var order in orders)
        {
            foreach (var line in order.Lines.Where(l => !known.Contains(l.Sku)))
                issues.Add(new StoreImportIssue(order.Reference, $"الصنف {line.Sku} مش موجود في المخزون"));
        }

        return (orders, issues);
    }

    public async Task<StoreImportResult> ImportAsync(string filePath, bool sendConfirmation = true,
        CancellationToken cancellationToken = default)
    {
        var (orders, issues) = await PreviewAsync(filePath, cancellationToken);
        var created = new List<string>();
        var matched = 0;
        var unmatched = 0;
        var year = _clock.Today.Year;
        var company = await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyName, cancellationToken)
                      ?? "علام تكستايل";

        // كل الأصناف باستعلام واحد بدل صنف لكل سطر: استيراد ١٠٠ أمر × ٥ سطور كان بيعمل
        // ٥٠٠ رحلة للقاعدة. الأصناف قليلة والملف بيشاور على نفس الـSKU كذا مرة.
        var skus = orders.SelectMany(o => o.Lines).Select(l => l.Sku).Distinct().ToList();
        var itemsBySku = (await _db.Items.AsNoTracking()
                .Where(i => !i.IsDeleted && skus.Contains(i.Sku))
                .Select(i => new { i.Id, i.Sku, i.Name, i.SalePrice })
                .ToListAsync(cancellationToken))
            .GroupBy(i => i.Sku, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        // عميل واحد لكل اسم/هاتف: نفس العميل ممكن يطلب أكتر من أمر في نفس الملف.
        var customerCache = new Dictionary<string, Customer>(StringComparer.Ordinal);
        var whatsapp = sendConfirmation ? await _settings.WhatsAppAsync(cancellationToken) : null;

        foreach (var order in orders)
        {
            var customer = await ResolveCustomerAsync(order, customerCache, cancellationToken);
            var quoteNumber = await _sequence.NextAsync("QUO", year, cancellationToken);
            var quote = new Quote
            {
                QuoteNumber = quoteNumber,
                CustomerId = customer.Id,
                QuoteDate = order.Date,
                ValidUntil = order.Date.AddDays(14),
                Status = "draft",
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _user.UserId
            };

            var lineNo = 1;
            foreach (var line in order.Lines)
            {
                if (!itemsBySku.TryGetValue(line.Sku, out var item))
                {
                    unmatched++;
                    continue;
                }

                matched++;
                var unitPrice = line.UnitPrice > 0m ? line.UnitPrice : item.SalePrice;
                var net = RoundingPolicy.Money(line.Qty * unitPrice);
                quote.Lines.Add(new QuoteLine
                {
                    LineNo = lineNo++,
                    ItemId = item.Id,
                    Description = line.Description ?? item.Name,
                    Qty = line.Qty,
                    UnitPrice = unitPrice,
                    Net = net,
                    VatRatePct = 14m,
                    Vat = RoundingPolicy.Money(net * 14m / 100m),
                    Total = RoundingPolicy.Money(net + net * 14m / 100m)
                });
            }

            if (quote.Lines.Count == 0)
            {
                issues = issues.Append(new StoreImportIssue(order.Reference, "مفيش سطر واحد مطابق — العرض ماتعملش")).ToList();
                continue;
            }

            quote.Subtotal = quote.Lines.Sum(l => l.Net);
            quote.VatAmount = quote.Lines.Sum(l => l.Vat);
            quote.VatRatePct = 14m;
            quote.Total = RoundingPolicy.Money(quote.Subtotal + quote.VatAmount);
            _db.Quotes.Add(quote);
            await _db.SaveChangesAsync(cancellationToken);
            created.Add(quoteNumber);

            if (sendConfirmation && !string.IsNullOrWhiteSpace(customer.Phone))
            {
                await _messaging.SendAsync(new OutboundRequest(whatsapp!.IsReady ? "whatsapp" : "whatsapp",
                    "order-confirmation", customer.Phone!, OutboundMessagingService.Template("order-confirmation",
                        customer.Name, company, $"طلبك {order.Reference} اتسجل بعرض سعر {quoteNumber} بإجمالي {(quote.Total).ToString("N2", CultureInfo.InvariantCulture)} ج.م"),
                    Subject: "تأكيد استلام طلب", PartyId: customer.Id, PartyName: customer.Name,
                    RelatedType: nameof(Quote), RelatedId: quote.Id), cancellationToken);
            }
        }

        return new StoreImportResult(created.Count, matched, unmatched, issues, created);
    }

    private async Task<Customer> ResolveCustomerAsync(StoreOrder order, Dictionary<string, Customer> cache,
        CancellationToken cancellationToken)
    {
        var phone = order.Phone?.Trim();
        var cacheKey = string.IsNullOrWhiteSpace(phone) ? "name:" + order.CustomerName : "phone:" + phone;
        if (cache.TryGetValue(cacheKey, out var cached)) return cached;

        var customer = !string.IsNullOrWhiteSpace(phone)
            ? await _db.Customers.FirstOrDefaultAsync(c => !c.IsDeleted && c.Phone == phone, cancellationToken)
            : null;
        customer ??= await _db.Customers.FirstOrDefaultAsync(c => !c.IsDeleted && c.Name == order.CustomerName,
            cancellationToken);
        if (customer is not null)
        {
            cache[cacheKey] = customer;
            return customer;
        }

        customer = new Customer
        {
            Code = "ST-" + Math.Abs(order.CustomerName.GetHashCode()).ToString("X6", CultureInfo.InvariantCulture),
            Name = order.CustomerName,
            Phone = phone,
            Category = "merchant",
            CreatedAt = _clock.UtcNow
        };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync(cancellationToken);
        cache[cacheKey] = customer;
        return customer;
    }

    /// <summary>الملف: طلب، تاريخ، عميل، هاتف، SKU، كمية، سعر — أو تصدير متجر فيه أعمدة بنفس الأسماء.</summary>
    private static List<StoreOrder> ReadOrders(string filePath, List<StoreImportIssue> issues)
    {
        var rows = new List<string[]>();
        if (!File.Exists(filePath))
        {
            issues.Add(new StoreImportIssue("-", "الملف غير موجود"));
            return new List<StoreOrder>();
        }

        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        if (extension is ".xlsx" or ".xls")
        {
            using var workbook = new XLWorkbook(filePath);
            var sheet = workbook.Worksheets.First();
            var used = sheet.RangeUsed();
            if (used is null) return new List<StoreOrder>();
            for (var rowNo = used.FirstRow().RowNumber() + 1; rowNo <= used.LastRow().RowNumber(); rowNo++)
            {
                var cells = Enumerable.Range(1, used.ColumnCount()).Select(c => sheet.Cell(rowNo, c).GetString()).ToArray();
                if (cells.Any(c => !string.IsNullOrWhiteSpace(c))) rows.Add(cells);
            }
        }
        else
        {
            var lines = File.ReadAllLines(filePath);
            rows.AddRange(lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Split(',')));
        }

        var orders = new List<StoreOrder>();
        foreach (var cells in rows)
        {
            if (cells.Length < 6)
            {
                issues.Add(new StoreImportIssue(cells.FirstOrDefault() ?? "-", "صف ناقص الأعمدة"));
                continue;
            }

            var reference = cells[0].Trim();
            var date = DateOnly.TryParse(cells[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? parsed
                : DateOnly.FromDateTime(DateTime.Today);
            var customer = cells[2].Trim();
            var phone = cells[3].Trim();
            var sku = cells[4].Trim();
            decimal.TryParse(cells[5], NumberStyles.Any, CultureInfo.InvariantCulture, out var qty);
            var price = cells.Length > 6
                        && decimal.TryParse(cells[6], NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedPrice)
                ? parsedPrice
                : 0m;
            if (qty <= 0m)
            {
                issues.Add(new StoreImportIssue(reference, $"كمية غير صحيحة للصنف {sku}"));
                continue;
            }

            var order = orders.FirstOrDefault(o => o.Reference == reference);
            if (order is null)
            {
                order = new StoreOrder(reference, customer, phone, date, new List<StoreOrderLine>());
                orders.Add(order);
            }

            order.Lines.Add(new StoreOrderLine(sku, qty, price, cells.Length > 7 ? cells[7] : null));
        }

        return orders;
    }
}
