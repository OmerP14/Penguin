using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Penguin.Features;

internal enum Confidence { High, Medium }

internal enum LeftoverKind { Folder, BrokenShortcut, File }

/// <summary>Listedeki grup: program artıkları, geçici dosyalar, hata raporları, önbellekler, kırık kısayollar.</summary>
internal enum JunkCategory { Program, Temp, Reports, ShaderCache, Cache, Shortcut, Screenshots, RecycleBin }

/// <summary>Bir temizlik adayı. Boyut ve son değişiklik arka planda hesaplanır.</summary>
internal sealed class Leftover
{
    public required string Path { get; init; }
    public required LeftoverKind Kind { get; init; }
    public required Confidence Confidence { get; set; }
    public required string Reason { get; set; }
    public required string Location { get; init; }       // "AppData (Roaming)" gibi okunur konum
    public JunkCategory Category { get; init; } = JunkCategory.Program;
    public bool NeedsAdmin { get; init; }
    public long Size { get; set; } = -1;                  // -1: hesaplanıyor
    public DateTime LastWrite { get; set; }
    public bool Checked { get; set; }

    /// <summary>true: klasörün KENDİSİ değil, sadece içindekiler silinir (Temp, önbellekler).</summary>
    public bool ContentsOnly { get; init; }
    /// <summary>ContentsOnly için: sadece bundan eski dosyalar (Temp: 1 gün; açık dosyalara dokunmamak için).</summary>
    public TimeSpan MinAge { get; init; }
    public string? DisplayName { get; init; }
    public bool HasExe { get; set; }
    public bool Orphan { get; init; }                     // hiçbir yüklü programla eşleşmedi
    public bool GameSaveArea { get; init; }               // LocalLow: oyun kayıtları olabilir

    /// <summary>ContentsOnly için: sadece bu uzantılar (ör. ekran görüntüleri: .png .jpg).</summary>
    public string[]? OnlyExtensions { get; init; }
    /// <summary>ContentsOnly için: alt klasörlere girme.</summary>
    public bool TopLevelOnly { get; init; }
    /// <summary>true: Çöp Kutusu'na (geri alınabilir). false: kalıcı silinir (Temp, raporlar, önbellekler).</summary>
    public bool ToRecycleBin { get; init; } = true;

    public string Name => DisplayName ?? System.IO.Path.GetFileName(Path);

    /// <summary>ContentsOnly bir öğede bu dosya silinecekler kapsamında mı?</summary>
    public bool IncludesFile(FileInfo f, DateTime cutoff)
    {
        if (MinAge != default && f.LastWriteTime > cutoff) return false;
        if (OnlyExtensions != null && !OnlyExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)) return false;
        return true;
    }
}

/// <summary>
/// Kaldırılmış programların artıklarını bulur. SADECE OKUR, hiçbir şey silmez.
///
///  1) Yüklü programlar (registry) + çalışan programlar → "sahibi olan" adların listesi
///  2) Bilinen programların artık klasörleri (KnownApps): program yüklü değilse 🟢
///  3) Taranan yerlerdeki 1. seviye klasörler: hiçbir yüklü/çalışan programla eşleşmiyorsa 🟡
///  4) Başlat menüsündeki kırık kısayollar 🟢
/// Her aday SafetyGuard'dan geçer; proje içerenler ve çalışan programların klasörleri çıkarılır.
/// </summary>
internal static class LeftoverScanner
{
    private sealed record Root(string Path, string Label, bool Admin, bool DotOnly = false, bool MediumOnly = false);

    /// <summary>Taranan ana klasörler (silmeden önce yeniden doğrulamada da kullanılır).</summary>
    public static List<string> RootPaths() => Roots().Select(r => r.Path).ToList();

    private static List<Root> Roots()
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var roots = new List<Root>
        {
            new(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AppData (Roaming)", false),
            new(local, "AppData (Local)", false),
            new(Path.Combine(local, "Programs"), "AppData (Local) › Programs", false),
            new(Path.Combine(user, "AppData", "LocalLow"), "AppData (LocalLow)", false, MediumOnly: true), // oyun kayıtları olabilir
            new(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ProgramData", true),
            new(pf, "Program Files", true),
            new(pf86, "Program Files (x86)", true),
            new(user, L.T("Kullanıcı klasörü", "User folder"), false, DotOnly: true),
        };
        return roots.Where(r => !string.IsNullOrEmpty(r.Path) && Directory.Exists(r.Path))
                    .DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public sealed record ScanResult(List<Leftover> Items, int InstalledCount, int FoldersChecked);

    /// <summary>Adayları bulur (boyutlar henüz -1). Arka plan thread'inde çağrılmalı.</summary>
    public static ScanResult Scan(CancellationToken ct)
    {
        var apps = InstalledApps.Read();
        var running = RunningProcesses();
        var matcher = new AppMatcher(apps, running.Names.Concat(ToolsOnPath()), GameLibraries.InstalledGameNames());
        var roots = Roots();
        var rootPaths = roots.Select(r => r.Path).ToList();

        var items = new List<Leftover>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // yüklü bilinen programlara ait

        // ── 2) Bilinen programlar ──
        foreach (var known in KnownApps.All)
        {
            bool installed = matcher.IsInstalled(known.InstalledIf);
            foreach (var pattern in known.Paths)
                foreach (var dir in KnownApps.Expand(pattern))
                {
                    if (installed) { owned.Add(SafetyGuard.Normalize(dir)); continue; }
                    var root = roots.FirstOrDefault(r => IsUnder(dir, r.Path));
                    var item = MakeCandidate(dir, Confidence.High, L.T($"{known.Name} artık yüklü değil", $"{known.Name} is no longer installed"),
                        root?.Label ?? Path.GetDirectoryName(dir) ?? "", root?.Admin ?? NeedsAdminPath(dir),
                        rootPaths, running.Folders);
                    if (item is null) continue;
                    if (root?.MediumOnly == true) Downgrade(item, L.T("Oyun kayıtları içerebilir", "May contain game saves"));
                    if (taken.Add(item.Path)) items.Add(item);
                }
        }

        // ── 3) Taranan yerlerdeki 1. seviye klasörler ──
        int checkedCount = 0;
        var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint };
        foreach (var root in roots)
        {
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(root.Path, "*", opts).ToList(); }
            catch { continue; }

            foreach (var dir in dirs)
            {
                if (ct.IsCancellationRequested) return new ScanResult(items, apps.Count, checkedCount);
                string name = Path.GetFileName(dir);
                if (root.DotOnly && !name.StartsWith('.')) continue;
                checkedCount++;

                string norm = SafetyGuard.Normalize(dir);
                if (taken.Contains(norm) || owned.Contains(norm)) continue;
                if (SafetyGuard.IsProtectedName(name)) continue;
                if (rootPaths.Any(r => SafetyGuard.Normalize(r).Equals(norm, StringComparison.OrdinalIgnoreCase))) continue; // ör. Local\Programs
                if (matcher.Match(name) is not null) continue;           // bir yüklü/çalışan programa ait
                if (MatchesInstallFolder(norm, apps)) continue;          // bir programın kurulum yeri / içinde

                var item = MakeCandidate(dir, Confidence.Medium, L.T("Hiçbir yüklü programla eşleşmedi", "Doesn't match any installed program"),
                    root.Label, root.Admin, rootPaths, running.Folders, orphan: true, gameSaveArea: root.MediumOnly);
                if (item is null) continue;
                if (root.MediumOnly) item.Reason = L.T("Hiçbir yüklü programla eşleşmedi; oyun kayıtları içerebilir", "Doesn't match any installed program; may contain game saves");
                if (taken.Add(item.Path)) items.Add(item);
            }
        }

        // ── 4) Kırık kısayollar ──
        if (!ct.IsCancellationRequested)
            foreach (var lnk in BrokenShortcuts())
                if (taken.Add(lnk.Path)) items.Add(lnk);

        // ── 5) Geçici dosyalar, hata raporları, önbellekler ──
        if (!ct.IsCancellationRequested)
            foreach (var junk in JunkLocations.Find())
                if (taken.Add(junk.Path)) items.Add(junk);
        if (!ct.IsCancellationRequested && JunkLocations.RecycleBinItem() is { } bin)
            items.Add(bin);

        return new ScanResult(items, apps.Count, checkedCount);
    }

    /// <summary>
    /// Boyutlar ölçüldükten sonra: sahipsiz, içinde program olmayan ve uzun süredir dokunulmamış
    /// klasörleri 🟢 yap (30 gün; oyun kayıtlarının olabileceği LocalLow için 90 gün).
    /// </summary>
    public static void PromoteOldOrphans(IEnumerable<Leftover> items)
    {
        var now = DateTime.Now;
        foreach (var i in items)
        {
            if (i.Category != JunkCategory.Program || !i.Orphan || i.Confidence != Confidence.Medium || i.HasExe)
                continue;
            if (i.LastWrite == DateTime.MinValue) continue;
            int days = (int)(now - i.LastWrite).TotalDays;
            int need = i.GameSaveArea ? 90 : 30;
            if (days < need) continue;
            i.Confidence = Confidence.High;
            i.Checked = true;
            i.Reason = L.T($"Hiçbir yüklü programa ait değil ve {days} gündür dokunulmamış", $"Not owned by any installed program and untouched for {days} days");
        }
    }

    /// <summary>Ortak güvenlik süzgeci. Geçemezse null.</summary>
    private static Leftover? MakeCandidate(string dir, Confidence conf, string reason, string location, bool admin,
        List<string> rootPaths, HashSet<string> runningFolders, bool orphan = false, bool gameSaveArea = false)
    {
        if (!SafetyGuard.IsSafeCandidatePath(dir, rootPaths)) return null;
        if (SafetyGuard.IsProtectedName(Path.GetFileName(dir))) return null;
        string norm = SafetyGuard.Normalize(dir);
        if (runningFolders.Any(f => IsUnder(f, norm))) return null;     // çalışan bir program buradan çalışıyor
        if (SafetyGuard.ContainsProject(norm)) return null;             // proje koruması

        var item = new Leftover
        {
            Path = norm, Kind = LeftoverKind.Folder, Confidence = conf, Reason = reason,
            Location = location, NeedsAdmin = admin, Checked = conf == Confidence.High,
            Orphan = orphan, GameSaveArea = gameSaveArea,
        };
        item.HasExe = SafetyGuard.ContainsExecutable(norm);
        // Bilinen programlar (KnownApps) elle seçilmiş ve hep kaldırma kaydı bırakan programlardır:
        // kayıt yoksa gerçekten kaldırılmıştır, içerideki .exe'ler eski güncelleyici/yardımcı kalıntılarıdır.
        // (Çalışan bir program buradan çalışıyor olsaydı yukarıda zaten elenirdi.)
        if (conf == Confidence.High && item.HasExe)
            item.Reason += L.T(". İçinde eski program dosyaları da var", ". It also contains old program files");
        return item;
    }

    private static void Downgrade(Leftover item, string why)
    {
        item.Confidence = Confidence.Medium;
        item.Checked = false;
        item.Reason += ". " + why;
    }

    /// <summary>Klasör, bir yüklü programın kurulum yeri mi, onun içinde mi, ya da onu içeriyor mu?</summary>
    private static bool MatchesInstallFolder(string dir, List<InstalledApp> apps)
    {
        foreach (var a in apps)
        {
            foreach (var loc in new[] { a.InstallLocation, InstalledApps.ExeFolder(a.DisplayIcon), InstalledApps.ExeFolder(a.UninstallString) })
            {
                if (string.IsNullOrEmpty(loc)) continue;
                string l;
                try { l = SafetyGuard.Normalize(loc); } catch { continue; }
                if (IsUnder(l, dir) || IsUnder(dir, l)) return true;
            }
        }
        return false;
    }

    internal static bool IsUnder(string path, string folder)
    {
        try
        {
            string p = SafetyGuard.Normalize(path), f = SafetyGuard.Normalize(folder);
            return p.Equals(f, StringComparison.OrdinalIgnoreCase) || p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static bool NeedsAdminPath(string path)
    {
        string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return IsUnder(path, pd) || IsUnder(path, pf) || (!string.IsNullOrEmpty(pf86) && IsUnder(path, pf86));
    }

    // ───────────── Boyut ─────────────

    /// <summary>
    /// Klasörün toplam boyutu ve en son değişen dosyanın tarihi. Erişilemeyenler atlanır.
    /// minAge verilirse sadece ondan eski dosyalar sayılır (Temp için: silinecek olan kadar).
    /// </summary>
    /// <summary>Öğenin kendi kurallarıyla ölçer (yaş, uzantı, sadece üst seviye).</summary>
    public static (long Size, DateTime LastWrite) Measure(Leftover item, CancellationToken ct)
    {
        if (item.OnlyExtensions is null && !item.TopLevelOnly)
            return Measure(item.Path, ct, item.MinAge);

        long size = 0;
        DateTime last = DateTime.MinValue;
        DateTime cutoff = DateTime.Now - item.MinAge;
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = !item.TopLevelOnly, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            foreach (var f in new DirectoryInfo(item.Path).EnumerateFiles("*", opts))
            {
                if (ct.IsCancellationRequested) break;
                if (!item.IncludesFile(f, cutoff)) continue;
                size += f.Length;
                if (f.LastWriteTime > last) last = f.LastWriteTime;
            }
        }
        catch { }
        return (size, last);
    }

    public static (long Size, DateTime LastWrite) Measure(string path, CancellationToken ct, TimeSpan minAge = default)
    {
        try
        {
            if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                return (fi.Length, fi.LastWriteTime);
            }
        }
        catch { return (0, DateTime.MinValue); }

        long size = 0;
        DateTime last = DateTime.MinValue;
        DateTime cutoff = DateTime.Now - minAge;
        if (minAge == default) { try { last = Directory.GetLastWriteTime(path); } catch { } }
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", opts))
            {
                if (ct.IsCancellationRequested) break;
                if (minAge != default && f.LastWriteTime > cutoff) continue;
                size += f.Length;
                if (f.LastWriteTime > last) last = f.LastWriteTime;
            }
        }
        catch { /* erişilemedi */ }
        return (size, last);
    }

    // ───────────── Kırık kısayollar ─────────────

    private static List<Leftover> BrokenShortcuts()
    {
        var result = new List<Leftover>();
        var dirs = new[]
        {
            (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"), false),
            (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"), true),
        };

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return result;
        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType)!;
            foreach (var (dir, admin) in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };
                foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", opts))
                {
                    string? target = ShortcutTarget(shell, lnk);
                    if (string.IsNullOrWhiteSpace(target)) continue;                 // MSI "reklam" kısayolu vb.
                    target = Environment.ExpandEnvironmentVariables(target);
                    if (!Path.IsPathFullyQualified(target) || target.StartsWith(@"\\")) continue; // ağ yolu: dokunma
                    string? drive = Path.GetPathRoot(target);
                    if (drive is null || !Directory.Exists(drive)) continue;          // takılı olmayan disk: kırık sayma
                    if (File.Exists(target) || Directory.Exists(target)) continue;

                    var fi = new FileInfo(lnk);
                    result.Add(new Leftover
                    {
                        Path = lnk, Kind = LeftoverKind.BrokenShortcut, Category = JunkCategory.Shortcut, Confidence = Confidence.High,
                        Reason = L.T("Gösterdiği program artık yok: ", "The program it points to is gone: ") + target,
                        Location = L.T("Başlat menüsü", "Start menu"), NeedsAdmin = admin, Checked = true,
                        Size = fi.Length, LastWrite = fi.LastWriteTime,
                    });
                }
            }
        }
        catch { /* COM yok: kısayolları atla */ }
        finally
        {
            if (shell != null) Marshal.FinalReleaseComObject(shell);
        }
        return result;
    }

    internal static string? ShortcutTarget(object shell, string lnk)
    {
        object? sc = null;
        try
        {
            sc = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            return sc?.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
        }
        catch { return null; }
        finally
        {
            if (sc != null) Marshal.FinalReleaseComObject(sc);
        }
    }

    /// <summary>
    /// PATH'teki programların adları (uv, node, git…). Kaldırma kaydı olmayan komut satırı araçları
    /// böylece "yüklü" sayılır ve klasörleri aday olmaz. Windows klasörleri atlanır.
    /// </summary>
    private static IEnumerable<string> ToolsOnPath()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string d = Environment.ExpandEnvironmentVariables(dir.Trim());
                if (!Path.IsPathFullyQualified(d) || d.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(d))
                    continue;
                foreach (var exe in Directory.EnumerateFiles(d, "*.exe").Take(300))
                    names.Add(Path.GetFileNameWithoutExtension(exe));
            }
            catch { }
        }
        return names;
    }

    // ───────────── Çalışan programlar ─────────────

    internal sealed record Running(HashSet<string> Names, HashSet<string> Folders);

    internal static Running RunningProcesses()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                names.Add(p.ProcessName);
                IntPtr h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, p.Id);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new StringBuilder(1024);
                        int len = sb.Capacity;
                        if (QueryFullProcessImageName(h, 0, sb, ref len) && Path.GetDirectoryName(sb.ToString()) is { } d)
                            folders.Add(d);
                    }
                    finally { CloseHandle(h); }
                }
            }
            catch { }
            finally { p.Dispose(); }
        }
        return new Running(names, folders);
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);
}

/// <summary>
/// Klasör adı ↔ yüklü/çalışan program eşleştirmesi. Büyük-küçük harf, boşluk ve noktalama duyarsız.
/// Şüphede "eşleşti" der (yanlış pozitif yerine yanlış negatif: daha güvenli).
/// </summary>
internal sealed class AppMatcher
{
    private static readonly HashSet<string> Generic = new(StringComparer.Ordinal)
    {
        "microsoft", "windows", "update", "updates", "runtime", "redistributable", "tools", "tool", "version",
        "edition", "setup", "installer", "driver", "drivers", "software", "corporation", "company", "program",
        "programs", "files", "application", "apps", "service", "services", "client", "desktop", "launcher",
        "helper", "plugin", "plugins", "package", "system", "inc", "llc", "ltd", "gmbh", "corp", "technologies",
        "games", "game", "online", "media", "player", "manager", "center", "centre", "support", "common", "shared",
        "framework", "development", "data", "user", "local", "the", "and", "for", "with", "free", "home", "pro",
        "professional", "standard", "64bit", "32bit", "x64", "x86", "build", "release", "beta", "preview",
    };

    private readonly HashSet<string> _exact = new(StringComparer.Ordinal);
    private readonly List<string> _tokens = new();      // uzunluk ≥ 4
    private readonly List<string> _appNames = new();    // normalleştirilmiş ad + yayıncı (IsInstalled için)

    public AppMatcher(List<InstalledApp> apps, IEnumerable<string> runningNames, IEnumerable<string>? gameNames = null)
    {
        // Steam/Epic oyunları: kaldırma kaydı olmasa da yüklü sayılır (ad + kurulum klasörü adı).
        foreach (var g in gameNames ?? Enumerable.Empty<string>())
        {
            AddPhrase(g);
            _appNames.Add(Norm(g) + "|");
        }
        foreach (var a in apps)
        {
            AddPhrase(a.Name);
            AddPhrase(a.Publisher);
            _appNames.Add(Norm(a.Name) + "|" + Norm(a.Publisher ?? ""));
            foreach (var loc in new[] { a.InstallLocation, InstalledApps.ExeFolder(a.DisplayIcon), InstalledApps.ExeFolder(a.UninstallString) })
                AddPathSegments(loc);
        }
        foreach (var n in runningNames)
            AddToken(Norm(n));
    }

    /// <summary>Bilinen bir programın yüklü olup olmadığı: kelimelerden biri bir program adında/yayıncısında geçiyor mu?</summary>
    public bool IsInstalled(string[] words)
    {
        foreach (var w in words)
        {
            string n = Norm(w);
            if (n.Length == 0) continue;
            foreach (var app in _appNames)
                if (app.Contains(n, StringComparison.Ordinal))
                    return true;
        }
        return false;
    }

    /// <summary>Klasör adı bir programla eşleşiyorsa eşleşen kelimeyi döndürür, yoksa null.</summary>
    public string? Match(string folderName)
    {
        string f = Norm(folderName.TrimStart('.'));
        if (f.Length == 0) return "";
        if (_exact.Contains(f)) return f;
        foreach (var t in _tokens)
        {
            if (f.Contains(t, StringComparison.Ordinal)) return t;              // "python312" ⊃ "python"
            if (f.Length >= 4 && t.Contains(f, StringComparison.Ordinal)) return t; // "code" ⊂ "visualstudiocode"
        }
        return null;
    }

    private void AddPhrase(string? phrase)
    {
        if (string.IsNullOrWhiteSpace(phrase)) return;
        AddToken(Norm(phrase));
        foreach (var word in phrase.Split(new[] { ' ', '-', '_', '.', ',', '(', ')', '/', '\\', '+' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string w = Norm(word);
            if (w.Length < 3 || Generic.Contains(w) || w.All(char.IsDigit)) continue;
            AddToken(w);
        }
    }

    private void AddPathSegments(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        foreach (var seg in path.Split('\\', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            string s = Norm(seg);
            if (s.Length < 3 || Generic.Contains(s) || s is "programfiles" or "programfilesx86" or "programdata" or "appdata"
                or "roaming" or "users" or "bin" or "commonfiles" or "current" or "app") continue;
            AddToken(s);
        }
    }

    private void AddToken(string t)
    {
        if (t.Length == 0) return;
        _exact.Add(t);
        if (t.Length >= 4 && !Generic.Contains(t)) _tokens.Add(t);
    }

    /// <summary>Sadece harf ve rakam, küçük harf, Türkçe I/İ/ı → i.</summary>
    public static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (!char.IsLetterOrDigit(c)) continue;
            sb.Append(c is 'I' or 'İ' or 'ı' ? 'i' : char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
