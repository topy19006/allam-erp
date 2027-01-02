using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// سجل التفعيل السحابي — الحالة الوحيدة اللي البرنامج بيثق فيها أوفلاين.
///
/// كل حقل هنا بيتحسب من المظروف الموقّع + عدّاد الوقت، ومفيش أي «true/false» أو تاريخ
/// نهابة مكتوب على المكشوف: المظروف نفسه هو اللي بيتحقق منه بالتوقيع، والباقي عدّادات
/// وقت محفوظة **مشفّرة** مع تحقق سلامة.
/// </summary>
public sealed class LicenseActivationRecord
{
    public string Serial { get; set; } = string.Empty;

    /// <summary>آخر مظروف موقّع من السيرفر (نفس صيغة ملف الترخيص).</summary>
    public string EnvelopeJson { get; set; } = string.Empty;

    /// <summary>آخر عدّاد توقيع مقبول — أي مظروف بعده لازم يكون أكبر (منع replay).</summary>
    public long Counter { get; set; }

    /// <summary>وقت السيرفر في آخر فحص ناجح — مرجع الوقت الوحيد الموثوق.</summary>
    public DateTime AnchorUtc { get; set; }

    /// <summary>الوقت اللي عدّى من غير اتصال بالسيرفر (ثواني، متراكمة ومحدودة بالمهلة).</summary>
    public double OfflineSeconds { get; set; }

    /// <summary>آخر ساعة محلية شوهدت — أساس كشف رجوع الساعة.</summary>
    public DateTime? LastLocalSeenUtc { get; set; }

    public string MachineId { get; set; } = string.Empty;

    /// <summary>حالة السيريال من آخر رد للسيرفر: active / revoked / suspended / expired.</summary>
    public string Status { get; set; } = "active";

    public DateTime? StatusAtUtc { get; set; }

    /// <summary>مهلة الأوفلاين الموقّعة (من المظروف، مش من إعدادات محلية).</summary>
    public int GraceDays { get; set; } = 10;

    public string? CustomerName { get; set; }
    public string? Plan { get; set; }

    /// <summary>عدد الأجهزة اللي السيريال مسموح له بيها (من رد السيرفر) — للعرض في شاشة التفعيل.</summary>
    public int? MaxDevices { get; set; }

    /// <summary>اتكشف تلاعب (ملف متعدّل، أو ساعة رجعت).</summary>
    public bool Tampered { get; set; }

    public string? TamperReason { get; set; }

    public LicenseActivationRecord Clone() => (LicenseActivationRecord)MemberwiseClone();
}

/// <summary>حماية السجل: تشفير + تحقق سلامة (DPAPI على ويندوز).</summary>
public interface ILicenseRecordProtector
{
    byte[] Protect(byte[] plaintext);

    /// <summary>بيرمي CryptographicException لو الملف اتعدّل أو اتنقل لجهاز تاني.</summary>
    byte[] Unprotect(byte[] payload);
}

/// <summary>
/// DPAPI بنطاق الجهاز (CRYPTPROTECT_LOCAL_MACHINE): المفتاح مربوط بالجهاز، فنقل الملف
/// لجهاز تاني مش هيفكّه، وأي تعديل في البايتات بيفشل التحقق.
/// </summary>
public sealed class DpapiLicenseRecordProtector : ILicenseRecordProtector
{
    private const int CryptProtectLocalMachine = 0x4;

    public byte[] Protect(byte[] plaintext) => Transform(plaintext, protect: true);

    public byte[] Unprotect(byte[] payload) => Transform(payload, protect: false);

    private static byte[] Transform(byte[] data, bool protect)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI متاح على ويندوز بس.");

        var input = new DataBlob(data);
        var output = default(DataBlob);
        try
        {
            var ok = protect
                ? CryptProtectData(ref input, "ALLAM ERP licence", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectLocalMachine, ref output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectLocalMachine, ref output);

            if (!ok)
                throw new CryptographicException(Marshal.GetLastWin32Error());

            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            input.Dispose();
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob : IDisposable
    {
        public int cbData;
        public IntPtr pbData;

        public DataBlob(byte[] data)
        {
            cbData = data.Length;
            pbData = Marshal.AllocHGlobal(data.Length);
            Marshal.Copy(data, 0, pbData, data.Length);
        }

        public void Dispose()
        {
            if (pbData != IntPtr.Zero) LocalFree(pbData);
            pbData = IntPtr.Zero;
        }
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}

/// <summary>
/// بديل DPAPI على غير ويندوز (لينكس/اختبارات): AES-GCM بمفتاح محلي في ملف جنب السجل.
/// تحقق السلامة كامل، والحماية من النقل لجهاز تاني محدودة (المفتاح ملف محلي).
/// </summary>
public sealed class AesGcmLicenseRecordProtector : ILicenseRecordProtector
{
    private static readonly byte[] Magic = { (byte)'A', (byte)'L', (byte)'L', (byte)'M', 1 };
    private readonly byte[] _key;

    public AesGcmLicenseRecordProtector(byte[] key)
    {
        if (key.Length != 32) throw new ArgumentException("المفتاح لازم يكون 32 بايت", nameof(key));
        _key = key;
    }

    public byte[] Protect(byte[] plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, plaintext, cipher, tag);

        var result = new byte[Magic.Length + nonce.Length + tag.Length + cipher.Length];
        Magic.CopyTo(result, 0);
        nonce.CopyTo(result, Magic.Length);
        tag.CopyTo(result, Magic.Length + nonce.Length);
        cipher.CopyTo(result, Magic.Length + nonce.Length + tag.Length);
        return result;
    }

    public byte[] Unprotect(byte[] payload)
    {
        if (payload.Length < Magic.Length + 12 + 16 || !payload.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new CryptographicException("صيغة السجل غير معروفة");

        var nonce = payload.AsSpan(Magic.Length, 12).ToArray();
        var tag = payload.AsSpan(Magic.Length + 12, 16).ToArray();
        var cipher = payload.AsSpan(Magic.Length + 12 + 16).ToArray();
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(nonce, cipher, tag, plain); // بيرمي لو اتعدّل
        return plain;
    }
}

/// <summary>الملف اتوجد بس مش قادر يتفك (اتعدّل أو اتنقل من جهاز تاني).</summary>
public sealed class LicenseRecordTamperedException : Exception
{
    public LicenseRecordTamperedException(string message) : base(message)
    {
    }
}

/// <summary>
/// مكان علامات الجهاز (تفعيل / بداية تجربة). واجهة عن قصد: الاختبارات بتحقن مخزن في الذاكرة
/// لكل تست، فالعلامات ماب تتسربش بين الاختبارات على نفس الجهاز، والحالة الحقيقية تفضل
/// في الريجستري/الملفات زي ما هي.
/// </summary>
public interface ILicenseMarkerStore
{
    string? Get(string name);

    void Set(string name, string value);
}

/// <summary>العلامات الحقيقية: الريجستري على ويندوز (HKLM ثم HKCU)، وملفات علامة على غير ويندوز.</summary>
public sealed class DeviceMarkerStore : ILicenseMarkerStore
{
    private readonly string _filePrefix;
    private readonly ILogger<DeviceMarkerStore>? _logger;

    public DeviceMarkerStore(string filePrefix, ILogger<DeviceMarkerStore>? logger = null)
    {
        _filePrefix = filePrefix;
        _logger = logger;
    }

    public string? Get(string name)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                {
                    using var key = hive.OpenSubKey(LicenseRecordStore.MarkerKeyPath);
                    if (key?.GetValue(name) is string value && value.Length > 0) return value;
                }

                return null;
            }

            var path = PathFor(name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex)
        {
            // فشل قراءة علامة الجهاز مش زي «مفيش علامة»: التانية معناها جهاز جديد، والأولى
            // عطل قراءة (صلاحية ريجستري/ملف مقفول). الاستثناء بيتسجل عشان يتفرقوا.
            _logger?.LogWarning(ex, "license.marker_unreadable name={Name}", name);
            return null;
        }
    }

    public void Set(string name, string value)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // HKLM محتاج صلاحية مدير؛ لو فشل بنكتب في HKCU (أسهل في المسح، بس أحسن من لا شيء).
                foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                {
                    try
                    {
                        using var key = hive.CreateSubKey(LicenseRecordStore.MarkerKeyPath);
                        key?.SetValue(name, value, RegistryValueKind.String);
                        return;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // جرّب الـhive اللي بعده
                    }
                }

                return;
            }

            File.WriteAllText(PathFor(name), value);
        }
        catch (Exception)
        {
            // العلامة حماية إضافية — فشل كتابتها مايمنعش التفعيل.
        }
    }

    private string PathFor(string name) => name == LicenseRecordStore.TrialMarkerValue
        ? _filePrefix + ".trialmarker"
        : _filePrefix + ".marker";
}

/// <summary>
/// تخزين سجل التفعيل على الجهاز: ملف مشفّر + علامة «الجهاز ده اتفعّل قبل كده» في الريجستري
/// (HKLM ثم HKCU) عشان مسح الملف ما يرجّعش العميل لنسخة تجريبية جديدة.
/// </summary>
public sealed class LicenseRecordStore
{
    internal const string MarkerKeyPath = @"SOFTWARE\ALLAM\ERP";
    internal const string MarkerValue = "ActivationMarker";
    internal const string TrialMarkerValue = "TrialStart";

    private readonly string _path;
    private readonly string _markerPath;
    private readonly ILicenseRecordProtector _protector;

    public LicenseRecordStore(string path, ILicenseRecordProtector protector)
    {
        _path = path;
        _markerPath = path + ".marker";
        _protector = protector;
        MarkerStore = new DeviceMarkerStore(path);
    }

    /// <summary>
    /// مخزن علامات الجهاز. الاختبارات بتحقن مخزن في الذاكرة عشان كل تست يبقى مستقل،
    /// والحالة الحقيقية بتفضل في الريجستري/الملفات.
    /// </summary>
    public ILicenseMarkerStore MarkerStore { get; set; }

    public string Path => _path;

    /// <summary>
    /// للاستخدام في الاختبارات بس: تثبيت نتيجة فحص علامة التفعيل. العلامة على ويندوز في الريجستري
    /// (على مستوى الجهاز)، فاختبار بيشتغل على جهاز اشتغل عليه غيره كان بيشوف «متفعّل قبل كده»
    /// ويحسب إن النسخة التجريبية خلصت.
    /// </summary>
    public bool? MarkerOverride { get; set; }

    /// <summary>ملف بداية التجربة — مشفّر ومحمي بنفس حماية سجل الترخيص.</summary>
    public string TrialPath => _path + ".trial";

    /// <summary>
    /// ملف علامة الساعة المشفّر («آخر لحظة شوهد فيها الترخيص»). قبل كده كانت العلامة صف
    /// نصي في AppSettings، وأي حد يفتح القاعدة كان بيعدّلها ويلغي كشف رجوع الساعة.
    /// </summary>
    public string ClockMarkerPath => _path + ".clock";

    /// <summary>آخر لحظة شوهد فيها الترخيص — من الملف المشفّر (أو null لو مفيش/تالف).</summary>
    public DateTime? ClockMarker()
    {
        if (!File.Exists(ClockMarkerPath)) return null;

        try
        {
            var plain = _protector.Unprotect(File.ReadAllBytes(ClockMarkerPath));
            var state = JsonSerializer.Deserialize<ClockState>(Encoding.UTF8.GetString(plain));
            return state?.LastSeenUtc;
        }
        catch (Exception ex)
        {
            // ملف تالف: مفيش علامة — والتحقق بيرجع للصف القديم لو موجود، والفشل بيتسجل.
            AllamErp.Application.Services.Swallow.Note(ex, "license.clock.marker.read");
            return null;
        }
    }

    /// <summary>تسجيل آخر لحظة شوهد فيها الترخيص (كتابة ذرّية زي سجل الترخيص).</summary>
    public void SetClockMarker(DateTime utc)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new ClockState { LastSeenUtc = utc.ToUniversalTime() });
        var directory = System.IO.Path.GetDirectoryName(ClockMarkerPath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        var temp = ClockMarkerPath + ".tmp";
        File.WriteAllBytes(temp, _protector.Protect(json));
        File.Move(temp, ClockMarkerPath, overwrite: true);
    }

    private sealed class ClockState
    {
        public DateTime LastSeenUtc { get; set; }
    }

    /// <summary>علامة بداية التجربة على غير ويندوز (على ويندوز في الريجستري).</summary>
    public string TrialMarkerPath => _path + ".trialmarker";

    /// <summary>بداية التجربة (١٤ يوم)، أو null لو الجهاز ما بدأش تجربة لسه.</summary>
    /// <remarks>
    /// ملف التجربة لو اتعبث فيه أو اتمسح، التجربة ما بتبدأش من الأول: بنقرا العلامة اللي في
    /// الريجستري، ولو مفيش علامة بنعتبر التجربة خلصت. قبل كده كان أي ملف تالف بيرجّع
    /// «النهاردة» — يعني مسح الملف كان بيدي ١٤ يوم جديدة كل مرة.
    /// </remarks>
    public DateTime? TrialStartUtc()
    {
        if (!File.Exists(TrialPath)) return TrialMarker();

        try
        {
            var plain = _protector.Unprotect(File.ReadAllBytes(TrialPath));
            var state = JsonSerializer.Deserialize<TrialState>(Encoding.UTF8.GetString(plain));
            return state?.StartedAtUtc ?? TrialMarker() ?? DateTime.MinValue;
        }
        catch (Exception)
        {
            // ملف اتعبث فيه: مش تجربة جديدة — بناخد العلامة، ولو مفيش علامة يبقى التجربة خلصت.
            return TrialMarker() ?? DateTime.MinValue;
        }
    }

    /// <summary>تسجيل بداية التجربة (مرة واحدة — لو موجود ما بيتغيّرش).</summary>
    public void StartTrial(DateTime utc)
    {
        if (File.Exists(TrialPath)) return;
        SetTrialStart(utc);
    }

    /// <summary>كتابة بداية التجربة (للدعم والاختبارات).</summary>
    public void SetTrialStart(DateTime utc)
    {
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(new TrialState { StartedAtUtc = utc });
            var directory = System.IO.Path.GetDirectoryName(TrialPath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            File.WriteAllBytes(TrialPath, _protector.Protect(json));
        }
        catch (Exception)
        {
            // فشل الكتابة مايمنعش التشغيل — التجربة هتتحسب من أول لحظة نقدر نكتب فيها.
        }

        SetTrialMarker(utc);
    }

    /// <summary>علامة بداية التجربة على مستوى الجهاز — مش بتتمسح مع الملف.</summary>
    public DateTime? TrialMarker()
    {
        var raw = MarkerStore.Get(TrialMarkerValue);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return DateTime.TryParse(raw, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;
    }

    public void SetTrialMarker(DateTime utc)
        => MarkerStore.Set(TrialMarkerValue, utc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

    private sealed class TrialState
    {
        public DateTime StartedAtUtc { get; set; }
    }

    /// <summary>السجل موجود على الجهاز.</summary>
    public bool Exists => File.Exists(_path);

    /// <summary>
    /// قراءة السجل. بترجع null لو مفيش ملف، وبترمي LicenseRecordTamperedException
    /// لو الملف موجود ومش سليم (تعديل أو نقل من جهاز تاني).
    /// </summary>
    public LicenseActivationRecord? Load()
    {
        if (!File.Exists(_path)) return null;

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(_path);
        }
        catch (IOException)
        {
            return null;
        }

        byte[] plain;
        try
        {
            plain = _protector.Unprotect(bytes);
        }
        catch (Exception)
        {
            throw new LicenseRecordTamperedException(
                "ملف الترخيص اتعدّل أو اتنقل من جهاز تاني — البرنامج في وضع القراءة فقط. "
                + "افتح «الترخيص والتفعيل» وأعد التفعيل بالسيريال (محتاج نت مرة واحدة).");
        }

        try
        {
            return JsonSerializer.Deserialize<LicenseActivationRecord>(Encoding.UTF8.GetString(plain));
        }
        catch (JsonException)
        {
            throw new LicenseRecordTamperedException("ملف الترخيص مش سليم — أعد التفعيل بالسيريال.");
        }
    }

    public void Save(LicenseActivationRecord record)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(record);
        var protectedBytes = _protector.Protect(json);
        var directory = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        // كتابة ذرّية: ملف مؤقت ثم استبدال، عشان قطع الكهرباء ما يخرّبش السجل.
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, protectedBytes);
        File.Move(temp, _path, overwrite: true);

        SetMarker(record.Serial);
    }

    public void Delete()
    {
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // مش قادر يمسح — مش مشكلة
        }
    }

    /// <summary>
    /// الجهاز ده اتفعّل عليه قبل كده (حتى لو الملف اتمسح). العلامة مش بتتمسح مع الملف،
    /// فمسح ملف الترخيص ما بيرجّعش نسخة تجريبية جديدة.
    /// </summary>
    public bool HasActivationMarker()
    {
        if (MarkerOverride is { } forced) return forced;
        return !string.IsNullOrWhiteSpace(MarkerStore.Get(MarkerValue));
    }

    public void SetMarker(string serial) => MarkerStore.Set(MarkerValue, serial);

    /// <summary>المسار الافتراضي: جنب قاعدة البيانات لو SQLite، وإلا في مجلد البرنامج.</summary>
    public static string DefaultPath(string? databasePath)
    {
        var folder = string.IsNullOrWhiteSpace(databasePath)
            ? System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP")
            : System.IO.Path.GetDirectoryName(databasePath)!;
        return System.IO.Path.Combine(folder, "license.dat");
    }

    /// <summary>يختار الحامي المناسب للجهاز: DPAPI على ويندوز، AES-GCM بمفتاح محلي غير كده.</summary>
    public static ILicenseRecordProtector DefaultProtector(string recordPath)
    {
        if (OperatingSystem.IsWindows()) return new DpapiLicenseRecordProtector();

        var keyPath = recordPath + ".key";
        var directory = System.IO.Path.GetDirectoryName(keyPath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        if (File.Exists(keyPath))
        {
            var existing = File.ReadAllBytes(keyPath);
            if (existing.Length == 32) return new AesGcmLicenseRecordProtector(existing);
        }

        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(keyPath, key);
        return new AesGcmLicenseRecordProtector(key);
    }
}
