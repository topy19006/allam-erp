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

    /// <summary>
    /// عدّاد توقيع متزايد لكل ترخيص (بيقى جوه الحمولة الموقّعة): البرنامج بيرفض أي مظروف
    /// رقمه مش أكبر من آخر رقم قبله، فالردود القديمة المحفوظة (replay) بتبقى بلا قيمة.
    /// صفر = مظروف قديم من قبل ما العدّاد يتضاف (تراخيص أوفلاين).
    /// </summary>
    [JsonPropertyName("counter")] public long Counter { get; set; }

    /// <summary>مهلة الأوفلاين الموقّعة من السيرفر — البرنامج بياخدها من هنا مش من إعدادات محلية.</summary>
    [JsonPropertyName("graceDays")] public int GraceDays { get; set; }

    /// <summary>
    /// وقت السيرفر **جوّه الحمولة الموقّعة** — مرجع الوقت اللي البرنامج بيحسب عليه المهلة.
    /// قبل كده كان بياخده من حقل serverTime اللي في الرد، والرد نفسه مش موقّع، فأي حد
    /// بيكسر الاتصال كان بيقدر يحرّك مرجع الوقت من غير ما يلمس التوقيع.
    /// null في المظاريف القديمة (قبل الإضافة) — وقتها بس بنرجع لحقل الرد.
    /// </summary>
    [JsonPropertyName("serverTime")] public DateTime? ServerTimeUtc { get; set; }
}

public sealed class LicenseEnvelope
{
    [JsonPropertyName("payload")] public string Payload { get; set; } = string.Empty;
    [JsonPropertyName("signature")] public string Signature { get; set; } = string.Empty;
    [JsonPropertyName("algorithm")] public string Algorithm { get; set; } = "RSA-SHA256";
}
