using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.SalesBench;

/// <summary>حجم قاعدة الاختبار: الفواتير والسطور والعملاء والإشعارات والتحصيلات والمندوبين.</summary>
public sealed record BenchProfile(string Name, int Customers, int Items, int Reps, int Invoices, int CreditNotes,
    int Payments)
{
    public static BenchProfile Of(string scale) => scale switch
    {
        "small" => new BenchProfile("small", 300, 200, 50, 1_500, 400, 2_000),
        _ => new BenchProfile("large", 12_000, 2_000, 5_000, 150_000, 40_000, 200_000)
    };
}

/// <summary>بيزرع البيانات بالحجم المطلوب — الفواتير بسطورها، والتحصيلات والإشعارات مربوطة بيها.</summary>
public static class SalesSeeder
{
    private static readonly DateOnly Start = new(2025, 1, 1);

    public static async Task SeedAsync(AppDbContext db, BenchProfile profile, Action<string> log)
    {
        var random = new Random(20261230);
        var now = new DateTime(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);
        db.ChangeTracker.AutoDetectChangesEnabled = false;

        log($"عملاء {profile.Customers.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}…");
        var customers = new List<Customer>(profile.Customers);
        for (var i = 1; i <= profile.Customers; i++)
            customers.Add(new Customer
            {
                Code = $"C-{i:000000}",
                Name = i % 3 == 0 ? $"Customer {i:000000}" : $"عميل {i:000000}",
                Phone = $"010{i:0000000}",
                PaymentTermsDays = 30,
                Category = "factory",
                CreatedAt = now
            });
        await BulkAsync(db, customers, 4_000);

        log($"أصناف {profile.Items.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}…");
        var items = new List<Item>(profile.Items);
        for (var i = 1; i <= profile.Items; i++)
            items.Add(new Item
            {
                Sku = $"SKU-{i:00000}",
                Name = i % 4 == 0 ? $"Fabric {i:00000}" : $"قماش {i:00000}",
                BaseUnit = "متر",
                SalePrice = 20m + i % 180,
                AvgCost = 10m + i % 90,
                IsActive = true,
                CreatedAt = now
            });
        await BulkAsync(db, items, 2_000);

        log($"مندوبين {profile.Reps.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}…");
        var reps = new List<SalesRepresentative>(profile.Reps);
        for (var i = 1; i <= profile.Reps; i++)
            reps.Add(new SalesRepresentative
            {
                Code = $"R-{i:00000}",
                Name = $"مندوب {i:00000}",
                Phone = $"011{i:0000000}",
                CommissionPct = 1m + i % 5,
                IsActive = true,
                CreatedAt = now
            });
        await BulkAsync(db, reps, 2_000);

        var customerIds = await db.Customers.AsNoTracking().Select(c => c.Id).ToListAsync();
        var itemIds = await db.Items.AsNoTracking().Select(i => i.Id).ToListAsync();
        var repIds = await db.SalesRepresentatives.AsNoTracking().Select(r => r.Id).ToListAsync();

        log($"فواتير {profile.Invoices.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} + سطور…");
        var invoiceWatch = System.Diagnostics.Stopwatch.StartNew();
        var batch = new List<Invoice>(1_000);
        for (var n = 1; n <= profile.Invoices; n++)
        {
            var day = random.Next(0, 729);
            var date = Start.AddDays(day);
            var customerId = customerIds[random.Next(customerIds.Count)];
            var lineCount = 2 + random.Next(4);
            var invoice = new Invoice
            {
                InvoiceNumber = $"INV-{n:0000000}",
                CustomerId = customerId,
                InvoiceDate = date,
                DueDate = date.AddDays(30),
                Kind = InvoiceKinds.Tax,
                Status = InvoiceStatus.Paid,
                DiscountKind = "none",
                CurrencyCode = CurrencyCodes.Base,
                FxRate = 1m,
                SalesRepId = repIds[random.Next(repIds.Count)],
                CommissionPct = 2m,
                CreatedAt = now,
                CreatedByUserId = 1
            };

            for (var line = 1; line <= lineCount; line++)
            {
                var qty = 10 + random.Next(490);
                var price = 5m + random.Next(195);
                var net = qty * price;
                var vat = Math.Round(net * 0.14m, 2);
                invoice.Lines.Add(new InvoiceLine
                {
                    LineNo = line,
                    ItemId = itemIds[random.Next(itemIds.Count)],
                    Description = $"بند {line}",
                    Qty = qty,
                    UnitPrice = price,
                    Discount = 0m,
                    Net = net,
                    VatRatePct = 14m,
                    Vat = vat,
                    Total = net + vat,
                    DeliveredQty = qty
                });
                invoice.Subtotal += net;
                invoice.VatAmount += vat;
            }

            invoice.Total = invoice.Subtotal + invoice.VatAmount;
            invoice.BaseTotal = invoice.Total;
            invoice.CogsAmount = Math.Round(invoice.Subtotal * 0.62m, 2);
            invoice.CogsPosted = true;

            var kind = random.Next(100);
            if (kind < 60)
            {
                invoice.Status = InvoiceStatus.Paid;
                invoice.PaidAmount = invoice.Total;
            }
            else if (kind < 90)
            {
                invoice.Status = InvoiceStatus.PartiallyPaid;
                invoice.PaidAmount = Math.Round(invoice.Total * 0.4m, 2);
            }
            else
            {
                invoice.Status = InvoiceStatus.Issued;
                invoice.PaidAmount = 0m;
            }

            invoice.CommissionAmount = Math.Round(invoice.Total * invoice.CommissionPct / 100m, 2);
            batch.Add(invoice);
            if (batch.Count >= 1_000)
            {
                db.Invoices.AddRange(batch);
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                batch.Clear();
                if (n % 25_000 == 0) log($"  {n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} فاتورة… {invoiceWatch.Elapsed.TotalSeconds:0}ث");
            }
        }

        if (batch.Count > 0)
        {
            db.Invoices.AddRange(batch);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        log($"  الفواتير خلصت في {invoiceWatch.Elapsed.TotalSeconds:0}ث");

        log("تحصيلات وإشعارات دائنة…");
        var invoices = new List<(int Id, int CustomerId, decimal Total, decimal Paid, DateOnly Date)>();
        await using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "SELECT Id, CustomerId, Total, PaidAmount, InvoiceDate FROM Invoices";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                invoices.Add((reader.GetInt32(0), reader.GetInt32(1), reader.GetDecimal(2), reader.GetDecimal(3),
                    DateOnly.Parse(reader.GetString(4))));
        }

        var payments = new List<InvoicePayment>(profile.Payments);
        foreach (var invoice in invoices)
        {
            if (invoice.Paid <= 0m) continue;
            var split = payments.Count % 3 == 0 && invoice.Paid > 10m;
            if (split)
            {
                var first = Math.Round(invoice.Paid * 0.6m, 2);
                payments.Add(Payment(invoice, first));
                payments.Add(Payment(invoice, invoice.Paid - first));
            }
            else
            {
                payments.Add(Payment(invoice, invoice.Paid));
            }

            if (payments.Count >= profile.Payments * 1.4) break;
        }

        await BulkAsync(db, payments, 5_000);

        // الإشعار الدائن بيتعمل بس على فاتورة لسه عليها متبقي أكبر من قيمته — نفس قاعدة الخدمة.
        var creditable = invoices.Where(i => i.Total - i.Paid > i.Total * 0.06m).ToList();
        var notes = new List<CreditNote>(profile.CreditNotes);
        for (var n = 0; n < profile.CreditNotes && creditable.Count > 0; n++)
        {
            var invoice = creditable[random.Next(creditable.Count)];
            var amount = Math.Round(invoice.Total * 0.05m, 2);
            notes.Add(new CreditNote
            {
                NoteNumber = $"CN-{n + 1:000000}",
                InvoiceId = invoice.Id,
                CustomerId = invoice.CustomerId,
                IssueDate = invoice.Date,
                Reason = "مرتجع",
                Subtotal = amount,
                VatAmount = Math.Round(amount * 0.14m, 2),
                Total = amount + Math.Round(amount * 0.14m, 2),
                Status = "issued",
                CreatedAt = now
            });
        }

        await BulkAsync(db, notes, 5_000);

        log("تحديث أرصدة العملاء…");
        // raw-sql-ok: العمود بيتكتب من مجموع أعمدة مخزّنة بنفس المقياس (×١٠^٤ داخل، ×١٠^٤ خارج) — مفيش قسمة مطلوبة.
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE Customers SET Balance = COALESCE((
                SELECT SUM(i.Total - i.PaidAmount) FROM Invoices i
                WHERE i.CustomerId = Customers.Id AND i.IsDeleted = 0 AND i.Status <> 'cancelled'), 0)
              - COALESCE((
                SELECT SUM(c.Total) FROM CreditNotes c
                WHERE c.CustomerId = Customers.Id AND c.Status <> 'cancelled'), 0)
            """);

        db.ChangeTracker.AutoDetectChangesEnabled = true;
        log("الزرع خلص.");
    }

    private static InvoicePayment Payment((int Id, int CustomerId, decimal Total, decimal Paid, DateOnly Date) invoice,
        decimal amount) => new()
    {
        InvoiceId = invoice.Id,
        PaymentDate = invoice.Date.AddDays(5),
        Amount = amount,
        Method = "cash",
        CurrencyCode = CurrencyCodes.Base,
        FxRate = 1m,
        BaseAmount = amount
    };

    private static async Task BulkAsync<T>(AppDbContext db, List<T> rows, int batchSize) where T : class
    {
        for (var i = 0; i < rows.Count; i += batchSize)
        {
            db.Set<T>().AddRange(rows.Skip(i).Take(batchSize));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
    }
}
