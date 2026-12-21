using System.Security.Cryptography;
using System.Text;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>Stable per-machine fingerprint used to bind a license to one device.</summary>
public static class MachineFingerprint
{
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

        var raw = string.Join("|", parts);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..16];
    }
}
