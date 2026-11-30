using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Penguin.Features;

/// <summary>Windows'un kaydettiği bir program açılışı: hangi dosya, en son ne zaman, kaç kez.</summary>
internal sealed record UsageEntry(string Path, DateTime LastRun, int Count);

/// <summary>
/// Programların en son ne zaman açıldığı. Windows bunu zaten "UserAssist" kaydında tutar
/// (Başlat menüsü / masaüstünden açılan programlar). Sadece OKUNUR, yönetici izni gerekmez.
/// Not: Komut satırından ya da başka bir programın başlattığı açılışlar burada görünmeyebilir;
/// bu yüzden "bilinmiyor" ile "kullanılmamış" ayrı tutulur.
/// </summary>
internal static class AppUsage
{
    private const string Root = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";

    public static List<UsageEntry> Read()
    {
        var list = new List<UsageEntry>();
        using var root = Registry.CurrentUser.OpenSubKey(Root);
        if (root is null) return list;

        object? shell = null;
        try
        {
            if (Type.GetTypeFromProgID("WScript.Shell") is { } t) shell = Activator.CreateInstance(t);
            foreach (var guid in root.GetSubKeyNames())
            {
                using var count = root.OpenSubKey(guid + @"\Count");
                if (count is null) continue;
                foreach (var name in count.GetValueNames())
                {
                    if (count.GetValue(name) is not byte[] data || data.Length < 68) continue;
                    long ft = BitConverter.ToInt64(data, 60);
                    if (ft <= 0) continue;
                    DateTime last;
                    try { last = DateTime.FromFileTimeUtc(ft).ToLocalTime(); } catch { continue; }
                    if (last.Year < 2005) continue;
                    int runs = BitConverter.ToInt32(data, 4);

                    string? path = ExpandKnownFolder(Rot13(name));
                    if (path is null) continue;
                    // Başlat menüsü kısayolu ise gösterdiği programa çevir.
                    if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && shell != null && File.Exists(path))
                        path = LeftoverScanner.ShortcutTarget(shell, path) is { Length: > 0 } target ? Environment.ExpandEnvironmentVariables(target) : path;
                    list.Add(new UsageEntry(path, last, runs));
                }
            }
        }
        catch { }
        finally { if (shell != null) Marshal.FinalReleaseComObject(shell); }
        return list;
    }

    /// <summary>Arka planda kendi kendine çalışıp "son kullanım"ı yanıltan yardımcı exe'ler.</summary>
    private static readonly string[] NoiseExe = { "unins", "uninstall", "update", "updater", "setup", "install", "crash", "helper", "elevat", "notif", "squirrel", "report", "service", "svc" };

    /// <summary>
    /// Bir programın en son ne zaman açıldığı (yaklaşık):
    ///  1) Windows'un açılış kaydı (UserAssist; gizlilik ayarı kapalıysa boş olur)
    ///  2) Programın exe dosyalarının "son erişim" zamanı (Windows tutuyorsa)
    /// İkisinin en yenisi. Hiçbiri yoksa null ("bilinmiyor").
    /// </summary>
    public static DateTime? LastUsed(IEnumerable<string> appFolders, List<UsageEntry> usage, bool lastAccessEnabled)
    {
        DateTime? best = null;
        void Consider(DateTime t) { if (t.Year > 2005 && t <= DateTime.Now.AddMinutes(5) && (best is null || t > best)) best = t; }

        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 1 };
        foreach (var folder in appFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            string f = folder.TrimEnd('\\') + "\\";
            foreach (var u in usage)
                if (u.Path.StartsWith(f, StringComparison.OrdinalIgnoreCase)) Consider(u.LastRun);

            if (!lastAccessEnabled || !Directory.Exists(folder)) continue;
            try
            {
                // Sadece klasörün kendisi ve 1 alt seviye; en fazla 40 exe (hızlı kalsın).
                foreach (var exe in new DirectoryInfo(folder).EnumerateFiles("*.exe", opts).Take(40))
                {
                    string n = exe.Name.ToLowerInvariant();
                    if (NoiseExe.Any(n.Contains)) continue;
                    Consider(exe.LastAccessTime);
                }
            }
            catch { }
        }
        return best;
    }

    /// <summary>NTFS "son erişim" zamanı güncelleniyor mu? (fsutil'in okuduğu registry değeri)</summary>
    public static bool LastAccessEnabled()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
            // 0/2: açık (2 = sistem yönetimli, açık); 1/3: kapalı
            return k?.GetValue("NtfsDisableLastAccessUpdate") is not int v || (v & 1) == 0;
        }
        catch { return false; }
    }

    private static string Rot13(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            sb.Append(c switch
            {
                >= 'a' and <= 'z' => (char)('a' + (c - 'a' + 13) % 26),
                >= 'A' and <= 'Z' => (char)('A' + (c - 'A' + 13) % 26),
                _ => c,
            });
        return sb.ToString();
    }

    /// <summary>"{6D809377-…}\Git\git-bash.exe" → "C:\Program Files\Git\git-bash.exe". Yol değilse null.</summary>
    private static string? ExpandKnownFolder(string s)
    {
        if (s.StartsWith('{') && s.IndexOf('}') is int end and > 0 && Guid.TryParse(s[1..end], out var id))
        {
            if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out IntPtr p) != 0) return null;
            try { return Marshal.PtrToStringUni(p) + s[(end + 1)..]; }
            finally { Marshal.FreeCoTaskMem(p); }
        }
        return s.Length > 2 && s[1] == ':' ? s : null; // "C:\…" gibi tam yol
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
