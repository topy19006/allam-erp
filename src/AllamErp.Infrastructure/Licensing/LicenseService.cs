using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// الترخيص: مظروف موقّع (ECDSA P-256 أو RSA للوحة القديمة) بيتحقق منه التطبيق أوفلاين،
/// مربوط ببصمة الجهاز. مصدره واحد من تلاتة:
///   • ملف .lic (زي الأول)
///   • كود تفعيل مكتوب (زي الأول)
///   • سيريال سحابي (جديد): السيرفر بيوقّع نفس نوع المظروف، والبرنامج بيخزنه كـ"cloud:"
///     وبيعيد الفحص كل شوية. مهلة الأوفلاين من السيرفر، والقراءة فقط لما السيرفر يقول
///     «ملغي» أو المهلة تخلص — والبيانات بتفضل كاملة والتصدير شغال.
/// </summary>
public sealed class LicenseService : ILicenseService
{
    /// <summary>علامة «آخر لحظة شوهد فيها الترخيص» في AppSettings — أساس كشف رجوع ساعة الجهاز.</summary>
    public const string LastSeenKey = "license.lastSeenUtc";

    /// <summary>
    /// السيريال اللي الجهاز اتفعّل بيه — بيتحفظ في القاعدة **كمعلومة** مش كترخيص، عشان
    /// جهاز جديد يستعيد النسخة يلاقيه متعبّي في شاشة التفعيل ويدوس زرار واحد.
    /// التفعيل نفسه لسه بيتم بالسيرفر (مكان الجهاز + الحالة).
    /// </summary>
    public const string SerialKey = "license.serial";

    /// <summary>بادئة السجل اللي جاي من السيرفر — بتفرّقه عن الملف والكود الأوفلاين.</summary>
    public const string CloudPrefix = "cloud:";

    /// <summary>
    /// أقصى رجوع مسموح للساعة: يوم واحد. الساعة بترجع لورا لأسباب شرعية كتير (سفر، تصحيح
    /// توقيت، تغيير منطقة زمنية)، فاليوم بيمنع الإنذارات الكاذبة. أكتر من كده مش صدفة.
    /// </summary>
    public static readonly TimeSpan ClockRollbackTolerance = TimeSpan.FromDays(1);

    /// <summary>بعد ما السيرفر يقول «موقوف»: كام يوم سماح قبل المنع (مشكلة دفع غالبًا).</summary>
    public static readonly TimeSpan SuspensionGrace = TimeSpan.FromDays(3);

    /// <summary>
    /// سبب القفل اللي بيتشال لوحده لما الساعة ترجع طبيعية: رجوع الساعة مش تلاعب دايم،
    /// سفر أو بطارية ساعة أو تصحيح توقيت بيحصلوا لناس شغالة. القفل بيفضل شغال طول ما
    /// الساعة لورا، وبيفك لوحده أول ما تتظبط. التلاعب في الملفات أو العدّاد مش بيتمسح.
    /// </summary>
    private const string ClockRollbackReason = "ساعة الجهاز رجعت لورا";

    /// <summary>العلامة بتتحدث كل ٦ ساعات بس — مش كل قراءة، عشان مايبقاش كل فتح شاشة كتابة.</summary>
    private static readonly TimeSpan MarkerRefresh = TimeSpan.FromHours(6);

    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly ICloudLicenseClient _cloud;
    private readonly LicenseWriteGate _gate;
    private LicenseInfo? _cached;
    private string? _clockReason;
    private string? _expiryReason;
    private string? _cloudReason;
    private string? _tamperReason;
    private LicenseActivationRecord? _record;
    private long? _lastTicks;
    private readonly LicenseRecordStore _store;
    private readonly Microsoft.Extensions.Logging.ILogger<LicenseService>? _logger;

    /// <summary>الاختبارات وأدوات المفاتيح بيدّوا مفتاحهم بدل المفتاح المدمج.</summary>
    public Func<string> PublicKeyProvider { get; set; } = () => LicenseKeys.ResolvePublicKeyPem();

    /// <summary>
    /// مفاتيح إضافية موثوقة (مفتاح سيرفر التراخيص). التحقق بيقبل أي مظروف أو كود موقّع
    /// بأي مفتاح من القائمة، وبيرفض اللي مش موقّع بواحد منهم.
    /// </summary>
    public Func<IReadOnlyList<string>> ExtraPublicKeysProvider { get; set; }
        = () => new[] { LicenseKeys.ServerPublicKeyPem };

    /// <summary>المفتاح الأساسي + المفاتيح الإضافية، من غير تكرار.</summary>
    private IReadOnlyList<string> TrustedKeys()
        => LicenseKeys.BuildTrustList([PublicKeyProvider(), .. ExtraPublicKeysProvider()]);

    /// <summary>للاختبارات والأدوات: بدون سيرفر (كل حاجة أوفلاين زي الأول).</summary>
    public LicenseService(AppDbContext db, IClock clock)
        : this(db, clock, new NoCloudLicenseClient(), new LicenseWriteGate(), TemporaryStore())
    {
    }

    public LicenseService(AppDbContext db, IClock clock, ICloudLicenseClient cloud, LicenseWriteGate gate)
        : this(db, clock, cloud, gate, TemporaryStore())
    {
    }

    public LicenseService(AppDbContext db, IClock clock, ICloudLicenseClient cloud, LicenseWriteGate gate,
        LicenseRecordStore store, Microsoft.Extensions.Logging.ILogger<LicenseService>? logger = null)
    {
        _db = db;
        _clock = clock;
        _cloud = cloud;
        _gate = gate;
        _store = store;
        _logger = logger;
        MachineId = MachineFingerprint.Stable();
    }

    private static LicenseRecordStore TemporaryStore() =>
        new(System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                "allam-erp-license-" + Guid.NewGuid().ToString("N") + ".dat"),
            new AesGcmLicenseRecordProtector(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));

    public string MachineId { get; }

    /// <summary>كل بصمات الجهاز المقبولة (الحالية والبدائل) — الترخيص بيتقبل بأي واحدة منها.</summary>
    public IReadOnlyList<string> MachineCandidates()
        => MachineFingerprint.Candidates().Append(MachineId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public bool IsReadOnly => ReadOnlyReason is not null;

    public CloudLicenseSummary? CloudSummary =>
        _record is { Serial.Length: > 0 } record
            ? new CloudLicenseSummary(record.Serial, record.Status, record.AnchorUtc,
                record.GraceDays, record.Plan, record.CustomerName, record.MaxDevices)
            : null;

    /// <summary>سبب القراءة فقط بالعربي، أو null لو الترخيص شغال. الشاشات بتعرضه للمستخدم.</summary>
    /// <summary>تنبيه «الترخيص ينتهي بعد كام يوم» (٧ أيام قبل الانتهاء)، أو null.</summary>
    public string? ExpiryWarning { get; private set; }

    /// <summary>أيام التجربة الباقية، أو null لو الترخيص مفعّل أو التجربة خلصت.</summary>
    public int? TrialDaysLeft { get; private set; }

    /// <summary>حالة التجربة بالعربي للعرض، أو null لو الترخيص مفعّل.</summary>
    public string? TrialNotice { get; private set; }

    private string? _trialReason;

    public string? ReadOnlyReason
    {
        get
        {
            if (_clockReason is not null) return _clockReason;
            if (_tamperReason is not null) return _tamperReason;
            if (_trialReason is not null) return _trialReason;
            if (_cloudReason is not null) return _cloudReason;
            return _expiryReason;
        }
    }

    private static string AppVersion => UpdateService.CurrentVersion;

    public async Task<Result<LicenseInfo>> ValidateFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
            return Result.Failure<LicenseInfo>(new Error("license.missing", "ملف الترخيص غير موجود"));

        string json;
        try
        {
            json = await File.ReadAllTextAsync(filePath, cancellationToken);
        }
        catch (Exception)
        {
            return Result.Failure<LicenseInfo>(new Error("license.format", "ملف الترخيص غير صالح"));
        }

        return VerifyEnvelope(json, TrustedKeys(), MachineId);
    }

    /// <summary>
    /// فحص مظروف ترخيص (نفس المسار اللي التطبيق بيستخدمه) — المفتاح العام ورقم الجهاز بيتحددوا من برّه،
    /// عشان الاختبارات وأداة المفاتيح يقدروا يتحققوا من مفتاح مولّد بمفتاحهم.
    /// </summary>
    public static Result<LicenseInfo> VerifyEnvelope(string envelopeJson, string publicKeyPem, string machineId)
        => VerifyEnvelope(envelopeJson, new[] { publicKeyPem }, machineId);

    /// <summary>
    /// نفس الفحص بمفاتيح متعددة: بينجح لو أي مفتاح في القائمة صدّق التوقيع.
    /// ده اللي بيخلي مفتاح اللوحة القديم ومفتاح السيرفر الجديد يشتغلوا مع بعض.
    /// </summary>
    public static Result<LicenseInfo> VerifyEnvelope(string envelopeJson, IReadOnlyList<string> publicKeyPems, string machineId)
        => VerifyEnvelopeForMachines(envelopeJson, publicKeyPems, new[] { machineId });

    /// <summary>
    /// نفس الفحص لكن بمجموعة بصمات مقبولة: البصمة الحالية + بدائلها (٣ من ٤، والقديمة).
    /// ده اللي بيخلي تغيير كارت شبكة أو اسم جهاز أو تحديث ويندوز ما يكسرش ترخيص عميل شرعي.
    /// </summary>
    public static Result<LicenseInfo> VerifyEnvelopeForMachines(string envelopeJson,
        IReadOnlyList<string> publicKeyPems, IReadOnlyList<string> machineIds)
    {
        LicenseEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<LicenseEnvelope>(envelopeJson);
        }
        catch (Exception)
        {
            return Result.Failure<LicenseInfo>(new Error("license.format", "ملف الترخيص غير صالح"));
        }

        if (envelope is null || string.IsNullOrWhiteSpace(envelope.Payload) || string.IsNullOrWhiteSpace(envelope.Signature))
            return Result.Failure<LicenseInfo>(new Error("license.format", "ملف الترخيص غير صالح"));

        byte[] payloadBytes, signatureBytes;
        try
        {
            payloadBytes = Convert.FromBase64String(envelope.Payload);
            signatureBytes = Convert.FromBase64String(envelope.Signature);
        }
        catch (FormatException)
        {
            return Result.Failure<LicenseInfo>(new Error("license.format", "ملف الترخيص غير صالح"));
        }

        if (!SignatureValid(payloadBytes, signatureBytes, publicKeyPems))
            return Result.Failure<LicenseInfo>(new Error("license.signature", "توقيع الترخيص غير صحيح"));

        LicensePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<LicensePayload>(payloadBytes);
        }
        catch (JsonException)
        {
            return Result.Failure<LicenseInfo>(new Error("license.format", "بيانات الترخيص غير صالحة"));
        }

        if (payload is null)
            return Result.Failure<LicenseInfo>(new Error("license.format", "بيانات الترخيص غير صالحة"));

        var machineMatches = machineIds.Any(id =>
            !string.IsNullOrWhiteSpace(id) && string.Equals(payload.MachineId, id, StringComparison.OrdinalIgnoreCase));
        if (!machineMatches)
            return Result.Failure<LicenseInfo>(new Error("license.machine", "الترخيص مخصص لجهاز آخر"));

        var info = new LicenseInfo(payload.LicenseKey, payload.CustomerName, payload.MachineId,
            payload.IssuedAt, payload.ExpiresAt, payload.Features);

        return Result.Success(info);
    }

    /// <summary>
    /// التحقق من توقيع المظروف. المفتاح المدمج في البرنامج ECDSA P-256 (زي أكواد التفعيل)،
    /// ومسار RSA فاضل عشان اللوحة القديمة اللي كانت بتوقّع بـRSA-2048. من غير المحاولتين
    /// دول، أي ملف ترخيص متوقّع بالمفتاح المدمج كان بيترفض بـ«توقيع غير صحيح».
    /// </summary>
    private static bool SignatureValid(byte[] payload, byte[] signature, IReadOnlyList<string> publicKeyPems)
    {
        foreach (var publicKeyPem in publicKeyPems)
        {
            if (string.IsNullOrWhiteSpace(publicKeyPem)) continue;
            if (SignatureValid(payload, signature, publicKeyPem)) return true;
        }

        return false;
    }

    private static bool SignatureValid(byte[] payload, byte[] signature, string publicKeyPem)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(publicKeyPem);
            if (ecdsa.VerifyData(payload, signature, HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return true;
            if (ecdsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                return true;
        }
        catch (Exception)
        {
            // مفتاح مش EC — بنجرب RSA تحت
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicKeyPem);
            return rsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task<Result<LicenseInfo>> ActivateAsync(string code, CancellationToken cancellationToken = default)
    {
        var verified = LicenseCode.Verify(code, MachineFingerprint.Candidates(), _clock.UtcNow, TrustedKeys());
        if (verified.IsFailure) return Result.Failure<LicenseInfo>(verified.Error);

        var decoded = verified.Value;
        var key = LicenseCode.Normalize(code);
        var info = new LicenseInfo(key, null, MachineId, _clock.UtcNow, decoded.ExpiresAt, "core");

        var existing = await _db.Licenses.FirstOrDefaultAsync(l => l.LicenseKey == key, cancellationToken);
        if (existing is null)
        {
            _db.Licenses.Add(new LicenseRecord
            {
                LicenseKey = key,
                MachineId = MachineId,
                IssuedAt = info.IssuedAt,
                ExpiresAt = info.ExpiresAt,
                Features = info.Features,
                Status = "active",
                SignedPayload = "code:" + key
            });
        }
        else
        {
            existing.ExpiresAt = info.ExpiresAt;
            existing.Status = "active";
            existing.SignedPayload = "code:" + key;
        }

        await _db.SaveChangesAsync(cancellationToken);
        _cached = info;
        _expiryReason = null;
        _trialReason = null;
        TrialDaysLeft = null;
        TrialNotice = null;
        UpdateExpiryWarning(info.ExpiresAt);
        await MarkTrialConsumedAsync(cancellationToken);
        return Result.Success(info);
    }

    /// <summary>
    /// تفعيل بسيريال سحابي. الترتيب مقصود: بنسأل السيرفر، وبناخد المظروف اللي رجع ونتحقق
    /// منه **أوفلاين** بنفس المفتاح المدمج قبل ما نخزنه — يعني رد متلعب فيه في الطريق مابيتقبلش.
    /// </summary>
    public async Task<Result<LicenseInfo>> ActivateSerialAsync(string serial, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serial))
            return Result.Failure<LicenseInfo>(new Error("license.serial.empty", "اكتب السيريال الأول."));

        if (!_cloud.IsConfigured)
            return Result.Failure<LicenseInfo>(new Error("license.cloud.disabled",
                "النسخة دي مش متوصّلة بسيرفر الترخيص، فمش هينفع التفعيل بالسيريال. "
                + "فعّل بكود التفعيل، أو كلّم المالك على واتساب (01012379950)."));

        var activation = await _cloud.ActivateAsync(serial.Trim(), MachineId, AppVersion, cancellationToken);
        if (activation.IsFailure)
        {
            // رسالة الفشل بتحمل السيريال عشان العميل يبعته للمالك من غير ما يدوّر عليه.
            return Result.Failure<LicenseInfo>(new Error(activation.Error.Code,
                activation.Error.Message + " (السيريال: " + serial.Trim() + ")"));
        }

        var value = activation.Value;
        var verified = VerifyEnvelopeForMachines(value.EnvelopeJson, TrustedKeys(), MachineCandidates());
        if (verified.IsFailure)
        {
            return Result.Failure<LicenseInfo>(verified.Error.Code == "license.signature"
                ? new Error("license.cloud.signature",
                    "السيرفر رد بترخيص مش موقّع بمفتاح البرنامج — حدّث البرنامج لآخر إصدار أو كلّم المالك.")
                : verified.Error);
        }

        var info = verified.Value;
        var payload = ReadPayload(value.EnvelopeJson);

        var record = new LicenseActivationRecord
        {
            Serial = string.IsNullOrWhiteSpace(value.Serial) ? info.LicenseKey : value.Serial,
            EnvelopeJson = value.EnvelopeJson,
            Counter = payload?.Counter ?? 0,
            AnchorUtc = SignedServerTime(payload, value.ServerTime),
            OfflineSeconds = 0,
            LastLocalSeenUtc = _clock.UtcNow,
            MachineId = info.MachineId,
            Status = "active",
            StatusAtUtc = value.ServerTime,
            GraceDays = GraceFromPayload(payload, value.GraceDays),
            CustomerName = info.CustomerName,
            Plan = value.Plan,
            MaxDevices = value.MaxDevices
        };

        _store.Save(record);
        await RememberSerialAsync(record.Serial, cancellationToken);
        _record = record;
        _cached = info;
        _expiryReason = null;
        _cloudReason = null;
        _tamperReason = null;
        // التفعيل بينهي التجربة: قبل كده الشاشة كانت بتفضل تقول «نسخة تجريبية — باقي ١٤ يوم»
        // لعميل دافع لحد ما يعيد فتح البرنامج.
        _trialReason = null;
        TrialDaysLeft = null;
        TrialNotice = null;
        _gate.Set(null);
        await MarkTrialConsumedAsync(cancellationToken);
        return Result.Success(info);
    }

    /// <summary>
    /// الفحص الدوري. مابيرميش استثناء ولا بيغيّر حاجة لو النت قطع:
    /// «السيرفر مش موجود» ≠ «السيرفر رفض».
    /// </summary>
    public async Task<Result> RefreshCloudAsync(CancellationToken cancellationToken = default)
    {
        var record = LoadCloudRecord();
        if (record is null)
        {
            // مفيش سيريال على الجهاز — بس لو العلامة موجودة يبقى ملف الترخيص اتمسح أو اتخرّب.
            if (_store.HasActivationMarker() && !_store.Exists)
                return Result.Failure(new Error("license.record.missing",
                    "بيانات الترخيص مش موجودة على الجهاز — أعد التفعيل بالسيريال (محتاج نت مرة واحدة)."));
            return Result.Success();
        }

        if (!_cloud.IsConfigured)
            return Result.Failure(new Error("license.cloud.disabled",
                "النسخة دي مش متوصّلة بسيرفر الترخيص — كلّم المالك على واتساب (01012379950)."));

        var check = await _cloud.CheckAsync(record.Serial, MachineId, AppVersion, cancellationToken);
        if (check.IsFailure)
        {
            // رفض صريح من السيرفر (الجهاز اتفكّ ربطه أو السيريال اتمسح) ≠ النت مقطوع.
            // ده قرار نهائي، فبيقفل الكتابة فورًا — الرجوع لمهلة الأوفلاين كان بيدي
            // جهاز مفكوك ربطه لحد ١٠ أيام شغل كامل.
            if (IsDefinitiveRejection(check.Error.Code))
            {
                record.Status = check.Error.Code == "license.device_deactivated" ? "unbound" : "revoked";
                record.StatusAtUtc = _clock.UtcNow;
                _store.Save(record);
                _record = record;
                await GetStoredLicenseAsync(cancellationToken);
                return Result.Failure(new Error(check.Error.Code, check.Error.Message));
            }

            // فشل شبكة أو رد مؤقت: الحالة المحلية زي ما هي، بس بنعيد حساب المهلة
            // عشان البرنامج اللي فاتح من غير نت يقفل لوحده لما المهلة تخلص.
            await GetStoredLicenseAsync(cancellationToken);
            return Result.Failure(check.Error);
        }

        var value = check.Value;
        if (value.Status == CloudLicenseStatus.Active)
        {
            if (string.IsNullOrWhiteSpace(value.EnvelopeJson))
                return Result.Failure(new Error("license.cloud.empty", "سيرفر الترخيص رد رد ناقص — جرّب «فحص السيريال» تاني بعد شوية. "
                    + "لو فضلت المشكلة كلّم المالك على واتساب (01012379950)."));

            var verified = VerifyEnvelopeForMachines(value.EnvelopeJson, TrustedKeys(), MachineCandidates());
            if (verified.IsFailure) return Result.Failure(verified.Error);

            var payload = ReadPayload(value.EnvelopeJson);
            var counter = payload?.Counter ?? 0;

            // منع replay: أي رد رقمه مش أكبر من آخر رقم مقبول بيترفض، والحالة بتتعلّم كتلاعب.
            if (counter <= record.Counter)
            {
                record.Tampered = true;
                record.TamperReason = "رد سيرفر مكرر أو قديم (عدّاد مش متزايد)";
                _store.Save(record);
                _record = record;
                await GetStoredLicenseAsync(cancellationToken);
                return Result.Failure(new Error("license.replay",
                    "رد السيرفر مرفوض — الترخيص محتاج إعادة تفعيل. افتح «الترخيص والتفعيل» واضغط «تفعيل» بالسيريال، "
                    + "ولو ماظبطش كلّم المالك على واتساب (01012379950)."));
            }

            record.EnvelopeJson = value.EnvelopeJson;
            record.Counter = counter;
            record.AnchorUtc = SignedServerTime(payload, value.ServerTime);
            record.OfflineSeconds = 0;
            record.LastLocalSeenUtc = _clock.UtcNow;
            record.Status = "active";
            record.StatusAtUtc = value.ServerTime;
            record.GraceDays = GraceFromPayload(payload, value.GraceDays);
            record.CustomerName = verified.Value.CustomerName ?? record.CustomerName;
            record.Plan = value.Plan ?? record.Plan;
            record.MaxDevices = value.MaxDevices ?? record.MaxDevices;
            record.Tampered = false;
            record.TamperReason = null;
        }
        else
        {
            record.Status = StatusName(value.Status);
            record.StatusAtUtc = value.ServerTime;
            record.AnchorUtc = value.ServerTime;
            record.LastLocalSeenUtc = _clock.UtcNow;
            if (value.GraceDays > 0) record.GraceDays = Math.Min(value.GraceDays, 90);
        }

        _store.Save(record);
        _record = record;

        await GetStoredLicenseAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ImportAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var validation = await ValidateFileAsync(filePath, cancellationToken);
        if (validation.IsFailure) return Result.Failure(validation.Error);

        var info = validation.Value;
        var envelope = await File.ReadAllTextAsync(filePath, cancellationToken);
        var existing = await _db.Licenses.FirstOrDefaultAsync(l => l.LicenseKey == info.LicenseKey, cancellationToken);
        if (existing is null)
        {
            _db.Licenses.Add(new LicenseRecord
            {
                LicenseKey = info.LicenseKey,
                CustomerName = info.CustomerName,
                MachineId = info.MachineId,
                IssuedAt = info.IssuedAt,
                ExpiresAt = info.ExpiresAt,
                Features = info.Features,
                Status = "active",
                SignedPayload = "file:" + envelope
            });
        }
        else
        {
            existing.IssuedAt = info.IssuedAt;
            existing.ExpiresAt = info.ExpiresAt;
            existing.Features = info.Features;
            existing.Status = "active";
            existing.SignedPayload = "file:" + envelope;
        }

        await _db.SaveChangesAsync(cancellationToken);
        _cached = info;
        _expiryReason = null;
        await MarkTrialConsumedAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<LicenseInfo?> GetStoredLicenseAsync(CancellationToken cancellationToken = default)
    {
        // فحص الساعة قبل أي حاجة: رجوع التاريخ بيمس أي ترخيص.
        await CheckClockAsync(cancellationToken);

        // علامة الجهاز اللي القاعدة اتولدت عليه (بتتكتب مرة واحدة، أول تشغيل).
        await EnsureDatabaseMachineAsync(cancellationToken);

        var record = LoadCloudRecord();
        if (_tamperReason is not null)
        {
            _cached = null;
            _expiryReason = null;
            _cloudReason = _tamperReason;
            _gate.Set(_tamperReason);
            return null;
        }

        if (record is not null)
        {
            var verified = VerifyEnvelopeForMachines(record.EnvelopeJson, TrustedKeys(), MachineCandidates());
            if (verified.IsFailure)
            {
                // السجل مشفّر ومتحقق منه؛ لو التوقيع نفسه مش سليم يبقى حد عبث بالحالة أو بالمفتاح.
                _cached = null;
                _expiryReason = null;
                _tamperReason = "بيانات الترخيص المحفوظة على الجهاز اتغيّرت";
                _cloudReason = "بيانات الترخيص المحفوظة على الجهاز مش سليمة — افتح «الترخيص والتفعيل» وأعد التفعيل بالسيريال. "
                + "البيانات كلها موجودة ومفيش حاجة اتلغي منها.";
                _gate.Set(_cloudReason);
                return null;
            }

            var info = verified.Value;
            _cached = info;

            // الوقت الفعّال = وقت السيرفر + الوقت اللي عدّى أوفلاين (محدود بالمهلة).
            var effectiveNow = ConsumeOffline(record, out var tamperedNow);
            if (tamperedNow) record.Tampered = true;

            _expiryReason = null;
            ComputeCloudState(record, effectiveNow);
            // التحذير قبل الانتهاء بـ٧ أيام: كان بيتحسب للترخيص الأوفلاين بس، فالسيريال السحابي
            // كان بينتهي من غير أي تنبيه مسبق للعميل.
            UpdateExpiryWarning(info.ExpiresAt);
            PersistRecordIfChanged(record);
            return info;
        }

        // مفيش سيريال: مسار الترخيص الأوفلاين زي الأول بالظبط.
        var records = await _db.Licenses.AsNoTracking().ToListAsync(cancellationToken);
        var dbRecord = records
            .OrderByDescending(r => IsCloudRecord(r) ? 1 : 0)
            .ThenByDescending(r => r.ExpiresAt)
            .FirstOrDefault();

        if (dbRecord is null)
        {
            _cached = null;
            _expiryReason = null;
            _expiryReason = null;

            // الجهاز اتفعّل قبل كده والملف اتمسح: مش نسخة تجريبية جديدة — الكتابة مقفولة لحد إعادة التفعيل.
            if (_store.HasActivationMarker())
            {
                _cloudReason = "بيانات الترخيص مش موجودة على الجهاز — افتح «الترخيص والتفعيل» وأعد التفعيل بالسيريال. "
                               + "مسح ملف الترخيص مش بيرجّع نسخة تجريبية جديدة.";
                _gate.Set(_cloudReason);
                return null;
            }

            // قاعدة البيانات دي اتولدت على جهاز تاني: نسخ القاعدة (أو مجلد البرنامج) مش
            // بيرجّع نسخة تجريبية جديدة — لازم إعادة تفعيل على الجهاز الجديد.
            if (await DatabaseBelongsToAnotherMachineAsync(cancellationToken))
            {
                _cloudReason = "قاعدة البيانات دي شغالة على جهاز تاني — البرنامج في وضع القراءة فقط. "
                               + "فعّل البرنامج على الجهاز ده بالسيريال من شاشة «الترخيص والتفعيل».";
                _gate.Set(_cloudReason);
                return null;
            }

            await ApplyTrialStateAsync(cancellationToken);
            _gate.Set(_trialReason);
            return null;
        }

        if (StoredSignatureProblemForMachines(dbRecord, _clock.UtcNow, TrustedKeys(), MachineCandidates()) is { } signatureProblem)
        {
            // صف ترخيص موجود وتوقيعه مش سليم (حمولة فاضية أو متعدّلة أو كود اتصدر لجهاز تاني)
            // معناه تلاعب، مش «مفيش ترخيص»: قبل كده كان بيرجع null وبيسيب بوابة الكتابة مفتوحة،
            // فأي حد يعدّل صف الترخيص في القاعدة كان بياخد كتابة كاملة من غير ترخيص ساري.
            _cached = null;
            _expiryReason = null;
            _cloudReason = "بيانات الترخيص المخزّنة مش سليمة (" + signatureProblem + ") — "
                + "البرنامج في وضع القراءة فقط والبيانات كلها موجودة. افتح «الترخيص والتفعيل» وأعد التفعيل.";
            _gate.Set(_cloudReason);
            return null;
        }

        // تاريخ الانتهاء الحقيقي هو اللي جوه الموقّع (الكود أو المظروف)، مش العمود في القاعدة:
        // العمود ده ملف SQLite عادي، وأي حد يفتحه ويغيّر التاريخ كان بياخد ترخيص مفتوح.
        var effectiveExpiry = SignedExpiryOf(dbRecord) ?? dbRecord.ExpiresAt;
        _cached = new LicenseInfo(dbRecord.LicenseKey, dbRecord.CustomerName, dbRecord.MachineId, dbRecord.IssuedAt,
            effectiveExpiry, dbRecord.Features);

        _expiryReason = _cached.IsExpired(_clock.UtcNow)
            ? "الترخيص منتهي — البرنامج في وضع القراءة فقط. جدّد بكود جديد من الإعدادات ← الترخيص."
            : null;

        _cloudReason = null;
        _trialReason = null;
        TrialDaysLeft = null;
        TrialNotice = null;
        UpdateExpiryWarning(_cached.ExpiresAt);

        // قرار محمد: الترخيص المنتهي = قراءة وطباعة شغالين والكتابة تتقفل زي السيريال السحابي.
        _gate.Set(_expiryReason);
        return _cached;
    }

    /// <summary>
    /// الوقت الفعّال: مرجع السيرفر + الوقت اللي عدّى أوفلاين، ومحدود بمهلة الأوفلاين.
    ///
    /// - رجوع الساعة (أكتر من يوم لورا) = تلاعب، والبرنامج بيمنع الكتابة.
    /// - تقديم الساعة بيستهلك من المهلة (مش من مدة الاشتراك)، فاللي بيحاول يمدّد
    ///   بيسرق من نفسه، ومجموع الوقت الزيادة اللي ممكن ياخده = صفر.
    /// - جوه نفس التشغيل بنقيس بالعداد المونوتونيك (TickCount64) كمان، فساعة متجمّدة
    ///   والبرنامج شغال مش بتوقف العد.
    /// </summary>
    private DateTime ConsumeOffline(LicenseActivationRecord record, out bool tampered)
    {
        tampered = false;
        var localNow = _clock.UtcNow;
        var grace = Math.Max(1, record.GraceDays) * 86400.0;
        var consumed = record.OfflineSeconds;

        if (record.LastLocalSeenUtc is { } lastSeen)
        {
            var wall = localNow - lastSeen;
            if (wall < -ClockRollbackTolerance)
            {
                tampered = true;
                record.TamperReason = ClockRollbackReason;
            }
            else
            {
                // الساعة رجعت طبيعية: القفل اللي سببه الوحيد رجوع الساعة بيتشال لوحده،
                // عشان العميل مايتعلّقش للأبد ويحتاج دعم عشان يفتح برنامجه.
                // المدة نفسها مش بتتمدّد: تاريخ الانتهاء جوه الموقّع وبيتقارن بالوقت الحقيقي.
                if (record.Tampered && record.TamperReason == ClockRollbackReason)
                {
                    record.Tampered = false;
                    record.TamperReason = null;
                }

                if (wall > TimeSpan.Zero) consumed += wall.TotalSeconds;
            }
        }

        // عدّاد مونوتونيك جوه نفس التشغيل: بيكشف ساعة متجمّدة (الوقت مش بيتقدّم والبرنامج شغال).
        var ticks = Environment.TickCount64;
        if (_lastTicks is { } previousTicks && ticks >= previousTicks)
        {
            var monotonic = (ticks - previousTicks) / 1000.0;
            if (monotonic > 60) consumed = Math.Max(consumed, record.OfflineSeconds + monotonic);
        }

        _lastTicks = ticks;
        record.OfflineSeconds = Math.Min(consumed, grace);
        if (localNow > (record.LastLocalSeenUtc ?? DateTime.MinValue)) record.LastLocalSeenUtc = localNow;

        return record.AnchorUtc.AddSeconds(record.OfflineSeconds);
    }

    /// <summary>
    /// أسباب القراءة فقط للسيريال السحابي + بوابة الكتابة. كل حاجة هنا مشتقة من المظروف
    /// الموقّع (تاريخ الانتهاء والمهلة) أو من عدّاد وقت محفوظ ومشفّر — مفيش boolean
    /// ولا تاريخ نهابة مكتوب على المكشوف يقدر حد يعدّله.
    /// </summary>
    private void ComputeCloudState(LicenseActivationRecord record, DateTime effectiveNow)
    {
        _cloudReason = null;

        if (record.Tampered)
        {
            Block(string.IsNullOrWhiteSpace(record.TamperReason)
                ? "اتكشف تلاعب في الترخيص أو في ساعة الجهاز — البرنامج في وضع القراءة فقط. أعد التفعيل بالسيريال."
                : $"اتكشف تلاعب: {record.TamperReason} — البرنامج في وضع القراءة فقط. أعد التفعيل بالسيريال.");
            return;
        }

        switch (record.Status)
        {
            case "revoked":
                Block("السيريال ملغي — البرنامج في وضع القراءة فقط والبيانات كلها موجودة. "
                      + "كلّم المالك على واتساب (01012379950) لو ده مش مقصود.");
                return;
            case "expired":
                Block("انتهت صلاحية السيريال — البرنامج في وضع القراءة فقط والبيانات كلها موجودة "
                      + "والطباعة والتصدير شغالين. جدّده من المالك على واتساب (01012379950)، "
                      + "وبعدها افتح «الترخيص والتفعيل» واضغط «فحص السيريال».");
                return;
            case "unbound":
                Block("الجهاز ده اتفكّ ربطه من السيريال — البرنامج في وضع القراءة فقط والبيانات كلها موجودة. "
                      + "كلّم المالك على واتساب (01012379950) عشان يربط الجهاز تاني.");
                return;
            case "suspended":
                if (record.StatusAtUtc is { } since && _clock.UtcNow > since + SuspensionGrace)
                {
                    Block("السيريال موقوف — البرنامج في وضع القراءة فقط والبيانات كلها موجودة. "
                          + "كلّم المالك على واتساب (01012379950) لمراجعة الاشتراك.");
                    return;
                }

                _cloudReason = "السيريال موقوف مؤقتًا — البرنامج شغال لحد ما المالك يراجعه. "
                    + "لو ده مش متوقع كلّم المالك على واتساب (01012379950).";
                break;
        }

        // تاريخ الانتهاء من المظروف الموقّع، ومقارنته بالوقت الفعّال مش بساعة الجهاز.
        if (_cached is not null && effectiveNow > _cached.ExpiresAt)
        {
            Block("الترخيص انتهى في " + _cached.ExpiresAt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
                  + " — البرنامج في وضع القراءة فقط. جدّد من المالك واضغط «فحص السيريال».");
            return;
        }

        var grace = Math.Max(1, record.GraceDays);
        if (record.OfflineSeconds >= grace * 86400.0 - 60)
        {
            Block($"البرنامج شغال من غير اتصال بالسيرفر من {(Math.Floor(record.OfflineSeconds / 86400.0)).ToString("N0", CultureInfo.InvariantCulture)} يوم "
                  + $"(المسموح {grace}). وصّل النت وافتح البرنامج مرة واحدة، أو كلّم المالك. "
                  + "البيانات كلها موجودة والتصدير والنسخ الاحتياطي شغالين.");
            return;
        }

        _gate.Set(null);

        void Block(string reason)
        {
            _cloudReason = reason;
            _gate.Set(reason);
        }
    }

    private LicenseActivationRecord? LoadCloudRecord()
    {
        try
        {
            var record = _store.Load();
            if (record is not null && record.Tampered && record.TamperReason is null)
                record.TamperReason = "علامة تلاعب محفوظة";
            return record;
        }
        catch (LicenseRecordTamperedException ex)
        {
            _tamperReason = ex.Message;
            return null;
        }
    }

    private void PersistRecordIfChanged(LicenseActivationRecord record)
    {
        try
        {
            if (record.OfflineSeconds > 60 || record.Tampered || record.TamperReason is not null)
                _store.Save(record);
        }
        catch (Exception)
        {
            // فشل الحفظ مايقفلش البرنامج — الحالة هتتحسب تاني في المرة الجاية.
        }
    }

    /// <summary>
    /// مرجع الوقت اللي المهلة بتتحسب منه: وقت السيرفر اللي **جوّه المظروف الموقّع**،
    /// ومش بناخد حقل الرد غير لو المظروف قديم ومفيهوش الحقل. حقل الرد غير موقّع،
    /// فلو اتغيّر في الطريق كان بيحرّك مرجع الوقت من غير ما يكسر أي توقيع.
    /// </summary>
    private static DateTime SignedServerTime(LicensePayload? payload, DateTime fromResponse)
    {
        if (payload?.ServerTimeUtc is not { } signed) return fromResponse;
        return signed.Kind == DateTimeKind.Utc ? signed : signed.ToUniversalTime();
    }

    /// <summary>
    /// مهلة الأوفلاين الفعّالة: اللي جوه الحمولة الموقّعة هي المرجع الأول ومحدش بيوسّعها،
    /// ولو مش موجودة بناخد رد السيرفر، ولو الاتنين ناقصين بناخد ١٠ أيام (اللي محمد طلبها).
    /// </summary>
    private static int GraceFromPayload(LicensePayload? payload, int fallback)
    {
        var fromPayload = payload?.GraceDays ?? 0;
        var value = fromPayload > 0
            ? fromPayload
            : fallback > 0
                ? fallback
                : DefaultGraceDays;
        return Math.Min(value, MaxGraceDays);
    }

    /// <summary>مدة النسخة التجريبية (١٤ يوم زي المعلن في الإنستولر).</summary>
    public const int TrialDays = 14;

    /// <summary>التنبيه بيبدأ قبل الانتهاء بكام يوم.</summary>
    public const int ExpiryWarningDays = 7;

    /// <summary>مهلة الأوفلاين الافتراضية لو مفيش أي رقم لا في الحمولة ولا في رد السيرفر.</summary>
    public const int DefaultGraceDays = 10;

    /// <summary>أقصى مهلة نقبلها من أي مصدر.</summary>
    public const int MaxGraceDays = 90;

    private LicensePayload? ReadPayload(string envelopeJson)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<LicenseEnvelope>(envelopeJson);
            if (envelope is null || string.IsNullOrWhiteSpace(envelope.Payload)) return null;
            return JsonSerializer.Deserialize<LicensePayload>(Convert.FromBase64String(envelope.Payload));
        }
        catch (Exception ex)
        {
            // المظروف موجود بس مش مقروء: القراءة الآمنة بترجّع null (واللي بيقراها بيعتبرها
            // عدّاد صفر ⇒ إعادة تفعيل)، والاستثناء بيتسجل عشان يتعرف التالف من المتلاعب بيه.
            _logger?.LogWarning(ex, "license.payload_unreadable length={Length}",
                envelopeJson?.Length ?? 0);
            return null;
        }
    }

    public static bool IsCloudRecord(LicenseRecord record) =>
        record.SignedPayload?.StartsWith(CloudPrefix, StringComparison.Ordinal) == true;

    private async Task StoreCloudRecordAsync(LicenseInfo info, string envelopeJson,
        CancellationToken cancellationToken)
    {
        var payload = CloudPrefix + envelopeJson;
        var existing = await _db.Licenses.FirstOrDefaultAsync(l => l.LicenseKey == info.LicenseKey, cancellationToken);
        if (existing is null)
        {
            _db.Licenses.Add(new LicenseRecord
            {
                LicenseKey = info.LicenseKey,
                CustomerName = info.CustomerName,
                MachineId = info.MachineId,
                IssuedAt = info.IssuedAt,
                ExpiresAt = info.ExpiresAt,
                Features = info.Features,
                Status = "active",
                SignedPayload = payload
            });
        }
        else
        {
            existing.CustomerName = info.CustomerName;
            existing.MachineId = info.MachineId;
            existing.IssuedAt = info.IssuedAt;
            existing.ExpiresAt = info.ExpiresAt;
            existing.Features = info.Features;
            existing.Status = "active";
            existing.SignedPayload = payload;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// رفض السيرفر اللي معناه «مش مسموح» مش «مش قادر أرد»: الجهاز اتفكّ ربطه من اللوحة،
    /// أو السيريال نفسه اتمسح. الاتنين لازم يقفلوا الكتابة على طول مش بعد مهلة الأوفلاين.
    /// </summary>
    private static bool IsDefinitiveRejection(string errorCode)
        => errorCode is "license.device_deactivated" or "license.invalid_code";

    private static string StatusName(CloudLicenseStatus status) => status switch
    {
        CloudLicenseStatus.Active => "active",
        CloudLicenseStatus.Revoked => "revoked",
        CloudLicenseStatus.Suspended => "suspended",
        CloudLicenseStatus.Expired => "expired",
        _ => "unknown"
    };

    /// <summary>
    /// كشف رجوع ساعة الجهاز: بنسجّل «آخر لحظة شوهد فيها الترخيص» في القاعدة. الساعة اللي ترجع
    /// أكتر من يوم عن العلامة معناها إن حد بيأخّر التاريخ عشان الترخيص المنتهي يفضل شغال.
    /// الكتابة بتتم بـSQL مباشر عن قصد: بتتخطى فحص الصلاحيات والـChangeTracker، فمش بتقدر
    /// تفشّل عملية حفظ تانية على نفس الكونتكست لو المستخدم مش عنده صلاحية إعدادات.
    /// </summary>
    private async Task CheckClockAsync(CancellationToken cancellationToken)
    {
        try
        {
            var now = _clock.UtcNow;

            // العلامة بقت مشفّرة (ملف جنب سجل الترخيص) بدل صف نصي في AppSettings: الصف النصي
            // أي حد يفتح القاعدة كان بيعدّله ويلغي كشف رجوع الساعة. بنقرا الصف القديم مرة
            // واحدة للترحيل ونمسحه، والفعّال دايمًا الأكبر من الاتنين.
            var legacy = await ReadLegacyLastSeenAsync(cancellationToken);
            var stored = _store.ClockMarker();

            if (legacy is { } old && (stored is null || old > stored))
                _store.SetClockMarker(old);

            if (legacy is not null) await ClearLegacyLastSeenAsync(cancellationToken);

            var lastSeen = new[] { stored, legacy }
                .Where(v => v.HasValue)
                .Select(v => v!.Value)
                .DefaultIfEmpty(DateTime.MinValue)
                .Max();

            if (lastSeen == DateTime.MinValue)
            {
                _store.SetClockMarker(now);
                _clockReason = null;
                return;
            }

            if (now < lastSeen - ClockRollbackTolerance)
            {
                _clockReason = "ساعة الجهاز رجعت لورا بشكل غير متوقع — البرنامج في وضع القراءة فقط. "
                    + "صحّح تاريخ الجهاز (الإعدادات ← الوقت واللغة) وأعد تشغيل البرنامج.";
                return;
            }

            _clockReason = null;
            if (now - lastSeen > MarkerRefresh) _store.SetClockMarker(now);
        }
        catch (Exception)
        {
            // العلامة حماية إضافية مش شرط للعمل — فشل قراءتها أو كتابتها مايقفلش البرنامج.
            _clockReason = null;
        }
    }

    /// <summary>
    /// بعد أي تفعيل ناجح: التجربة بتتعلّم «مستخدمة» في القاعدة وفي علامة الجهاز.
    /// من غير كده، عميل مفعّل يمسح ملف الترخيص وقيمة الريجستري كان بيرجع «تثبيت جديد»
    /// وياخد ١٤ يوم تجربة كاملة على نفس القاعدة.
    /// </summary>
    private async Task MarkTrialConsumedAsync(CancellationToken cancellationToken)
    {
        try
        {
            _store.SetTrialStart(DateTime.MinValue);
        }
        catch (Exception ex)
        {
            Swallow.Note(ex, "license.trial.mark.consumed");
        }

        await TryWriteSettingAsync(TrialStartKey,
            DateTime.MinValue.ToString("O", CultureInfo.InvariantCulture), cancellationToken);
    }

    /// <summary>الصف النصي القديم (قبل الترحيل) — بيتقرا مرة وبيتمسح.</summary>
    private async Task<DateTime?> ReadLegacyLastSeenAsync(CancellationToken cancellationToken)
    {
        var raw = await _db.AppSettings.AsNoTracking()
            .Where(s => s.Key == LastSeenKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(raw)) return null;
        return DateTime.TryParse(raw, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;
    }

    /// <summary>مسح الصف النصي بعد الترحيل — عشان ميبقاش فيه مصدر وقت على المكشوف.</summary>
    private async Task ClearLegacyLastSeenAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [AppSettings] SET [Value] = {string.Empty} WHERE [Key] = {LastSeenKey}",
                cancellationToken);
        }
        catch (Exception ex)
        {
            // فشل المسح مايمنعش الشغل — العلامة المشفّرة هي المرجع على أي حال.
            Swallow.Note(ex, "license.clock.legacy.clear");
        }
    }

    /// <summary>بيحفظ السيريال في القاعدة (لو مش محفوظ) عشان شاشة التفعيل على جهاز تاني تلاقيه.</summary>
    private async Task RememberSerialAsync(string serial, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(serial)) return;
        try
        {
            var updated = await _db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [AppSettings] SET [Value] = {serial} WHERE [Key] = {SerialKey}", cancellationToken);
            if (updated > 0) return;

            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO [AppSettings] ([Key], [Value], [DataType]) VALUES ({SerialKey}, {serial}, {"string"})",
                cancellationToken);
        }
        catch (Exception)
        {
            // السيريال معلومة مساعدة للعرض — فشل حفظه مايفشّلش التفعيل نفسه.
        }
    }

    /// <summary>السيريال المحفوظ في القاعدة (جهاز مستعيد من نسخة) — أو null.</summary>
    public async Task<string?> StoredSerialAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var stored = await _db.AppSettings.AsNoTracking()
                .Where(s => s.Key == SerialKey)
                .Select(s => s.Value)
                .FirstOrDefaultAsync(cancellationToken);
            return string.IsNullOrWhiteSpace(stored) ? null : stored;
        }
        catch (Exception ex)
        {
            // خانة السيريال في شاشة التفعيل بتفضل فاضية — السبب لازم يبان في السجل.
            _logger?.LogWarning(ex, "license.stored_serial_unreadable");
            return null;
        }
    }


    /// <summary>
    /// علامة الجهاز اللي قاعدة البيانات اتولدت عليه. بتتكتب أول تشغيل، وبتستخدم عشان
    /// نسخ القاعدة لجهاز تاني ما يبقاش «تثبيت جديد» وياخد تجربة كاملة على بيانات غيري.
    /// </summary>
    private const string DatabaseMachineKey = "license.databaseMachine";

    private async Task EnsureDatabaseMachineAsync(CancellationToken cancellationToken)
    {
        try
        {
            var existing = await _db.AppSettings.AsNoTracking()
                .Where(s => s.Key == DatabaseMachineKey)
                .Select(s => s.Value)
                .FirstOrDefaultAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(existing))
                await WriteSettingAsync(DatabaseMachineKey, MachineId, cancellationToken);
        }
        catch (Exception)
        {
            // علامة إضافية — فشلها مايقفلش البرنامج.
        }
    }

    private async Task<bool> DatabaseBelongsToAnotherMachineAsync(CancellationToken cancellationToken)
    {
        try
        {
            var owner = await _db.AppSettings.AsNoTracking()
                .Where(s => s.Key == DatabaseMachineKey)
                .Select(s => s.Value)
                .FirstOrDefaultAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(owner)) return false;
            if (string.Equals(owner, MachineId, StringComparison.OrdinalIgnoreCase)) return false;
            return !MachineFingerprint.Candidates().Contains(owner, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>كتابة إعداد من مسار التجربة — فشلها مايقفلش البرنامج.</summary>
    private async Task TryWriteSettingAsync(string key, string value, CancellationToken cancellationToken)
    {
        try
        {
            await WriteSettingAsync(key, value, cancellationToken);
        }
        catch (Exception ex)
        {
            // التجربة حماية إضافية — فشل حفظها مايمنعش التشغيل، بس لازم يبان في اللوج.
            Swallow.Note(ex, "license.trial.start.persist");
        }
    }

    /// <summary>بداية التجربة المحفوظة في القاعدة (مرجع ثاني) — أو null.</summary>
    private async Task<DateTime?> TrialStartFromDatabaseAsync(CancellationToken cancellationToken)
    {
        try
        {
            var raw = await _db.AppSettings.AsNoTracking()
                .Where(s => s.Key == TrialStartKey)
                .Select(s => s.Value)
                .FirstOrDefaultAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
                ? parsed
                : null;
        }
        catch (Exception ex)
        {
            Swallow.Note(ex, "license.trial.start.read");
            return null;
        }
    }

    private async Task WriteSettingAsync(string key, string value, CancellationToken cancellationToken)
    {
        var updated = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [AppSettings] SET [Value] = {value} WHERE [Key] = {key}", cancellationToken);
        if (updated > 0) return;

        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [AppSettings] ([Key], [Value], [DataType]) VALUES ({key}, {value}, {"string"})",
            cancellationToken);
    }

    /// <summary>
    /// تاريخ الانتهاء الموقّع لسجل الترخيص: من كود التفعيل أو من مظروف الملف/السيريال.
    /// بيرجع null لو مفيش حمولة موقّعة مقروءة (وقتها بنرجع لعمود القاعدة).
    /// </summary>
    private DateTime? SignedExpiryOf(LicenseRecord record)
    {
        var payload = record.SignedPayload;
        if (string.IsNullOrWhiteSpace(payload)) return null;

        if (payload.StartsWith("code:", StringComparison.Ordinal))
        {
            var code = payload["code:".Length..];
            // البصمات المقبولة هي بصمات الجهاز اللي شغال دلوقتي بس. قبل كده كان بيضيف
            // record.MachineId (بصمة الجهاز اللي الترخيص اتصدر عليه)، فنسخة القاعدة المنقولة
            // لجهاز تاني كانت بتتحقق بكود جهاز تاني وتشتغل.
            var candidates = MachineFingerprint.Candidates().Distinct().ToList();
            // تاريخ قديم مقصود: إحنا عايزين تاريخ الانتهاء الموقّع نفسه، مش قرار «منتهي ولا لأ».
            var verified = LicenseCode.Verify(code, candidates, DateTime.MinValue, TrustedKeys());
            return verified.IsSuccess ? verified.Value.ExpiresAt : null;
        }

        if (payload.StartsWith("file:", StringComparison.Ordinal))
            return ReadPayload(payload["file:".Length..])?.ExpiresAt;

        if (payload.StartsWith(CloudPrefix, StringComparison.Ordinal))
            return ReadPayload(payload[CloudPrefix.Length..])?.ExpiresAt;

        return null;
    }

    /// <summary>مفتاح بداية التجربة في القاعدة — مرجع ثاني غير ملف التجربة وعلامة الجهاز.</summary>
    private const string TrialStartKey = "license.trialStartUtc";

    /// <summary>
    /// حالة التجربة: ١٤ يوم من أول تشغيل، وبتتخزن في مكانين: الملف المشفّر + علامة الجهاز،
    /// وكمان في القاعدة. السبب: مسح الملف وقيمة الريجستري (HKCU) كان بيرجّع ١٤ يوم جديدة
    /// كل مرة — والبداية بتتحسب من أقدم تاريخ معروف من التلاتة.
    /// </summary>
    private async Task ApplyTrialStateAsync(CancellationToken cancellationToken)
    {
        var storedStart = _store.TrialStartUtc();
        var databaseStart = await TrialStartFromDatabaseAsync(cancellationToken);

        DateTime start;
        if (storedStart is null && databaseStart is null)
        {
            start = _clock.UtcNow;
            _store.SetTrialStart(start);
            await TryWriteSettingAsync(TrialStartKey, start.ToString("O", CultureInfo.InvariantCulture),
                cancellationToken);
        }
        else
        {
            // أقدم بداية معروفة هي المرجع: المسح مش بيرجّع التجربة من الأول.
            start = new[] { storedStart, databaseStart }.Where(v => v.HasValue).Select(v => v!.Value).Min();
            if (storedStart != start) _store.SetTrialStart(start);
            if (databaseStart != start)
                await TryWriteSettingAsync(TrialStartKey, start.ToString("O", CultureInfo.InvariantCulture),
                    cancellationToken);
        }

        // بداية في المستقبل = محاولة تمديد: لو اتقبلت زي ما هي، العدّاد يفضل عند ١٤ يوم
        // لحد ما الساعة توصل للتاريخ ده. بنقصّها على «دلوقتي» بدل ما نصدّقها.
        if (start > _clock.UtcNow) start = _clock.UtcNow;

        var elapsed = (_clock.UtcNow - start).TotalDays;
        var left = TrialDays - (int)Math.Floor(Math.Max(0, elapsed));

        if (left <= 0)
        {
            TrialDaysLeft = 0;
            TrialNotice = "التجربة خلصت";
            _trialReason = $"انتهت مدة التجربة ({TrialDays} يوم) — البرنامج في وضع القراءة فقط والبيانات كلها موجودة. " +
                           "فعّل البرنامج بسيريال من شاشة «الترخيص والتفعيل»، " +
                           "أو كلّم المالك على واتساب (01012379950).";
            return;
        }

        TrialDaysLeft = left;
        TrialNotice = $"نسخة تجريبية — باقي {left} يوم";
        _trialReason = null;
    }

    private void UpdateExpiryWarning(DateTime expiresAt)
    {
        var days = (expiresAt - _clock.UtcNow).TotalDays;
        ExpiryWarning = days is > 0 and <= ExpiryWarningDays
            ? $"الترخيص ينتهي بعد {Math.Max(1, (int)Math.Floor(days))} يوم ({expiresAt:dd/MM/yyyy}) — جدّد بكود جديد"
            : null;
    }

    /// <summary>سبب رفض الترخيص المخزّن، أو null لو التوقيع سليم.</summary>
    public static string? StoredSignatureProblem(LicenseRecord record, DateTime now)
        => StoredSignatureProblem(record, now, LicenseKeys.TrustedPublicKeys());

    public static string? StoredSignatureProblem(LicenseRecord record, DateTime now, string publicKeyPem)
        => StoredSignatureProblem(record, now, new[] { publicKeyPem });

    /// <summary>نفس الفحص لكن بمجموعة بصمات مقبولة — بيستخدم في مسار قاعدة البيانات.</summary>
    public static string? StoredSignatureProblemForMachines(LicenseRecord record, DateTime now,
        IReadOnlyList<string> publicKeyPems, IReadOnlyList<string> machineIds)
    {
        if (string.IsNullOrWhiteSpace(record.SignedPayload))
            return "الترخيص المخزّن مش موقّع — أعد تفعيله بكود أو ملف ترخيص";

        if (record.SignedPayload.StartsWith("file:", StringComparison.Ordinal))
        {
            var fileCheck = VerifyEnvelopeForMachines(record.SignedPayload["file:".Length..], publicKeyPems, machineIds);
            return fileCheck.IsFailure ? fileCheck.Error.Message : null;
        }

        if (record.SignedPayload.StartsWith(CloudPrefix, StringComparison.Ordinal))
        {
            var cloudCheck = VerifyEnvelopeForMachines(record.SignedPayload[CloudPrefix.Length..], publicKeyPems, machineIds);
            return cloudCheck.IsFailure ? cloudCheck.Error.Message : null;
        }

        return StoredSignatureProblem(record, now, publicKeyPems);
    }

    public static string? StoredSignatureProblem(LicenseRecord record, DateTime now, IReadOnlyList<string> publicKeyPems)
    {
        if (string.IsNullOrWhiteSpace(record.SignedPayload))
            return "الترخيص المخزّن مش موقّع — أعد تفعيله بكود أو ملف ترخيص";

        if (record.SignedPayload.StartsWith("code:", StringComparison.Ordinal))
        {
            var code = record.SignedPayload["code:".Length..];
            // بصمات الجهاز الحالي بس: البصمة اللي في صف الترخيص مش دليل، لأن الصف بيتنقل
            // مع القاعدة.
            var verified = LicenseCode.Verify(code, MachineFingerprint.Candidates(), now, publicKeyPems);
            return verified.IsFailure ? verified.Error.Message : null;
        }

        if (record.SignedPayload.StartsWith("file:", StringComparison.Ordinal))
        {
            var envelope = record.SignedPayload["file:".Length..];
            var verified = VerifyEnvelopeForMachines(envelope, publicKeyPems, MachineFingerprint.Candidates());
            return verified.IsFailure ? verified.Error.Message : null;
        }

        if (record.SignedPayload.StartsWith(CloudPrefix, StringComparison.Ordinal))
        {
            var envelope = record.SignedPayload[CloudPrefix.Length..];
            var verified = VerifyEnvelopeForMachines(envelope, publicKeyPems, MachineFingerprint.Candidates());
            return verified.IsFailure ? verified.Error.Message : null;
        }

        return "صيغة الترخيص المخزّن غير معروفة";
    }

    /// <summary>Used by tests and by the license tool to sign a payload with any private key.</summary>
    public static string SignPayload(LicensePayload payload, RSA privateKey)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        var signature = privateKey.SignData(json, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return Envelope(json, signature, "RSA-SHA256");
    }

    /// <summary>
    /// توقيع ملف ترخيص بالمفتاح اللي لوحة الترخيص بتولّده فعلاً (ECDSA P-256) — نفس نوع
    /// المفتاح المدمج في البرنامج، فالمظروف بيتحقق من غير أي تحويل.
    /// </summary>
    public static string SignPayload(LicensePayload payload, ECDsa privateKey)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        var signature = privateKey.SignData(json, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return Envelope(json, signature, "ECDSA-P256-SHA256");
    }

    private static string Envelope(byte[] payloadJson, byte[] signature, string algorithm)
    {
        var envelope = new LicenseEnvelope
        {
            Payload = Convert.ToBase64String(payloadJson),
            Signature = Convert.ToBase64String(signature),
            Algorithm = algorithm
        };
        return JsonSerializer.Serialize(envelope, new JsonSerializerOptions { WriteIndented = true });
    }

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>عميل «مفيش سيرفر» — للاختبارات والأدوات اللي بتشتغل أوفلاين بالكامل.</summary>
    private sealed class NoCloudLicenseClient : ICloudLicenseClient
    {
        public bool IsConfigured => false;

        public Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Failure<CloudActivation>(new Error("license.cloud.disabled",
                "التفعيل الأونلاين مش متظبّط.")));

        public Task<Result<CloudCheck>> CheckAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Failure<CloudCheck>(new Error("license.cloud.disabled",
                "التفعيل الأونلاين مش متظبّط.")));
    }
}
