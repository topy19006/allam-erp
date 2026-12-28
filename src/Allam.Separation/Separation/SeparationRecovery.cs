using System.Text.Json;
using System.Text.Json.Serialization;

namespace Allam.Separation.Separation;

/// <summary>
/// لقطة استرداد: حالة مساحة العمل وقت ما البرنامج كان شغال (التصميم، العملية، الورق،
/// العرض، الشبكة، الشوك، والأحبار اللي اتولدت). بتتكتب على القرص أول بأول، فلو الجهاز
/// قفل أو البرنامج وقع، الشغل بيرجع زي ما كان.
/// </summary>
public sealed record RecoverySnapshot(
    string Id,
    DateTimeOffset SavedAt,
    string DesignPath,
    string Process,
    string Paper,
    double PrintWidthMm,
    double LinePerInch,
    double Dpi,
    double ChokeMm,
    IReadOnlyList<string> Inks,
    string Note)
{
    [JsonIgnore]
    public string DesignName => string.IsNullOrWhiteSpace(DesignPath)
        ? "مفيش تصميم"
        : Path.GetFileName(DesignPath);

    [JsonIgnore]
    public string SavedAtLabel => SavedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    [JsonIgnore]
    public string Summary => $"{Process} · {Paper} · {PrintWidthMm:0.#} مم · {LinePerInch:0} LPI · {Dpi:0} DPI";

    [JsonIgnore]
    public string InkLine => Inks.Count == 0 ? "مفيش أحبار متولدة" : string.Join(" · ", Inks);
}

/// <summary>
/// مخزن الاسترداد: ملفات JSON في مجلد واحد + علامة جلسة. العلامة بتتكتب لما مساحة
/// العمل تفتح وبتتشال لما البرنامج يقفل صح — فوجود العلامة عند الفتح معناه إن الجلسة
/// اللي فاتت اتقفلت غلط (crash أو قفل كهربا) واللقطات تستاهل عرض.
/// </summary>
public sealed class SeparationRecoveryStore
{
    private const int MaxSnapshots = 10;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _folder;

    public SeparationRecoveryStore(string? folder = null) => _folder = folder ?? DefaultFolder;

    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AllamErp",
        "separation-recovery");

    public string Folder => _folder;

    private string SessionFile => Path.Combine(_folder, "session.json");

    private void EnsureFolder() => Directory.CreateDirectory(_folder);

    /// <summary>علامة إن مساحة العمل مفتوحة — بتتشال عند القفل الصح.</summary>
    public void BeginSession(string designPath)
    {
        try
        {
            EnsureFolder();
            var marker = new SessionMarker(Environment.ProcessId, DateTimeOffset.Now, designPath ?? "");
            File.WriteAllText(SessionFile, JsonSerializer.Serialize(marker, Json));
        }
        catch (Exception)
        {
            // الاسترداد رفاهية — لو القرص رافض، الشغل مايتوقفش.
        }
    }

    public void EndSession()
    {
        try
        {
            if (File.Exists(SessionFile)) File.Delete(SessionFile);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>الجلسة اللي فاتت اتقفلت غلط؟ (علامة موجودة ومسار الجلسة مش قافل نفسه).</summary>
    public bool PreviousSessionCrashed()
    {
        try
        {
            return File.Exists(SessionFile);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public RecoverySnapshot Save(RecoverySnapshot snapshot)
    {
        try
        {
            EnsureFolder();
            var path = Path.Combine(_folder, $"{snapshot.Id}.json");
            File.WriteAllText(path, JsonSerializer.Serialize(snapshot, Json));
            Prune();
        }
        catch (Exception)
        {
        }

        return snapshot;
    }

    /// <summary>اللقطات من الأحدث للأقدم — القائمة اللي الشاشة بتعرضها.</summary>
    public IReadOnlyList<RecoverySnapshot> List()
    {
        try
        {
            if (!Directory.Exists(_folder)) return Array.Empty<RecoverySnapshot>();
            return Directory.EnumerateFiles(_folder, "*.json")
                .Where(f => !string.Equals(Path.GetFileName(f), "session.json", StringComparison.OrdinalIgnoreCase))
                .Select(Read)
                .Where(s => s is not null)
                .Select(s => s!)
                .OrderByDescending(s => s.SavedAt)
                .ToList();
        }
        catch (Exception)
        {
            return Array.Empty<RecoverySnapshot>();
        }
    }

    public RecoverySnapshot? Load(string id)
    {
        var path = Path.Combine(_folder, $"{id}.json");
        return File.Exists(path) ? Read(path) : null;
    }

    public bool Delete(string id)
    {
        try
        {
            var path = Path.Combine(_folder, $"{id}.json");
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void DiscardAll()
    {
        foreach (var snapshot in List()) Delete(snapshot.Id);
        EndSession();
    }

    private static RecoverySnapshot? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<RecoverySnapshot>(File.ReadAllText(path), Json);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void Prune()
    {
        foreach (var old in List().Skip(MaxSnapshots)) Delete(old.Id);
    }

    private sealed record SessionMarker(int ProcessId, DateTimeOffset StartedAt, string DesignPath);
}
