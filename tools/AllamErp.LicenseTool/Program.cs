using System.Security.Cryptography;
using System.Text.Json;
using AllamErp.Infrastructure.Licensing;

// Issues a signed .lic file. The RSA private key stays with the issuer and is never shipped
// with the client application or committed to the repository.
//
//   AllamErp.LicenseTool --machine-id ABCD1234EFGH5678 --customer "اسم العميل" \
//       --months 12 --private-key /secure/allam-erp-license-private.pem --out license.lic

var argsMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
for (var i = 0; i < args.Length; i++)
{
    if (!args[i].StartsWith("--")) continue;
    var key = args[i][2..];
    var value = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : string.Empty;
    argsMap[key] = value;
}

if (!argsMap.TryGetValue("machine-id", out var machineId) || string.IsNullOrWhiteSpace(machineId))
{
    Console.Error.WriteLine("--machine-id is required");
    return 2;
}

if (!argsMap.TryGetValue("private-key", out var privateKeyPath) || !File.Exists(privateKeyPath))
{
    Console.Error.WriteLine("--private-key is required and must exist");
    return 2;
}

var months = argsMap.TryGetValue("months", out var monthsRaw) && int.TryParse(monthsRaw, out var m) ? m : 12;
var customer = argsMap.TryGetValue("customer", out var c) ? c : null;
var features = argsMap.TryGetValue("features", out var f) ? f : "core";
var outPath = argsMap.TryGetValue("out", out var o) && !string.IsNullOrWhiteSpace(o) ? o : "license.lic";

var issuedAt = DateTime.UtcNow;
var payload = new LicensePayload
{
    LicenseKey = Guid.NewGuid().ToString("N").ToUpperInvariant()[..16],
    CustomerName = customer,
    MachineId = machineId.Trim().ToUpperInvariant(),
    IssuedAt = issuedAt,
    ExpiresAt = issuedAt.AddMonths(months),
    Features = features,
    Edition = "standard"
};

using var rsa = RSA.Create();
rsa.ImportFromPem(File.ReadAllText(privateKeyPath));

var envelopeJson = LicenseService.SignPayload(payload, rsa);
await File.WriteAllTextAsync(outPath, envelopeJson);

Console.WriteLine(JsonSerializer.Serialize(new
{
    payload.LicenseKey,
    payload.MachineId,
    payload.IssuedAt,
    payload.ExpiresAt,
    file = Path.GetFullPath(outPath)
}, new JsonSerializerOptions { WriteIndented = true }));

return 0;
