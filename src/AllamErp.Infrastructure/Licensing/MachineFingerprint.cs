using System.Security.Cryptography;
using System.Text;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// بصمة الجهاز اللي الترخيص بيتربط بيها.
///
/// النسخة القديمة (Compute) كانت بتخلط أربع حاجات: اسم الجهاز، إصدار الويندوز،
/// اسم الهارد، وعناوين الماك. المشكلة إن أي واحدة فيهم بتتغير لوحدها (تغيير اسم الجهاز،
/// تحديث ويندوز، توصيل كارت شبكة) فالترخيص كان بيبوظ من غير سبب واضح.
///
/// النسخة الجديدة (Stable) بتعتمد على MachineGuid أولاً — وهو ثابت من ساعة تثبيت الويندوز
/// ومش بيتغير بتغيير الاسم ولا التحديثات. ولو الـGuid مش متاح، بنستخدم «٣ من ٤»:
/// أربع بصمات، كل واحدة بتتجاهل مكوّن مختلف، فالجهاز بيتعرف لو أي ثلاث مكوّنات لسه زي ما هي.
///
/// Compute() القديمة لسه موجودة ومستخدمة في تشفير النسخ الاحتياطي وقاعدة البيانات،
/// فمينفعش تتغير وإلا النسخ القديمة مش هتتفتح.
/// </summary>
public static class MachineFingerprint
{
    /// <summary>
    /// بيدّي الـMachineGuid من الريجستري. الـInfrastructure مش بتقدر تقرا الريجستري لوحدها
    /// (بتستهدف net10.0)، فالتطبيق بيوصّل الدالة دي في بدايته.
    /// </summary>
    public static Func<string?>? MachineGuidProvider { get; set; }

    private static readonly string[] VirtualMarkers =
    {
        "hyper-v", "vethernet", "virtual", "vmware", "virtualbox", "docker", "wsl",
        "tap-", "tapwindows", "loopback", "pseudo", "bluetooth", "npcap", "wireguard",
        "openvpn", "zerotier", "tailscale", "hamachi"
    };

    /// <summary>البصمة القديمة (أربع مكوّنات). متغيرة لأغراض التوافق بس.</summary>
    public static string Compute()
    {
        var parts = new List<string>
        {
            Environment.MachineName,
            Environment.OSVersion.VersionString
        };

        try
        {
            var systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var volume = new DriveInfo(systemDrive);
            parts.Add(volume.VolumeLabel ?? string.Empty);
        }
        catch
        {
            // volume info is best effort
        }

        try
        {
            // كل عناوين كروت الشبكة الفيزيائية مرتّبة — الترتيب اللي بترجعه ويندوز مش ثابت بين العمليات،
            // ولما كنا بناخد أول واحد كان نفس الجهاز بيطلع ببصمتين مختلفتين.
            var macs = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Ethernet
                    or System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211)
                .Select(n => n.GetPhysicalAddress().ToString())
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct()
                .OrderBy(m => m, StringComparer.Ordinal)
                .ToList();

            if (macs.Count > 0) parts.Add(string.Join(",", macs));
        }
        catch
        {
            // mac address is best effort
        }

        return Hash16(string.Join("|", parts));
    }

    /// <summary>الـMachineGuid من الريجستري، أو null لو مش متاح.</summary>
    public static string? MachineGuid()
    {
        try
        {
            var raw = MachineGuidProvider?.Invoke();
            if (string.IsNullOrWhiteSpace(raw) && OperatingSystem.IsWindows())
            {
                raw = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography",
                    "MachineGuid", null) as string;
            }

            return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>المكوّنات الأربعة اللي بتبني بصمة «٣ من ٤».</summary>
    public static IReadOnlyList<string> Components()
    {
        var list = new List<string>
        {
            Environment.MachineName ?? string.Empty,
            Environment.OSVersion.VersionString ?? string.Empty
        };

        try
        {
            var systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            list.Add(new DriveInfo(systemDrive).VolumeLabel ?? string.Empty);
        }
        catch
        {
            list.Add(string.Empty);
        }

        try
        {
            var macs = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Ethernet
                    or System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211)
                .Where(n => !IsVirtual(n))
                .Select(n => n.GetPhysicalAddress().ToString())
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct()
                .OrderBy(m => m, StringComparer.Ordinal)
                .ToList();

            list.Add(string.Join(",", macs));
        }
        catch
        {
            list.Add(string.Empty);
        }

        return list;
    }

    private static bool IsVirtual(System.Net.NetworkInformation.NetworkInterface nic)
    {
        var text = ((nic.Name ?? string.Empty) + " " + (nic.Description ?? string.Empty)).ToLowerInvariant();
        return VirtualMarkers.Any(m => text.Contains(m, StringComparison.Ordinal));
    }

    /// <summary>
    /// أربع بصمات، كل واحدة بتتجاهل مكوّن واحد. الجهاز بيتعرف لو أي واحدة منهم طابقت.
    /// </summary>
    public static IReadOnlyList<string> OmitOne()
    {
        var parts = Components();
        var result = new List<string>(parts.Count);
        for (var skip = 0; skip < parts.Count; skip++)
        {
            var kept = parts.Where((_, i) => i != skip);
            result.Add(Hash16(string.Join("|", kept)));
        }

        return result;
    }

    /// <summary>
    /// بصمة الهاردوير: معرّفات الفيرموير (SMBIOS: الشركة/الموديل/البوردة) + MachineGuid.
    /// دي قيم بتتكتب وقت التصنيع ومابتتغيرش بتغيير اسم الجهاز ولا تحديث ويندوز ولا مسار،
    /// ونقل الملف لجهاز تاني بيغيّر البصمة.
    /// </summary>
    public static IReadOnlyList<string> HardwareIdentifiers()
    {
        var list = new List<string>();

        if (!OperatingSystem.IsWindows()) return list;

        foreach (var name in new[]
                 {
                     "SystemManufacturer", "SystemProductName", "SystemFamily", "BaseBoardManufacturer",
                     "BaseBoardProduct", "BIOSVendor", "BIOSVersion"
                 })
        {
            try
            {
                var value = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", name, null) as string;
                if (!string.IsNullOrWhiteSpace(value)) list.Add($"{name}={value.Trim()}");
            }
            catch (Exception)
            {
                // مفتاح مش متاح — بنكمل بالباقي
            }
        }

        var guid = MachineGuid();
        if (guid is not null) list.Add("MachineGuid=" + guid);
        return list;
    }

    /// <summary>البصمة الأساسية: معرّفات الهاردوير لو متاحة، وإلا MachineGuid، وإلا «٣ من ٤».</summary>
    public static string Stable()
    {
        var hardware = HardwareIdentifiers();
        if (hardware.Count >= 2) return Hash16("hw:" + string.Join("|", hardware));

        var guid = MachineGuid();
        return guid is not null ? Hash16("guid:" + guid) : OmitOne()[0];
    }

    /// <summary>البصمة القديمة (MachineGuid بس) — بتفضل مقبولة للتراخيص القديمة.</summary>
    public static string StableLegacy()
    {
        var guid = MachineGuid();
        return guid is not null ? Hash16("guid:" + guid) : OmitOne()[0];
    }

    /// <summary>
    /// كل البصمات المقبولة للجهاز ده: الجديدة، بصمات «٣ من ٤»، والقديمة.
    /// الترخيص بيتقبل لو اتطابق مع أي واحدة منهم — فالتراخيص القديمة لسه شغالة.
    /// </summary>
    public static IReadOnlyList<string> Candidates()
    {
        var all = new List<string> { Stable(), StableLegacy() };
        all.AddRange(OmitOne());
        all.Add(Compute());
        return all.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Hash16(string raw)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..16];
    }
}
