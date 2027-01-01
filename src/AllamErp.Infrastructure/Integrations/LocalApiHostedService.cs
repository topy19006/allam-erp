using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AllamErp.Infrastructure.Integrations;

public sealed record ApiKeyCreated(int Id, string Name, string Scope, string PlainKey, string Prefix);

/// <summary>
/// بند ١٩٤: واجهة برمجية محلية (localhost) للقراءة/الكتابة بمفتاح تحقق،
/// عشان أي أداة تانية (تابلت ورشة، تطبيق جرد) تتكامل من غير ما تلمس قاعدة البيانات مباشرة.
/// مقفولة افتراضيًا، وبترد بس على 127.0.0.1 إلا لو المستخدم سمح بالشبكة المحلية.
/// </summary>
public sealed class LocalApiHostedService : IDisposable
{
    private readonly IServiceScopeFactory _scopeFactory;
    // مش بناخد IntegrationSettingsService مباشرة: هو Scoped وبيمسك DbContext،
    // والخدمة دي Singleton بتعيش طول عمر البرنامج (captive dependency).
    // بنقرا الإعدادات من scope قصير العمر كل مرة.
    private readonly ILogger<LocalApiHostedService> _logger;
    private HttpListener? _listener;
    private CancellationTokenSource? _stop;
    private Task? _loop;

    public LocalApiHostedService(IServiceScopeFactory scopeFactory, ILogger<LocalApiHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <summary>قراءة إعداد تكامل من scope قصير العمر — مفيش DbContext بيعيش مع الـSingleton.</summary>
    private async Task<T> ReadSettingAsync<T>(Func<IntegrationSettingsService, CancellationToken, Task<T>> read,
        T fallback, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<IntegrationSettingsService>();
            return await read(settings, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "integration setting read failed");
            return fallback;
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var enabled = await ReadSettingAsync(
                (settings, token) => settings.GetBoolAsync(IntegrationKeys.ApiEnabled, false, token),
                false, cancellationToken);
            if (!enabled) return;
            await StartListenerAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "local api did not start");
        }
    }

    /// <summary>تشغيل/إيقاف من الشاشة بعد تغيير الإعداد — بدون إعادة تشغيل البرنامج.</summary>
    public async Task StartListenerAsync(CancellationToken cancellationToken = default)
    {
        if (_listener is not null) return;

        var port = await ReadSettingAsync(
            (settings, token) => settings.GetIntAsync(IntegrationKeys.ApiPort, 5199, token), 5199, cancellationToken);
        var lan = await ReadSettingAsync(
            (settings, token) => settings.GetBoolAsync(IntegrationKeys.ApiListenOnLan, false, token),
            false, cancellationToken);
        var prefix = lan ? $"http://+:{port}/" : $"http://127.0.0.1:{port}/";

        _listener = new HttpListener();
        _listener.Prefixes.Add(prefix);
        _listener.Start();
        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => AcceptAsync(_stop.Token), CancellationToken.None);
        _logger.LogInformation("local api listening on {Prefix}", prefix);
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        _stop?.Cancel();
        try
        {
            _listener?.Stop();
            _listener?.Close();
        }
        catch
        {
            // already closed
        }

        _listener = null;
        return Task.CompletedTask;
    }

    private async Task AcceptAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _listener is { IsListening: true })
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(context, cancellationToken), CancellationToken.None);
        }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        try
        {
            var request = context.Request;
            var path = (request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
            var key = request.Headers["X-Api-Key"] ?? request.QueryString["key"];

            if (path is "/api/health" or "")
            {
                await WriteAsync(context, 200, new { status = "ok", time = DateTime.UtcNow });
                return;
            }

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IIntegrationDbContext>();
            var authorized = await AuthorizeAsync(db, key, request.HttpMethod != "GET", cancellationToken);
            if (!authorized)
            {
                await WriteAsync(context, 401, new { error = "مفتاح غير صالح أو مش عنده صلاحية الكتابة" });
                return;
            }

            switch (path)
            {
                case "/api/items":
                {
                    var query = request.QueryString["q"] ?? string.Empty;
                    var items = await db.Items.Where(i => !i.IsDeleted
                                                          && (query == "" || i.Sku.Contains(query) || i.Name.Contains(query)))
                        .OrderBy(i => i.Sku).Take(200)
                        .Select(i => new { i.Id, i.Sku, i.Name, i.SalePrice, i.AvgCost, i.BaseUnit }).ToListAsync(cancellationToken);
                    await WriteAsync(context, 200, items);
                    return;
                }

                case "/api/stock":
                {
                    var sku = request.QueryString["sku"];
                    var rows = await (from balance in db.StockBalances
                                      join item in db.Items on balance.ItemId equals item.Id
                                      join warehouse in db.Warehouses on balance.WarehouseId equals warehouse.Id
                                      where sku == null || item.Sku == sku
                                      select new { item.Sku, item.Name, Warehouse = warehouse.NameAr, balance.Qty, item.AvgCost })
                        .Take(500).ToListAsync(cancellationToken);
                    await WriteAsync(context, 200, rows);
                    return;
                }

                case "/api/invoices":
                {
                    var fromRaw = request.QueryString["from"];
                    var toRaw = request.QueryString["to"];
                    // باراميترات الـAPI بتتقرا بنفس قواعد الشاشة: أرقام عربي وإنجليزي، و`/` و`.` و`-`.
                    // قبل كده كانت `DateOnly.TryParse` بثقافة الجهاز — نفس النداء كان بيدي نتيجة
                    // مختلفة على جهاز مختلف، و«2027-01-01» كان بيرجع للافتراضي بهدوء.
                    var from = ArabicInput.TryDate(fromRaw, out var f) ? f : DateOnly.FromDateTime(DateTime.Today.AddDays(-30));
                    var to = ArabicInput.TryDate(toRaw, out var t) ? t : DateOnly.FromDateTime(DateTime.Today);
                    var invoices = await db.Invoices
                        .Where(i => !i.IsDeleted && i.InvoiceDate >= from && i.InvoiceDate <= to)
                        .OrderByDescending(i => i.InvoiceDate).Take(500)
                        .Select(i => new { i.Id, i.InvoiceNumber, i.InvoiceDate, i.Total, i.PaidAmount, i.Status })
                        .ToListAsync(cancellationToken);
                    await WriteAsync(context, 200, invoices);
                    return;
                }

                case "/api/orders":
                {
                    var orders = await db.ProductionOrders.Where(o => !o.IsDeleted)
                        .OrderBy(o => o.DueDate).Take(500)
                        .Select(o => new { o.Id, o.OrderNumber, o.DueDate, o.Qty, o.Status, o.Department })
                        .ToListAsync(cancellationToken);
                    await WriteAsync(context, 200, orders);
                    return;
                }

                default:
                    await WriteAsync(context, 404, new { error = "المسار غير موجود" });
                    return;
            }
        }
        catch (Exception ex)
        {
            try
            {
                await WriteAsync(context, 500, new { error = ex.Message });
            }
            catch
            {
                // the client may already be gone
            }
        }
    }

    private static async Task<bool> AuthorizeAsync(IIntegrationDbContext db, string? key, bool requiresWrite,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        var hash = Hash(key);
        var record = await db.ApiKeys.FirstOrDefaultAsync(k => k.KeyHash == hash && k.IsActive, cancellationToken);
        if (record is null) return false;
        if (requiresWrite && record.Scope != "write") return false;
        record.LastUsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static async Task WriteAsync(HttpListenerContext context, int status, object payload)
    {
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = false });
        var bytes = Encoding.UTF8.GetBytes(json);
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.OutputStream.Close();
    }

    public void Dispose()
    {
        _stop?.Dispose();
        _listener?.Close();
    }
}

/// <summary>إنشاء/إلغاء مفاتيح الواجهة — المفتاح بيتعرض مرة واحدة بس والباقي هاش.</summary>
public sealed class ApiKeyService
{
    private readonly IIntegrationDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public ApiKeyService(IIntegrationDbContext db, IClock clock, ICurrentUser user)
    {
        _db = db;
        _clock = clock;
        _user = user;
    }

    public async Task<ApiKeyCreated> CreateAsync(string name, string scope = "read",
        CancellationToken cancellationToken = default)
    {
        var plain = "ak_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();
        var record = new ApiKeyRecord
        {
            Name = name,
            Scope = scope == "write" ? "write" : "read",
            Prefix = plain[..10],
            KeyHash = LocalApiHostedService.Hash(plain),
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _user.UserId
        };
        _db.ApiKeys.Add(record);
        await _db.SaveChangesAsync(cancellationToken);
        return new ApiKeyCreated(record.Id, record.Name, record.Scope, plain, record.Prefix);
    }

    public async Task<IReadOnlyList<ApiKeyRecord>> ListAsync(CancellationToken cancellationToken = default) =>
        await _db.ApiKeys.OrderByDescending(k => k.CreatedAt).ToListAsync(cancellationToken);

    public async Task RevokeAsync(int id, CancellationToken cancellationToken = default)
    {
        var record = await _db.ApiKeys.FirstOrDefaultAsync(k => k.Id == id, cancellationToken);
        if (record is null) return;
        record.IsActive = false;
        await _db.SaveChangesAsync(cancellationToken);
    }
}
