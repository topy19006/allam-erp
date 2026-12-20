using System.Text.Json.Serialization;

namespace AllamErp.Infrastructure.Licensing;

public sealed class LicensePayload
{
    [JsonPropertyName("licenseKey")] public string LicenseKey { get; set; } = string.Empty;
    [JsonPropertyName("customerName")] public string? CustomerName { get; set; }
    [JsonPropertyName("machineId")] public string MachineId { get; set; } = string.Empty;
    [JsonPropertyName("issuedAt")] public DateTime IssuedAt { get; set; }
    [JsonPropertyName("expiresAt")] public DateTime ExpiresAt { get; set; }
    [JsonPropertyName("features")] public string? Features { get; set; }
    [JsonPropertyName("edition")] public string Edition { get; set; } = "standard";
}

public sealed class LicenseEnvelope
{
    [JsonPropertyName("payload")] public string Payload { get; set; } = string.Empty;
    [JsonPropertyName("signature")] public string Signature { get; set; } = string.Empty;
    [JsonPropertyName("algorithm")] public string Algorithm { get; set; } = "RSA-SHA256";
}
