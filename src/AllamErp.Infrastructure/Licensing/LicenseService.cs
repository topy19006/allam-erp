using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// Offline RSA-2048 license validation. The app ships the public key only.
/// An expired license never blocks the user's data: the app becomes read-only with export and backup.
/// </summary>
public sealed class LicenseService : ILicenseService
{
    /// <summary>علامة «آخر لحظة شوهد فيها الترخيص» في AppSettings — أساس كشف رجوع ساعة الجهاز.</summary>
    public const string LastSeenKey = "license.lastSeenUtc";

    /// <summary>
    /// أقصى رجوع مسموح للساعة: يوم واحد. الساعة بترجع لورا لأسباب شرعية كتير (سفر، تصحيح
    /// توقيت، تغيير منطقة زمنية)، فاليوم بيمنع الإنذارات الكاذبة. أكتر من كده مش صدفة.
    /// </summary>
    public static readonly TimeSpan ClockRollbackTolerance = TimeSpan.FromDays(1);

    /// <summary>العلامة بتتحدث كل ٦ ساعات بس — مش كل قراءة، عشان مايبقاش كل فتح شاشة كتابة.</summary>
    private static readonly TimeSpan MarkerRefresh = TimeSpan.FromHours(6);

    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private LicenseInfo? _cached;
    private bool _clockRollbackDetected;

    public LicenseService(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
        MachineId = MachineFingerprint.Stable();
    }

    public string MachineId { get; }

    public bool IsReadOnly => _clockRollbackDetected || (_cached is not null && _cached.IsExpired(_clock.UtcNow));

    /// <summary>سبب القراءة فقط بالعربي، أو null لو الترخيص شغال. الشاشات بتعرضه للمستخدم.</summary>
    public string? ReadOnlyReason
    {
        get
        {
            if (_clockRollbackDetected)
                return "ساعة الجهاز رجعت لورا بشكل غير متوقع — البرنامج في وضع القراءة فقط. "
                    + "صحّح تاريخ الجهاز (الإعدادات ← الوقت واللغة) وأعد تشغيل البرنامج.";

            if (_cached is not null && _cached.IsExpired(_clock.UtcNow))
                return "الترخيص منتهي — البرنامج في وضع القراءة فقط. جدّد بكود جديد من الإعدادات ← الترخيص.";

            return null;
        }
    }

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

        return VerifyEnvelope(json, LicenseKeys.ResolvePublicKeyPem(), MachineId);
    }

    /// <summary>
    /// فحص مظروف ترخيص (نفس المسار اللي التطبيق بيستخدمه) — المفتاح العام ورقم الجهاز بيتحددوا من برّه،
    /// عشان الاختبارات وأداة المفاتيح يقدروا يتحققوا من مفتاح مولّد بمفتاحهم.
    /// </summary>
    public static Result<LicenseInfo> VerifyEnvelope(string envelopeJson, string publicKeyPem, string machineId)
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

        if (!SignatureValid(payloadBytes, signatureBytes, publicKeyPem))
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

        if (!string.Equals(payload.MachineId, machineId, StringComparison.OrdinalIgnoreCase))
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
        var verified = LicenseCode.Verify(code, MachineFingerprint.Candidates(), _clock.UtcNow, LicenseKeys.ResolvePublicKeyPem());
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
        return Result.Success(info);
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
        return Result.Success();
    }

    public async Task<LicenseInfo?> GetStoredLicenseAsync(CancellationToken cancellationToken = default)
    {
        // فحص الساعة قبل أي حاجة: رجوع التاريخ بيمس أي ترخيص، حتى لو سجله في القاعدة اتعبث بيه.
        await CheckClockAsync(cancellationToken);

        var record = await _db.Licenses.AsNoTracking()
            .OrderByDescending(l => l.ExpiresAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (record is null)
        {
            _cached = null;
            return null;
        }

        // بند ٢٢: الترخيص المخزّن بيتحقق من توقيعه كل مرة — تعديل التاريخ في القاعدة لوحده مايفعّلش ترخيص.
        if (StoredSignatureProblem(record, _clock.UtcNow) is not null)
        {
            _cached = null;
            return null;
        }

        _cached = new LicenseInfo(record.LicenseKey, record.CustomerName, record.MachineId, record.IssuedAt,
            record.ExpiresAt, record.Features);

        return _cached;
    }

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
            var raw = await _db.AppSettings.AsNoTracking()
                .Where(s => s.Key == LastSeenKey)
                .Select(s => s.Value)
                .FirstOrDefaultAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(raw)
                || !DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var lastSeen))
            {
                await WriteLastSeenAsync(now, cancellationToken);
                _clockRollbackDetected = false;
                return;
            }

            if (now < lastSeen - ClockRollbackTolerance)
            {
                _clockRollbackDetected = true;
                return;
            }

            _clockRollbackDetected = false;
            if (now - lastSeen > MarkerRefresh) await WriteLastSeenAsync(now, cancellationToken);
        }
        catch (Exception)
        {
            // العلامة حماية إضافية مش شرط للعمل — فشل قراءتها أو كتابتها مايقفلش البرنامج.
            _clockRollbackDetected = false;
        }
    }

    private async Task WriteLastSeenAsync(DateTime now, CancellationToken cancellationToken)
    {
        var value = now.ToString("O", CultureInfo.InvariantCulture);
        var updated = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [AppSettings] SET [Value] = {value} WHERE [Key] = {LastSeenKey}", cancellationToken);
        if (updated > 0) return;

        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [AppSettings] ([Key], [Value], [DataType]) VALUES ({LastSeenKey}, {value}, {"string"})",
            cancellationToken);
    }

    /// <summary>سبب رفض الترخيص المخزّن، أو null لو التوقيع سليم.</summary>
    public static string? StoredSignatureProblem(LicenseRecord record, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(record.SignedPayload))
            return "الترخيص المخزّن مش موقّع — أعد تفعيله بكود أو ملف ترخيص";

        if (record.SignedPayload.StartsWith("code:", StringComparison.Ordinal))
        {
            var code = record.SignedPayload["code:".Length..];
            var candidates = MachineFingerprint.Candidates().Concat(new[] { record.MachineId }).Distinct().ToList();
            var verified = LicenseCode.Verify(code, candidates, now, LicenseKeys.ResolvePublicKeyPem());
            return verified.IsFailure ? verified.Error.Message : null;
        }

        if (record.SignedPayload.StartsWith("file:", StringComparison.Ordinal))
        {
            var envelope = record.SignedPayload["file:".Length..];
            var verified = VerifyEnvelope(envelope, LicenseKeys.ResolvePublicKeyPem(), record.MachineId);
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
}
