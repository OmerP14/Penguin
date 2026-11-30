using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Penguin.Features;

/// <summary>
/// Steam ve Epic'te YÜKLÜ olan oyunların adları (sadece okuma). Bunlar "yüklü program" sayılır,
/// böylece yüklü bir oyunun klasörü asla artık adayı olmaz; listede olmayan oyunun klasörü artık sayılabilir.
/// </summary>
internal static partial class GameLibraries
{
    public static List<string> InstalledGameNames()
    {
        var names = new List<string>();
        try { names.AddRange(SteamGames()); } catch { }
        try { names.AddRange(EpicGames()); } catch { }
        return names;
    }

    // ── Steam: libraryfolders.vdf → her kütüphanede steamapps\appmanifest_*.acf ("name", "installdir") ──
    private static IEnumerable<string> SteamGames()
    {
        string? steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrEmpty(steam)) yield break;
        steam = steam.Replace('/', '\\');

        var libraries = new List<string> { steam };
        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in VdfPath().Matches(File.ReadAllText(vdf)))
                libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));

        foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                string text;
                try { text = File.ReadAllText(acf); } catch { continue; }
                if (AcfName().Match(text) is { Success: true } n) yield return n.Groups[1].Value;
                if (AcfInstallDir().Match(text) is { Success: true } d) yield return d.Groups[1].Value;
            }
        }
    }

    // ── Epic: ProgramData\Epic\EpicGamesLauncher\Data\Manifests\*.item (JSON: DisplayName, InstallLocation) ──
    private static IEnumerable<string> EpicGames()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var item in Directory.EnumerateFiles(dir, "*.item"))
        {
            string text;
            try { text = File.ReadAllText(item); } catch { continue; }
            if (EpicName().Match(text) is { Success: true } n) yield return n.Groups[1].Value;
            if (EpicLocation().Match(text) is { Success: true } l)
                yield return Path.GetFileName(l.Groups[1].Value.Replace(@"\\", @"\").TrimEnd('\\'));
        }
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")] private static partial Regex VdfPath();
    [GeneratedRegex("\"name\"\\s+\"([^\"]+)\"")] private static partial Regex AcfName();
    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"")] private static partial Regex AcfInstallDir();
    [GeneratedRegex("\"DisplayName\"\\s*:\\s*\"([^\"]+)\"")] private static partial Regex EpicName();
    [GeneratedRegex("\"InstallLocation\"\\s*:\\s*\"([^\"]+)\"")] private static partial Regex EpicLocation();
}
