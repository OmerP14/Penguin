using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace Penguin.Features;

/// <summary>Penguin'in kaldırıcısı olmayan bir programı kaldırma planı.</summary>
internal sealed record ForcePlan(string? Folder, long FolderSize, List<string> Shortcuts, bool NeedsAdmin, string? Refusal);

/// <summary>
/// Kaldırıcısı olmayan (ya da çalışmayan) programları Penguin'in kendisinin kaldırması. Sıkı kurallar:
///  - Klasör sadece Program Files / Program Files (x86) / AppData altındaysa ve en az bir seviye içerideyse.
///  - Başka bir yüklü programın klasörünü içermemeli (ortak "Adobe" gibi klasörler silinmez),
///    proje içermemeli, şu an çalışan bir program kullanmamalı, korunan bir ad olmamalı.
///  - Klasör Çöp Kutusu'na gider (geri alınabilir); Başlat menüsünde ona giden kısayollar da.
///  - Programın kendi kaldırma kaydı, YEDEĞİ alınarak silinir (%APPDATA%\Penguin\yedek\*.reg).
///    Bu, "registry temizliği yapılmaz" kuralının tek ve dar istisnasıdır.
/// Yönetici izni gerekiyorsa her şey kısa ömürlü yardımcı süreçte, orada SIFIRDAN yeniden doğrulanarak yapılır.
/// </summary>
internal static class ForceRemover
{
    /// <summary>Kaldırıcı dosyası gerçekten var mı? (MSI kaldırmaları her zaman var sayılır.)</summary>
    public static bool HasUninstaller(InstalledApp app)
    {
        if (string.IsNullOrWhiteSpace(app.UninstallString)) return false;
        string cmd = app.UninstallString.Trim();
        if (cmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) return true;
        string exe;
        if (cmd.StartsWith('"')) { int e = cmd.IndexOf('"', 1); exe = e > 1 ? cmd[1..e] : cmd.Trim('"'); }
        else { int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); exe = i > 0 ? cmd[..(i + 4)] : cmd; }
        try { return File.Exists(Environment.ExpandEnvironmentVariables(exe)); } catch { return false; }
    }

    private static List<string> AllowedRoots()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(local, "Programs"),
            local,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        }.Where(p => !string.IsNullOrEmpty(p)).Select(SafetyGuard.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Ne silineceğini hesaplar ve güvenlik kurallarını uygular. Refusal != null ise yapılmaz.</summary>
    public static ForcePlan Plan(InstalledApp app)
    {
        string? folder = app.InstallLocation;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            folder = InstalledApps.ExeFolder(app.DisplayIcon);
        var shortcuts = new List<string>();

        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return new ForcePlan(null, 0, shortcuts, app.Hive == RegistryHive.LocalMachine, null); // klasör yok: sadece kayıt

        string norm;
        try { norm = SafetyGuard.Normalize(folder); } catch { return Refuse(L.T("klasör yolu okunamadı", "the folder path couldn't be read")); }

        var roots = AllowedRoots();
        string? parentRoot = roots.FirstOrDefault(r => LeftoverScanner.IsUnder(norm, r) && !norm.Equals(r, StringComparison.OrdinalIgnoreCase));
        if (parentRoot is null) return Refuse(L.T("program güvenli bir konumda değil (Program Files ya da AppData dışında)", "the program isn't in a safe location (outside Program Files or AppData)"));
        if (!SafetyGuard.IsSafeCandidatePath(norm, roots)) return Refuse(L.T("korunan bir konum", "it's a protected location"));
        if (SafetyGuard.IsProtectedName(Path.GetFileName(norm))) return Refuse(L.T("korunan bir klasör adı", "it's a protected folder name"));
        if (SafetyGuard.ContainsProject(norm)) return Refuse(L.T("klasörde bir proje var", "the folder contains a project"));
        if (LeftoverScanner.RunningProcesses().Folders.Any(f => LeftoverScanner.IsUnder(f, norm)))
            return Refuse(L.T("program şu an çalışıyor; önce kapat", "the program is running right now; close it first"));

        // Ortak klasör koruması: başka bir yüklü programın klasörü bunun içinde ya da aynısıysa silme.
        foreach (var other in InstalledApps.Read())
        {
            if (other.SubKey == app.SubKey && other.Hive == app.Hive) continue;
            foreach (var loc in new[] { other.InstallLocation, InstalledApps.ExeFolder(other.DisplayIcon) })
            {
                if (string.IsNullOrWhiteSpace(loc)) continue;
                string o;
                try { o = SafetyGuard.Normalize(loc); } catch { continue; }
                if (LeftoverScanner.IsUnder(o, norm))
                    return Refuse(L.T($"klasör başka bir programla ortak (\"{other.Name}\")", $"the folder is shared with another program (\"{other.Name}\")"));
            }
        }

        shortcuts.AddRange(ShortcutsInto(norm));
        long size = LeftoverScanner.Measure(norm, CancellationToken.None).Size;
        bool admin = app.Hive == RegistryHive.LocalMachine || !IsUserWritable(norm);
        return new ForcePlan(norm, size, shortcuts, admin, null);

        ForcePlan Refuse(string why) => new(null, 0, shortcuts, false, why);
    }

    private static bool IsUserWritable(string path)
    {
        string user = SafetyGuard.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return LeftoverScanner.IsUnder(path, user);
    }

    /// <summary>Başlat menüsünde (kullanıcı + ortak) bu klasördeki bir dosyayı gösteren kısayollar.</summary>
    private static IEnumerable<string> ShortcutsInto(string folder)
    {
        var result = new List<string>();
        var dirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
        };
        if (Type.GetTypeFromProgID("WScript.Shell") is not { } t) return result;
        object shell = Activator.CreateInstance(t)!;
        try
        {
            foreach (var d in dirs.Where(Directory.Exists))
                foreach (var lnk in Directory.EnumerateFiles(d, "*.lnk", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
                    if (LeftoverScanner.ShortcutTarget(shell, lnk) is { Length: > 0 } target
                        && LeftoverScanner.IsUnder(Environment.ExpandEnvironmentVariables(target), folder))
                        result.Add(lnk);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
        return result;
    }

    // ───────────── Uygulama ─────────────

    /// <summary>Planı uygular (yönetici gerekiyorsa UAC ile yardımcıda). true: program artık yüklü görünmüyor.</summary>
    public static bool Remove(InstalledApp app, ForcePlan plan, out bool denied)
    {
        denied = false;
        if (plan.Refusal != null) return false;
        if (!plan.NeedsAdmin) return RemoveCore(app.Hive, app.View, app.SubKey);

        string dir = Path.Combine(Path.GetTempPath(), "Penguin");
        Directory.CreateDirectory(dir);
        string job = Path.Combine(dir, $"kaldir-{Guid.NewGuid():N}.json");
        File.WriteAllText(job, JsonSerializer.Serialize(new[] { app.Hive.ToString(), app.View.ToString(), app.SubKey }, CleanJson.Default.StringArray));
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--kaldir-yonetici \"{job}\"")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            })!;
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { denied = true; return false; }
        finally { try { File.Delete(job); } catch { } }
    }

    /// <summary>Yönetici yardımcısının giriş noktası: kaydı KENDİSİ okur, planı KENDİSİ yeniden hesaplar.</summary>
    public static int ElevatedMain(string jobFile)
    {
        try
        {
            string dir = SafetyGuard.Normalize(Path.Combine(Path.GetTempPath(), "Penguin"));
            string job = SafetyGuard.Normalize(jobFile);
            if (!LeftoverScanner.IsUnder(job, dir) || !job.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || SafeFile.HasLinkInPath(job)) return 2;
            var parts = JsonSerializer.Deserialize(File.ReadAllText(job), CleanJson.Default.StringArray);
            if (parts is not { Length: 3 }) return 2;
            if (!Enum.TryParse(parts[0], out RegistryHive hive) || !Enum.TryParse(parts[1], out RegistryView view)) return 2;
            if (string.IsNullOrWhiteSpace(parts[2]) || parts[2].Contains('\\') || parts[2].Contains('/') || parts[2].Contains("..")) return 2; // sadece Uninstall altındaki tek bir anahtar
            return RemoveCore(hive, view, parts[2]) ? 0 : 1;
        }
        catch { return 1; }
    }

    private static bool RemoveCore(RegistryHive hive, RegistryView view, string subKey)
    {
        // Kaydı yeniden oku: listeye ya da çağırana güvenme.
        var app = InstalledApps.Read().FirstOrDefault(a => a.Hive == hive && a.SubKey == subKey);
        if (app is null) return true; // zaten yok
        var plan = Plan(app);
        if (plan.Refusal != null) { Cleaner.Log($"Kaldırma   {app.Name}: Penguin kaldırmadı ({plan.Refusal})"); return false; }

        Cleaner.Log($"Kaldırma   {app.Name}: kaldırıcısı olmadığı için Penguin kaldırıyor");
        if (plan.Folder != null)
        {
            if (!RecycleBin(new[] { plan.Folder }) || Directory.Exists(plan.Folder))
            {
                Cleaner.Log($"Kaldırma   {app.Name}: klasör taşınamadı (kullanımda olabilir) — kayıt silinmedi");
                return false;
            }
            Cleaner.Log($"Çöp Kutusu  {Cleaner.Format(plan.FolderSize),10}  {plan.Folder}");
        }
        if (plan.Shortcuts.Count > 0 && RecycleBin(plan.Shortcuts))
            foreach (var s in plan.Shortcuts) Cleaner.Log($"Çöp Kutusu              {s}");

        // Kaldırma kaydı: önce yedek, sonra sil.
        // Yedek .reg dosyasını Penguin kendisi yazar (reg.exe yok); yönetici olarak kullanıcının klasörüne
        // sadece SafeFile ile, bağlantı/junction tuzaklarını kontrol ederek.
        string backupDir = Path.Combine(Settings.Folder, "yedek");
        if (SafeFile.HasLinkInPath(backupDir)) { Cleaner.Log($"Kaldırma   {app.Name}: yedek klasörü bir bağlantı — kayıt silinmedi"); return false; }
        Directory.CreateDirectory(backupDir);
        string safeName = string.Concat(app.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (safeName.Length > 80) safeName = safeName[..80];
        string backup = Path.Combine(backupDir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{safeName}.reg");
        string keyPath = InstalledApps.UninstallPath + "\\" + subKey;

        using (var root = RegistryKey.OpenBaseKey(hive, view))
        {
            using (var key = root.OpenSubKey(keyPath))
            {
                if (key is null) return true; // zaten yok
                string text = RegExport.Export(key, $@"{(hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER")}\{keyPath}");
                if (!SafeFile.WriteNew(backup, System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes(text)).ToArray()))
                {
                    Cleaner.Log($"Kaldırma   {app.Name}: kayıt yedeği alınamadı — kayıt silinmedi");
                    return false;
                }
            }
            root.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
        Cleaner.Log($"Kaldırma   {app.Name}: kaldırma kaydı silindi (yedek: {backup})");
        return true;
    }

    private static bool RecycleBin(IReadOnlyList<string> paths)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var p in paths) sb.Append(p).Append('\0');
        sb.Append('\0');
        var op = new SHFILEOPSTRUCT { wFunc = 0x3, pFrom = sb.ToString(), fFlags = 0x4 | 0x10 | 0x40 | 0x400 | 0x200 };
        return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}

/// <summary>Bir kayıt anahtarını, regedit'in açabileceği .reg metnine (sürüm 5.00) çevirir. Sadece okur.</summary>
internal static class RegExport
{
    public static string Export(RegistryKey key, string fullName)
    {
        var sb = new System.Text.StringBuilder("Windows Registry Editor Version 5.00\r\n\r\n");
        Write(sb, key, fullName, 0);
        return sb.ToString();
    }

    private static void Write(System.Text.StringBuilder sb, RegistryKey key, string name, int depth)
    {
        if (depth > 32) return;
        sb.Append('[').Append(name).Append("]\r\n");
        foreach (var v in key.GetValueNames())
        {
            sb.Append(v.Length == 0 ? "@" : $"\"{Esc(v)}\"").Append('=');
            object? val = key.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            switch (key.GetValueKind(v), val)
            {
                case (RegistryValueKind.String, string s) when s.Contains('\r') || s.Contains('\n'): Hex(sb, "hex(1)", System.Text.Encoding.Unicode.GetBytes(s + "\0")); break;
                case (RegistryValueKind.String, string s): sb.Append('"').Append(Esc(s)).Append('"'); break;
                case (RegistryValueKind.DWord, int d): sb.Append("dword:").Append(((uint)d).ToString("x8")); break;
                case (RegistryValueKind.QWord, long q): Hex(sb, "hex(b)", BitConverter.GetBytes(q)); break;
                case (RegistryValueKind.ExpandString, string s): Hex(sb, "hex(2)", System.Text.Encoding.Unicode.GetBytes(s + "\0")); break;
                case (RegistryValueKind.MultiString, string[] m): Hex(sb, "hex(7)", System.Text.Encoding.Unicode.GetBytes(string.Concat(m.Select(x => x + "\0")) + "\0")); break;
                case (_, byte[] b): Hex(sb, "hex", b); break;
                default: Hex(sb, "hex(0)", Array.Empty<byte>()); break;
            }
            sb.Append("\r\n");
        }
        sb.Append("\r\n");
        foreach (var sub in key.GetSubKeyNames())
        {
            using var k = key.OpenSubKey(sub);
            if (k != null) Write(sb, k, name + "\\" + sub, depth + 1);
        }
    }

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "");
    private static void Hex(System.Text.StringBuilder sb, string tag, byte[] b) => sb.Append(tag).Append(':').Append(string.Join(",", b.Select(x => x.ToString("x2"))));
}
