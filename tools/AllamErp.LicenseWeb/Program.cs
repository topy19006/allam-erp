using System.Security.Cryptography;
using System.Text.Json;
using AllamErp.Infrastructure.Licensing;

// لوحة المالك: بتاخد بصمة الجهاز + اسم الورشة + المدة + عدد الأجهزة وتطلع كود تفعيل.
// اللوحة دي تفضل مع المالك بس — مش بتتوزع مع العميل.

// أوامر سطر أوامر للمفتاح (بتتنفذ من غير ما تفتح اللوحة):
//   AllamErp.LicenseWeb.exe --export-server-key C:\AllamKeys\server-key.pem
//   AllamErp.LicenseWeb.exe --print-keys
if (LicenseWebCli.TryRun(args)) return;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<CodeStore>();
var app = builder.Build();

var store = app.Services.GetRequiredService<CodeStore>();

// أول تشغيل: بيولّد زوج مفاتيح ECDSA P-256 في فولدر اللوحة.
// المفتاح الخاص بيفضل هنا عند المالك، والتطبيق معاه المفتاح العام بس.
OwnerSigningKeys.EnsureKeyPair();

// مفتاح اللوحة لازم يكون هو نفسه اللي النسخة بتوثق فيه. لو مختلف، الأكواد هتطلع ومحدش هيعرف
// يفعلها عند العميل — فبنقفل قبل ما نوقّع بدل ما نضيّع وقت المالك والعميل.
if (!LicenseKeys.DevKeyOverrideEnabled && !OwnerSigningKeys.PanelKeyIsTrusted(out var panelFp, out var trustedFps))
{
    Console.Error.WriteLine("مفتاح الترخيص اللي في اللوحة مش هو المفتاح اللي النسخة بتوثق فيه.");
    Console.Error.WriteLine($"  بصمة مفتاح اللوحة: {panelFp}");
    foreach (var fingerprint in trustedFps) Console.Error.WriteLine($"  بصمة مفتاح موثوق في البرنامج: {fingerprint}");
    Console.Error.WriteLine("حل المشكلة: حط ملف license-private-key.pem الرسمي (اللي مفتاحه العام مدمج في النسخة)");
    Console.Error.WriteLine("في فولدر اللوحة أو في متغير ALLAM_LICENSE_PRIVATE_KEY، وبعدها شغّل اللوحة تاني.");
    Environment.Exit(3);
}

app.MapGet("/", () => Results.Content(LicensePage.Html(store.All()), "text/html; charset=utf-8"));

app.MapGet("/api/codes", () => Results.Json(store.All()));

app.MapPost("/api/codes", (IssueRequest request) =>
{
    if (string.IsNullOrWhiteSpace(request.MachineId))
        return Results.BadRequest(new { error = "بصمة الجهاز مطلوبة." });

    if (string.IsNullOrWhiteSpace(request.WorkshopName))
        return Results.BadRequest(new { error = "اسم الورشة مطلوب." });

    var months = request.Months is > 0 and <= 120 ? request.Months.Value : 12;
    var devices = request.Devices is > 0 and <= 255 ? request.Devices.Value : 1;
    var issuedAt = DateTime.UtcNow;
    var expiresAt = issuedAt.AddMonths(months);
    var machineId = request.MachineId.Trim().ToUpperInvariant();

    string code;
    using (var privateKey = OwnerSigningKeys.LoadPrivateKey())
    {
        code = LicenseCode.Generate(machineId, expiresAt, devices, privateKey);
    }

    var record = new IssuedCode(code, request.WorkshopName.Trim(), machineId, issuedAt, expiresAt, devices, false);
    store.Add(record);

    return Results.Json(new { code, machineId, expiresAt, devices, workshopName = record.WorkshopName,
        publicKeyPath = LicenseKeys.PublicKeyPath() });
});

app.MapPost("/api/codes/{code}/revoke", (string code) =>
{
    var revoked = store.Revoke(code);
    return revoked ? Results.Ok(new { code, status = "revoked" }) : Results.NotFound(new { code });
});

app.Run();

public sealed record IssueRequest(string? MachineId, string? WorkshopName, int? Months, int? Devices);

public sealed record IssuedCode(string Code, string WorkshopName, string MachineId, DateTime IssuedAt,
    DateTime ExpiresAt, int Devices, bool Revoked);

/// <summary>سجل الأكواد الصادرة — ملف JSON جنب اللوحة.</summary>
public sealed class CodeStore
{
    private readonly string _path = Path.Combine(AppContext.BaseDirectory, "issued-codes.json");
    private readonly List<IssuedCode> _items;

    public CodeStore()
    {
        _items = File.Exists(_path)
            ? JsonSerializer.Deserialize<List<IssuedCode>>(File.ReadAllText(_path)) ?? new List<IssuedCode>()
            : new List<IssuedCode>();
    }

    public IReadOnlyList<IssuedCode> All() => _items;

    public void Add(IssuedCode code)
    {
        _items.Add(code);
        Save();
    }

    public bool Revoke(string code)
    {
        var index = _items.FindIndex(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        _items[index] = _items[index] with { Revoked = true };
        Save();
        return true;
    }

    private void Save() => File.WriteAllText(_path, JsonSerializer.Serialize(_items, new JsonSerializerOptions { WriteIndented = true }));
}

public static class LicensePage
{
    public static string Html(IReadOnlyList<IssuedCode> codes)
    {
        var rows = string.Join("\n", codes.Select(c => $"""
            <tr>
              <td class="mono">{c.Code}</td>
              <td>{c.WorkshopName}</td>
              <td class="mono">{c.MachineId}</td>
              <td class="mono">{c.Devices}</td>
              <td class="mono">{c.IssuedAt:yyyy-MM-dd}</td>
              <td class="mono">{c.ExpiresAt:yyyy-MM-dd}</td>
              <td>{(c.Revoked ? "ملغي" : "ساري")}</td>
            </tr>
            """));

        return $$"""
<!doctype html>
<html lang="ar" dir="rtl">
<head>
<meta charset="utf-8" />
<title>لوحة أكواد علام تكستايل</title>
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
  table { width: 100%; border-collapse: collapse; font-size: 12.5px; }
  th, td { text-align: right; padding: 11px 10px; border: 0; }
  thead th { background: #221E1A; color: #F3EFE6; font-size: 11px; font-weight: 600; }
  thead th:first-child { border-top-right-radius: 10px; }
  thead th:last-child { border-top-left-radius: 10px; }
  tbody td { border-bottom: 1px solid #EFE8DA; }
  tbody tr:last-child td { border-bottom: 0; }
  .mono { font-family: Consolas, monospace; direction: ltr; text-align: right; white-space: nowrap; }
  #out { white-space: pre-wrap; font-family: Consolas, monospace; font-size: 13px; background: #FBF7EF; border-radius: 10px; padding: 12px; margin-top: 12px; display: none; }
  #out b { font-size: 15px; letter-spacing: 1px; }
</style>
</head>
<body>
  <h1>لوحة أكواد علام تكستايل</h1>
  <p class="sub">إصدار كود تفعيل لجهاز ورشة، ومتابعة الأكواد الصادرة وإلغاؤها. اللوحة دي للمالك بس.</p>
  <p class="sub">المفتاح الخاص بيتولّد هنا أول تشغيل ويفضل في الفولدر ده — التطبيق بياخد المفتاح العام بس.</p>

  <div class="card">
    <div class="grid">
      <div><label>بصمة الجهاز</label><input id="machine" placeholder="ABCD1234EFGH5678" /></div>
      <div><label>اسم الورشة</label><input id="workshop" placeholder="ورشة النور للملابس" /></div>
      <div><label>المدة (شهور)</label><input id="months" value="12" /></div>
      <div><label>عدد الأجهزة</label><input id="devices" value="1" /></div>
      <button onclick="issue()">إصدار كود</button>
    </div>
    <div id="out"></div>
  </div>

  <div class="card">
    <table>
      <thead><tr><th>الكود</th><th>الورشة</th><th>الجهاز</th><th>الأجهزة</th><th>الإصدار</th><th>الانتهاء</th><th>الحالة</th></tr></thead>
      <tbody>{{(rows.Length == 0 ? "<tr><td colspan=\"7\">مفيش أكواد صادرة لسه.</td></tr>" : rows)}}</tbody>
    </table>
  </div>

<script>
async function issue() {
  const body = {
    machineId: document.getElementById('machine').value,
    workshopName: document.getElementById('workshop').value,
    months: parseInt(document.getElementById('months').value || '12', 10),
    devices: parseInt(document.getElementById('devices').value || '1', 10)
  };
  const res = await fetch('/api/codes', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  const data = await res.json();
  const out = document.getElementById('out');
  out.style.display = 'block';
  out.innerHTML = res.ok
    ? 'الكود: <b>' + data.code + '</b><br/>صالح حتى ' + data.expiresAt.slice(0, 10) + ' · ' + data.devices + ' جهاز'
    : (data.error || 'خطأ');
}
</script>
</body>
</html>
""";
    }
}


/// <summary>
/// أدوات المفتاح: تصدير المفتاح الخاص بصيغة PKCS#8 (اللي Cloudflare بتفهمها) عشان يتحمّل
/// كسر على الوركر، وطباعة بصمة المفتاحين للمقارنة قبل أي بيعة.
/// </summary>
public static class LicenseWebCli
{
    public static bool TryRun(string[] args)
    {
        if (args.Length == 0) return false;
        var command = args[0];
        if (command is not ("--export-server-key" or "--print-keys")) return false;

        OwnerSigningKeys.EnsureKeyPair();
        var privatePath = OwnerSigningKeys.PrivateKeyPath();
        if (!File.Exists(privatePath))
        {
            Console.Error.WriteLine($"مفتاح الترخيص الخاص مش موجود: {privatePath}");
            Environment.ExitCode = 2;
            return true;
        }

        using var ecdsa = System.Security.Cryptography.ECDsa.Create();
        ecdsa.ImportFromPem(File.ReadAllText(privatePath));
        var panelFingerprint = Fingerprint(ecdsa.ExportSubjectPublicKeyInfo());

        // التطبيق بقى بيوثق في أكتر من مفتاح (مفتاح اللوحة ومفتاح السيرفر السحابي).
        var trusted = LicenseKeys.TrustedPublicKeys()
            .Select(pem =>
            {
                using var key = System.Security.Cryptography.ECDsa.Create();
                key.ImportFromPem(pem);
                return Fingerprint(key.ExportSubjectPublicKeyInfo());
            })
            .Distinct()
            .ToList();
        var panelIsTrusted = trusted.Contains(panelFingerprint);

        if (command == "--print-keys")
        {
            Console.WriteLine($"بصمة مفتاح اللوحة: {panelFingerprint}");
            foreach (var fingerprint in trusted)
                Console.WriteLine($"بصمة مفتاح موثوق في البرنامج: {fingerprint}");
            Console.WriteLine(panelIsTrusted
                ? "المفتاحين متطابقين — أكواد التفعيل والسيريال هيشتغلوا عند العميل."
                : "المفتاحين مختلفين — السيريال السحابي هيرفض إلا لو المفتاح العام في wrangler.toml اتغيّر.");
            return true;
        }

        var target = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "server-key.pem");
        File.WriteAllText(target, ecdsa.ExportPkcs8PrivateKeyPem());
        Console.WriteLine($"اتكتب المفتاح الخاص (PKCS#8): {target}");
        Console.WriteLine($"بصمة المفتاح: {panelFingerprint}");
        Console.WriteLine(panelIsTrusted
            ? "المفتاح ده موثوق في البرنامج — مفيش rebuild مطلوب."
            : "تحذير: المفتاح ده مش من ضمن المفاتيح الموثوقة في البرنامج — التراخيص هتترفض عنده.");
        Console.WriteLine("ارفعه على الوركر: npx wrangler secret put LICENSE_PRIVATE_KEY_ECDSA < " + target);
        Console.WriteLine("المفتاح ده سر — ميتحطش في لينك تحميل ولا في الريبو ولا في رسالة.");
        return true;
    }

    private static string Fingerprint(byte[] subjectPublicKeyInfo) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(subjectPublicKeyInfo)).ToLowerInvariant();
}
