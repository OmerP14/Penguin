using System.Globalization;
using Microsoft.Win32;

namespace Penguin.Features;

internal sealed record InstalledApp(
    string Name,
    string? Publisher,
    string? InstallLocation,
    string? UninstallString,
    string? DisplayIcon,
    DateTime? InstallDate,
    long EstimatedSizeKb,
    bool IsSystemComponent,
    string RegistryKey)
{
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
    public string SubKey { get; init; } = "";
    public string? Version { get; init; }

    /// <summary>Kaldırma kaydı hâlâ duruyor mu? (Kaldırıcı bitti mi diye bakmak için.)</summary>
    public bool StillInstalled()
    {
        try
        {
            using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(Hive, View);
            using var k = root.OpenSubKey(InstalledApps.UninstallPath + "\\" + SubKey);
            return k != null;
        }
        catch { return true; }
    }
}

/// <summary>
/// Registry'deki kaldırma kayıtlarından yüklü programları okur (sadece okuma).
/// HKLM 64/32 bit + HKCU. Windows bileşenleri de okunur (eşleştirmede işe yarar),
/// <see cref="InstalledApp.IsSystemComponent"/> ile ayırt edilir.
/// </summary>
internal static class InstalledApps
{
    internal const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<InstalledApp> Read()
    {
        var list = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ReadHive(RegistryHive.LocalMachine, RegistryView.Registry64, list, seen);
        ReadHive(RegistryHive.LocalMachine, RegistryView.Registry32, list, seen);
        ReadHive(RegistryHive.CurrentUser, RegistryView.Registry64, list, seen);
        ReadHive(RegistryHive.CurrentUser, RegistryView.Registry32, list, seen);
        return list;
    }

    private static void ReadHive(RegistryHive hive, RegistryView view, List<InstalledApp> list, HashSet<string> seen)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = root.OpenSubKey(UninstallPath);
            if (uninstall is null)
                return;

            foreach (var subName in uninstall.GetSubKeyNames())
            {
                try
                {
                    using var key = uninstall.OpenSubKey(subName);
                    if (key?.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name))
                        continue;

                    string id = $"{hive}\\{subName}";
                    if (!seen.Add(id))
                        continue; // HKCU 64/32 aynı yeri gösterir

                    // Windows bileşeni / başka bir ürünün alt parçası / güncelleme kaydı → kullanıcıya gösterilmez.
                    bool system = key.GetValue("SystemComponent") is int sc && sc == 1
                                  || key.GetValue("ParentKeyName") is string
                                  || key.GetValue("ParentDisplayName") is string
                                  || key.GetValue("ReleaseType") is string;

                    list.Add(new InstalledApp(
                        name.Trim(),
                        (key.GetValue("Publisher") as string)?.Trim(),
                        CleanPath(key.GetValue("InstallLocation") as string),
                        key.GetValue("UninstallString") as string,
                        key.GetValue("DisplayIcon") as string,
                        ParseDate(key.GetValue("InstallDate") as string),
                        key.GetValue("EstimatedSize") is int kb ? kb : 0,
                        system,
                        $@"{(hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU")}{UninstallPath}{subName}")
                    {
                        Hive = hive, View = view, SubKey = subName,
                        Version = key.GetValue("DisplayVersion") as string,
                    });
                }
                catch { /* okunamayan kayıt: atla */ }
            }
        }
        catch { /* hive açılamadı: atla */ }
    }

    private static string? CleanPath(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return null;
        return p.Trim().Trim('"').TrimEnd('\\');
    }

    private static DateTime? ParseDate(string? s) =>
        s != null && DateTime.TryParseExact(s.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;

    /// <summary>"\"C:\x\app.exe\",0" veya "C:\x\unins000.exe /S" → "C:\x". Bulunamazsa null.</summary>
    public static string? ExeFolder(string? commandOrIcon)
    {
        if (string.IsNullOrWhiteSpace(commandOrIcon)) return null;
        string s = commandOrIcon.Trim();
        string path;
        if (s.StartsWith('"'))
        {
            int end = s.IndexOf('"', 1);
            path = end > 1 ? s[1..end] : s.Trim('"');
        }
        else
        {
            int exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            path = exe > 0 ? s[..(exe + 4)] : s.Split(',')[0];
        }
        if (path.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            path = Environment.ExpandEnvironmentVariables(path);
            return Path.IsPathFullyQualified(path) ? Path.GetDirectoryName(path) : null;
        }
        catch { return null; }
    }
}
