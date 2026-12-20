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
            var firstMac = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                .Select(n => n.GetPhysicalAddress().ToString())
                .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
            if (!string.IsNullOrWhiteSpace(firstMac)) parts.Add(firstMac!);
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
