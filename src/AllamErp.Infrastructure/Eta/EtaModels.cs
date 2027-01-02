using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AllamErp.Infrastructure.Eta;

/// <summary>
/// مستند الفاتورة الإلكترونية بشكل ETA (Invoice v1.0) — أسماء الخصائص هنا هي نفس أسماء JSON
/// المطلوبة في المواصفة الرسمية حرفيًا. المصدر: SDK بتاع مصلحة الضرائب
/// https://sdk.invoicing.eta.gov.eg/documents/invoice-v1-0/
/// </summary>
public sealed class EtaInvoiceDocument
{
    [JsonPropertyName("issuer")] public EtaTaxpayer Issuer { get; set; } = new();

    [JsonPropertyName("receiver")] public EtaTaxpayer Receiver { get; set; } = new();

    /// <summary>نوع المستند: i للفاتورة (حرف صغير زي ما المواصفة بتقول).</summary>
    [JsonPropertyName("documentType")] public string DocumentType { get; set; } = "i";

    [JsonPropertyName("documentTypeVersion")] public string DocumentTypeVersion { get; set; } = "1.0";

    /// <summary>وقت الإصدار بتوقيت UTC بصيغة yyyy-MM-ddTHH:mm:ssZ — ممنوع يكون في المستقبل.</summary>
    [JsonPropertyName("dateTimeIssued")] public string DateTimeIssued { get; set; } = string.Empty;

    /// <summary>كود النشاط الضريبي (٤ أرقام من جدول أنشطة ETA) — 1811 = الطباعة.</summary>
    [JsonPropertyName("taxpayerActivityCode")] public string TaxpayerActivityCode { get; set; } = string.Empty;

    [JsonPropertyName("internalId")] public string InternalId { get; set; } = string.Empty;

    [JsonPropertyName("invoiceLines")] public List<EtaInvoiceLine> InvoiceLines { get; set; } = new();

    [JsonPropertyName("totalSalesAmount")] public decimal TotalSalesAmount { get; set; }

    [JsonPropertyName("totalDiscountAmount")] public decimal TotalDiscountAmount { get; set; }

    [JsonPropertyName("netAmount")] public decimal NetAmount { get; set; }

    [JsonPropertyName("taxTotals")] public List<EtaTaxTotal> TaxTotals { get; set; } = new();

    /// <summary>مراجع المستندات المرتبطة — الإشعار الدائن بيشير لـUUID الفاتورة الأصلية.</summary>
    [JsonPropertyName("references")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? References { get; set; }

    [JsonPropertyName("totalAmount")] public decimal TotalAmount { get; set; }

    /// <summary>التوقيعات: توقيع المُصدر (I) إجباري. بتتحط بعد التوقيع، ومابتتحسبش في النسخة القانونية.</summary>
    [JsonPropertyName("signatures")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EtaSignature>? Signatures { get; set; }
}

/// <summary>المُصدر أو المستلم (نفس الشكل في المواصفة).</summary>
public sealed class EtaTaxpayer
{
    /// <summary>B شركة داخل مصر، P شخص طبيعي، F أجنبي.</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "B";

    /// <summary>رقم التسجيل الضريبي للشركة، أو الرقم القومي للشخص. اختياري للشخص تحت حد معيّن.</summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("address")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EtaAddress? Address { get; set; }
}

public sealed class EtaAddress
{
    /// <summary>كود الفرع المسجّل عند الضريبة — إجباري للمُصدر من نوع B.</summary>
    [JsonPropertyName("branchId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BranchId { get; set; }

    [JsonPropertyName("country")] public string Country { get; set; } = "EG";

    [JsonPropertyName("governate")] public string Governate { get; set; } = string.Empty;

    [JsonPropertyName("regionCity")] public string RegionCity { get; set; } = string.Empty;

    [JsonPropertyName("street")] public string Street { get; set; } = string.Empty;

    [JsonPropertyName("buildingNumber")] public string BuildingNumber { get; set; } = string.Empty;

    [JsonPropertyName("postalCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PostalCode { get; set; }

    [JsonPropertyName("floor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Floor { get; set; }

    [JsonPropertyName("room")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Room { get; set; }

    [JsonPropertyName("landmark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Landmark { get; set; }

    [JsonPropertyName("additionalInformation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AdditionalInformation { get; set; }
}

public sealed class EtaInvoiceLine
{
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;

    /// <summary>GS1 أو EGS.</summary>
    [JsonPropertyName("itemType")] public string ItemType { get; set; } = "EGS";

    [JsonPropertyName("itemCode")] public string ItemCode { get; set; } = string.Empty;

    [JsonPropertyName("unitType")] public string UnitType { get; set; } = "EA";

    [JsonPropertyName("quantity")] public decimal Quantity { get; set; }

    [JsonPropertyName("unitValue")] public EtaUnitValue UnitValue { get; set; } = new();

    /// <summary>إجمالي السطر قبل الخصم = الكمية × سعر الوحدة.</summary>
    [JsonPropertyName("salesTotal")] public decimal SalesTotal { get; set; }

    /// <summary>إجمالي السطر بعد الخصم والضرائب.</summary>
    [JsonPropertyName("total")] public decimal Total { get; set; }

    [JsonPropertyName("netTotal")] public decimal NetTotal { get; set; }

    [JsonPropertyName("discount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EtaDiscount? Discount { get; set; }

    [JsonPropertyName("taxableItems")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EtaTaxableItem>? TaxableItems { get; set; }

    /// <summary>كود الصنف الداخلي في البرنامج (اختياري عند ETA) — بيسهّل الرجوع للصنف.</summary>
    [JsonPropertyName("internalCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InternalCode { get; set; }
}

public sealed class EtaUnitValue
{
    [JsonPropertyName("currencySold")] public string CurrencySold { get; set; } = "EGP";

    /// <summary>سعر الوحدة بالجنيه — ٥ أرقام عشرية كحد أقصى.</summary>
    [JsonPropertyName("amountEGP")] public decimal AmountEgp { get; set; }

    /// <summary>
    /// سعر الوحدة بالعملة اللي اتباعت بيها. إجباري لما <c>currencySold</c> مش EGP،
    /// وممنوع يكون له قيمة لو العملة جنيه — الاتنين شرط في المواصفة.
    /// </summary>
    [JsonPropertyName("amountSold")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? AmountSold { get; set; }

    /// <summary>سعر الصرف اللي اتحوّل بيه للجنيه — إجباري لما العملة مش جنيه، وممنوع غير كده.</summary>
    [JsonPropertyName("currencyExchangeRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CurrencyExchangeRate { get; set; }
}

public sealed class EtaDiscount
{
    /// <summary>نسبة الخصم من ٠ إلى ١٠٠ (اختياري).</summary>
    [JsonPropertyName("rate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Rate { get; set; }

    [JsonPropertyName("amount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Amount { get; set; }
}

public sealed class EtaTaxableItem
{
    /// <summary>T1 ضريبة قيمة مضافة، T4 خصم وإضافة… من جدول أنواع الضريبة عند ETA.</summary>
    [JsonPropertyName("taxType")] public string TaxType { get; set; } = "T1";

    /// <summary>النوع الفرعي: V009 سلع عامة، V003 معفاة، V004 غير خاضعة.</summary>
    [JsonPropertyName("subType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SubType { get; set; }

    [JsonPropertyName("rate")] public decimal Rate { get; set; }

    [JsonPropertyName("amount")] public decimal Amount { get; set; }
}

public sealed class EtaTaxTotal
{
    [JsonPropertyName("taxType")] public string TaxType { get; set; } = "T1";

    [JsonPropertyName("amount")] public decimal Amount { get; set; }
}

public sealed class EtaSignature
{
    /// <summary>I توقيع المُصدر، S توقيع مزود الخدمة.</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "I";

    /// <summary>توقيع CAdES-BES بترميز Base64 على النسخة القانونية من المستند.</summary>
    [JsonPropertyName("value")] public string Value { get; set; } = string.Empty;
}

/// <summary>غلاف الإرسال: {"documents":[...]} — نفس الشكل اللي POST /api/v1.0/documentsubmissions/ بيستقبله.</summary>
public sealed class EtaSubmissionEnvelope
{
    [JsonPropertyName("documents")] public List<EtaInvoiceDocument> Documents { get; set; } = new();
}

/// <summary>إعدادات التسلسل: أسماء الكامِل كيس زي المواصفة، وبدون null، والعربي زي ما هو مش \uXXXX.</summary>
public static class EtaJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    public static readonly JsonSerializerOptions Indented = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    /// <summary>رقم عشري بصيغة ETA: بلا فاصلة آلاف، وبحد أقصى ٥ أرقام عشرية.</summary>
    public static string Number(decimal value) =>
        Math.Round(value, 5, MidpointRounding.AwayFromZero).ToString("0.#####", CultureInfo.InvariantCulture);

    /// <summary>تاريخ ووقت UTC بصيغة ETA (yyyy-MM-ddTHH:mm:ssZ).</summary>
    public static string Stamp(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>سلسلة المستند (بدون التوقيع) كنص JSON.</summary>
    public static string Serialize(EtaInvoiceDocument document, bool indented = false) =>
        JsonSerializer.Serialize(document, indented ? Indented : Options);
}
