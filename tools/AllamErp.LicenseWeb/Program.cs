using AllamErp.LicenseWeb;
using System.Security.Cryptography;
using System.Text.Json;
using AllamErp.Infrastructure.Licensing;

// لوحة إصدار مفاتيح الترخيص: توليد مفتاح موقّع، عرض المفاتيح الصادرة، وإلغاؤها.
// المفتاح الخاص بييجي من ALLAM_LICENSE_PRIVATE_KEY (مسار الملف) — مش بيتحفظ في الريبو.

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<LicenseStore>();
var app = builder.Build();

var store = app.Services.GetRequiredService<LicenseStore>();

// أول تشغيل: بيولّد زوج المفاتيح في فولدر اللوحة — مفيش أي إعداد يدوي.
LicenseKeyFiles.EnsureKeyPair();

app.MapGet("/", () => Results.Content(LicensePage.Html(store.All()), "text/html; charset=utf-8"));

app.MapGet("/api/licenses", () => Results.Json(store.All()));

app.MapPost("/api/licenses", (IssueRequest request) =>
{
    var privateKeyPath = LicenseKeyFiles.PrivateKeyPath();
    if (!File.Exists(privateKeyPath))
        return Results.BadRequest(new { error = "المفتاح الخاص مش موجود على السيرفر (ALLAM_LICENSE_PRIVATE_KEY)." });

    if (string.IsNullOrWhiteSpace(request.MachineId))
        return Results.BadRequest(new { error = "رقم الجهاز مطلوب." });

    var months = request.Months is > 0 and <= 120 ? request.Months.Value : 12;
    var issuedAt = DateTime.UtcNow;
    var payload = new LicensePayload
    {
        LicenseKey = Guid.NewGuid().ToString("N").ToUpperInvariant()[..16],
        CustomerName = request.CustomerName,
        MachineId = request.MachineId.Trim().ToUpperInvariant(),
        IssuedAt = issuedAt,
        ExpiresAt = issuedAt.AddMonths(months),
        Features = string.IsNullOrWhiteSpace(request.Features) ? "core" : request.Features,
        Edition = "standard"
    };

    using var rsa = RSA.Create();
    rsa.ImportFromPem(File.ReadAllText(privateKeyPath));
    var envelope = LicenseService.SignPayload(payload, rsa);

    var record = new IssuedLicense(payload.LicenseKey, payload.CustomerName, payload.MachineId,
        payload.IssuedAt, payload.ExpiresAt, payload.Features, false, envelope);
    store.Add(record);

    return Results.Json(new { record.LicenseKey, record.MachineId, record.ExpiresAt, record.Envelope });
});

app.MapPost("/api/licenses/{key}/revoke", (string key) =>
{
    var revoked = store.Revoke(key);
    return revoked ? Results.Ok(new { key, status = "revoked" }) : Results.NotFound(new { key });
});

app.Run();

public sealed record IssueRequest(string MachineId, string? CustomerName, int? Months, string? Features);

public sealed record IssuedLicense(string LicenseKey, string? CustomerName, string MachineId, DateTime IssuedAt,
    DateTime ExpiresAt, string? Features, bool Revoked, string Envelope);

/// <summary>سجل المفاتيح الصادرة — ملف JSON جنب التطبيق.</summary>
public sealed class LicenseStore
{
    private readonly string _path = Path.Combine(AppContext.BaseDirectory, "issued-licenses.json");
    private readonly List<IssuedLicense> _items;

    public LicenseStore()
    {
        _items = File.Exists(_path)
            ? JsonSerializer.Deserialize<List<IssuedLicense>>(File.ReadAllText(_path)) ?? new List<IssuedLicense>()
            : new List<IssuedLicense>();
    }

    public IReadOnlyList<IssuedLicense> All() => _items;

    public void Add(IssuedLicense license)
    {
        _items.Add(license);
        Save();
    }

    public bool Revoke(string key)
    {
        var index = _items.FindIndex(l => string.Equals(l.LicenseKey, key, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        _items[index] = _items[index] with { Revoked = true };
        Save();
        return true;
    }

    private void Save() => File.WriteAllText(_path, JsonSerializer.Serialize(_items, new JsonSerializerOptions { WriteIndented = true }));
}

public static class LicensePage
{
    public static string Html(IReadOnlyList<IssuedLicense> licenses)
    {
        var rows = string.Join("\n", licenses.Select(l => $"""
            <tr>
              <td class="mono">{l.LicenseKey}</td>
              <td>{l.CustomerName ?? "—"}</td>
              <td class="mono">{l.MachineId}</td>
              <td class="mono">{l.IssuedAt:yyyy-MM-dd}</td>
              <td class="mono">{l.ExpiresAt:yyyy-MM-dd}</td>
              <td>{(l.Revoked ? "ملغي" : "ساري")}</td>
            </tr>
            """));

        return $$"""
<!doctype html>
<html lang="ar" dir="rtl">
<head>
<meta charset="utf-8" />
<title>لوحة تراخيص مصنع علام</title>
<style>
  :root { color-scheme: light; }
  * { box-sizing: border-box; }
  body { font-family: "Segoe UI", Tahoma, sans-serif; background: #F3EEE3; color: #1F1B16; margin: 0; padding: 28px; }
  h1 { font-size: 22px; margin: 0 0 4px; }
  p.sub { color: #6B6259; font-size: 13px; margin: 0 0 22px; }
  .card { background: #fff; border: 1px solid #E2DACC; border-radius: 14px; padding: 18px; margin-bottom: 18px; }
  label { display: block; font-size: 12px; color: #6B6259; margin-bottom: 6px; }
  input { width: 100%; padding: 9px 10px; border: 1px solid #D8D0C2; border-radius: 9px; font-size: 13px; }
  .grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)) auto; gap: 12px; align-items: end; }
  button { background: #0B4A38; color: #F3EFE6; border: 0; border-radius: 10px; padding: 0 22px; height: 38px; font-size: 13px; font-weight: 700; cursor: pointer; white-space: nowrap; }
  table { width: 100%; border-collapse: collapse; table-layout: fixed; font-size: 12.5px; }
  th, td { text-align: right; padding: 11px 10px; border: 0; width: 16.66%; }
  thead th { background: #221E1A; color: #F3EFE6; font-size: 11px; font-weight: 600; }
  thead th:first-child { border-top-right-radius: 10px; }
  thead th:last-child { border-top-left-radius: 10px; }
  tbody td { border-bottom: 1px solid #EFE8DA; }
  tbody tr:last-child td { border-bottom: 0; }
  .mono { font-family: Consolas, monospace; direction: ltr; }
  #out { white-space: pre-wrap; font-family: Consolas, monospace; font-size: 11px; background: #FBF7EF; border-radius: 10px; padding: 12px; margin-top: 12px; display: none; }
</style>
</head>
<body>
  <h1>لوحة تراخيص مصنع علام</h1>
  <p class="sub">إصدار مفتاح موقّع لجهاز العميل، ومتابعة المفاتيح الصادرة وإلغاؤها.</p>
  <p class="sub">المفتاح العام بيتولّد أوتوماتيك في ملف <span class="mono">license-public-key.pem</span> جنب اللوحة — التطبيق بيقراه من نفس الفولدر، فمفيش أي إعداد يدوي.</p>

  <div class="card">
    <div class="grid">
      <div><label>رقم الجهاز</label><input id="machine" placeholder="ABCD1234EFGH5678" /></div>
      <div><label>اسم العميل</label><input id="customer" placeholder="ورشة النور للملابس" /></div>
      <div><label>المدة (شهور)</label><input id="months" value="12" /></div>
      <div><label>الميزات</label><input id="features" value="core" /></div>
      <button onclick="issue()">إصدار مفتاح</button>
    </div>
    <div id="out"></div>
  </div>

  <div class="card">
    <table>
      <thead><tr><th>المفتاح</th><th>العميل</th><th>الجهاز</th><th>الإصدار</th><th>الانتهاء</th><th>الحالة</th></tr></thead>
      <tbody>{{(rows.Length == 0 ? "<tr><td colspan=\"6\">مفيش مفاتيح صادرة لسه.</td></tr>" : rows)}}</tbody>
    </table>
  </div>

<script>
async function issue() {
  const body = {
    machineId: document.getElementById('machine').value,
    customerName: document.getElementById('customer').value,
    months: parseInt(document.getElementById('months').value || '12', 10),
    features: document.getElementById('features').value
  };
  const res = await fetch('/api/licenses', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  const data = await res.json();
  const out = document.getElementById('out');
  out.style.display = 'block';
  out.textContent = res.ok ? JSON.stringify(data, null, 2) : (data.error || 'خطأ');
}
</script>
</body>
</html>
""";
    }
}
