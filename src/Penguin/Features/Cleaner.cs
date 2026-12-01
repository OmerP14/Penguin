using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Penguin.Features;

internal sealed record CleanResult(long FreedBytes, int Done, int Skipped, int Denied);

/// <summary>
/// Temizliği yapan tek yer. KURALLAR (PLAN.md bölüm 5):
///  - Sadece kullanıcının onayladığı öğeler.
///  - Her öğe silinmeden hemen önce SIFIRDAN yeniden doğrulanır (taramaya güvenilmez).
///  - Program artıkları, kısayollar ve ekran görüntüleri → Çöp Kutusu (geri alınabilir).
///    Temp / raporlar / önbellekler → kalıcı (zaten çöp). Çöp konumlarının KENDİSİ asla silinmez.
///  - Kilitli / kullanımdaki dosyalar sessizce atlanır, program çökmez.
///  - Yönetici izni gerekenler ayrı, kısa ömürlü bir yardımcı süreçte (UAC) yapılır; o süreç de
///    her yolu kendisi yeniden doğrular, kendisine verilen listeye güvenmez.
///  - Her işlem %APPDATA%\Penguin\log.txt dosyasına yazılır.
/// </summary>
internal static class Cleaner
{
    public static string LogPath => Path.Combine(Settings.Folder, "log.txt");
    private static readonly object LogLock = new();

    // ───────────── Normal (izinsiz) temizlik ─────────────

    /// <summary>Verilen öğeleri temizler. Arka plan thread'inde çağrılmalı.</summary>
    public static CleanResult Run(IReadOnlyList<Leftover> items, CancellationToken ct)
    {
        long freed = 0;
        int done = 0, skipped = 0;
        Log($"── Temizlik başladı ({items.Count} öğe) ──");

        // Önce Geri Dönüşüm Kutusu (seçildiyse), sonra diğerleri (onlar oraya taşınacak).
        foreach (var item in items.OrderBy(i => i.Category == JunkCategory.RecycleBin ? 0 : 1))
        {
            if (ct.IsCancellationRequested) break;
            var r = CleanOne(item.Path);
            freed += r.Freed;
            if (r.Ok) done++; else skipped++;
        }

        Log($"── Bitti: {done} öğe, {Format(freed)} temizlendi, {skipped} atlandı ──");
        return new CleanResult(freed, done, skipped, 0);
    }

    private readonly record struct One(bool Ok, long Freed);

    /// <summary>Tek bir yolu, kendi kurallarını yeniden bularak temizler.</summary>
    private static One CleanOne(string path)
    {
        try
        {
            if (path == JunkLocations.RecycleBinPath)
                return EmptyRecycleBin();

            // 1) Bilinen bir çöp konumu mu? (Temp, raporlar, önbellekler, ekran görüntüleri, MEMORY.DMP)
            if (JunkLocations.Lookup(path) is { } junk)
                return junk.Kind == LeftoverKind.File ? DeleteSingleFile(junk.Path) : CleanContents(junk);

            // 2) Başlat menüsündeki kırık kısayol mu?
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                return IsStillBrokenShortcut(path) ? Recycle(path, new FileInfo(path).Length) : Skip(path, "kısayol artık kırık değil / beklenen yerde değil");

            // 3) Program artığı klasör mü?
            string? why = ValidateLeftoverFolder(path);
            if (why != null) return Skip(path, why);
            long size = LeftoverScanner.Measure(path, CancellationToken.None).Size;
            return Recycle(path, size);
        }
        catch (Exception ex)
        {
            return Skip(path, ex.Message);
        }
    }

    /// <summary>Program artığı klasörü için tüm güvenlik kuralları. Geçerse null, geçmezse sebep.</summary>
    private static string? ValidateLeftoverFolder(string path)
    {
        if (!Directory.Exists(path)) return "klasör artık yok";
        var roots = LeftoverScanner.RootPaths();
        if (!SafetyGuard.IsSafeCandidatePath(path, roots)) return "korunan konum";
        if (SafetyGuard.IsProtectedName(Path.GetFileName(path))) return "korunan ad";

        // Ya bir tarama kökünün doğrudan çocuğu ya da bilinen bir programın artık yolu olmalı.
        string norm = SafetyGuard.Normalize(path);
        string parent = Path.GetDirectoryName(norm) ?? "";
        bool directChild = roots.Any(r => SafetyGuard.Normalize(r).Equals(parent, StringComparison.OrdinalIgnoreCase));
        bool knownPath = KnownApps.All.SelectMany(k => k.Paths).SelectMany(KnownApps.Expand)
            .Any(p => SafetyGuard.Normalize(p).Equals(norm, StringComparison.OrdinalIgnoreCase));
        if (!directChild && !knownPath) return "beklenen bir konumda değil";

        if (SafetyGuard.ContainsProject(norm)) return "içinde proje var";
        if (LeftoverScanner.RunningProcesses().Folders.Any(f => LeftoverScanner.IsUnder(f, norm))) return "çalışan bir program kullanıyor";
        return null;
    }

    private static bool IsStillBrokenShortcut(string lnk)
    {
        if (!File.Exists(lnk)) return false;
        var dirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
        };
        if (!dirs.Any(d => LeftoverScanner.IsUnder(lnk, d))) return false;

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return false;
        object shell = Activator.CreateInstance(shellType)!;
        try
        {
            string? target = LeftoverScanner.ShortcutTarget(shell, lnk);
            if (string.IsNullOrWhiteSpace(target)) return false;
            target = Environment.ExpandEnvironmentVariables(target);
            if (!Path.IsPathFullyQualified(target) || target.StartsWith(@"\\")) return false;
            string? drive = Path.GetPathRoot(target);
            if (drive is null || !Directory.Exists(drive)) return false;
            return !File.Exists(target) && !Directory.Exists(target);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    // ───────────── Silme işlemleri ─────────────

    /// <summary>Çöp konumunun İÇİNİ temizler (klasörün kendisi kalır). Kilitli dosyalar atlanır.</summary>
    private static One CleanContents(Leftover junk)
    {
        // Çöp konumunun kendisi ya da üstü bir bağlantıysa (junction/symlink) hedefi başka bir yer olabilir: dokunma.
        if (SafeFile.HasLinkInPath(junk.Path)) return Skip(junk.Path, "konum bir bağlantı (junction/symlink)");
        string? finalRoot = SafeFile.FinalDirectoryPath(junk.Path);
        if (finalRoot is null) return Skip(junk.Path, "konum açılamadı");

        DateTime cutoff = DateTime.Now - junk.MinAge;
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = !junk.TopLevelOnly, AttributesToSkip = FileAttributes.ReparsePoint };
        long freed = 0;
        int deleted = 0, locked = 0;
        var toRecycle = new List<string>();
        long recycleSize = 0;

        foreach (var f in new DirectoryInfo(junk.Path).EnumerateFiles("*", opts).ToList())
        {
            if (!junk.IncludesFile(f, cutoff)) continue;
            if (junk.ToRecycleBin) { toRecycle.Add(f.FullName); recycleSize += f.Length; continue; }
            // Tanıtıcı üzerinden: dosya gerçekten bu konumun altında değilse silinmez.
            if (SafeFile.DeleteFileUnder(f.FullName, finalRoot, out long len)) { freed += len; deleted++; }
            else locked++; // kullanımda / izin yok / yönlendirilmiş: atla
        }

        if (toRecycle.Count > 0 && ShellDelete(toRecycle, recycle: true))
        {
            freed += recycleSize;
            deleted += toRecycle.Count;
        }

        // Boşalan alt klasörleri kaldır (kökün kendisi asla).
        if (!junk.TopLevelOnly)
            RemoveEmptySubfolders(junk.Path);

        Log($"{(junk.ToRecycleBin ? "Çöp Kutusu" : "Kalıcı    ")}  {Format(freed),10}  {junk.Path}  (içi: {deleted} dosya{(locked > 0 ? $", {locked} kullanımda olduğu için atlandı" : "")})");
        return new One(true, freed);
    }

    private static void RemoveEmptySubfolders(string root)
    {
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        List<string> dirs;
        try { dirs = Directory.EnumerateDirectories(root, "*", opts).OrderByDescending(d => d.Length).ToList(); }
        catch { return; }
        foreach (var d in dirs)
        {
            try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); }
            catch { }
        }
    }

    private static One DeleteSingleFile(string path)
    {
        if (!File.Exists(path)) return Skip(path, "dosya artık yok");
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (SafeFile.HasLinkInPath(path)) return Skip(path, "bir bağlantı (junction/symlink)");
        if (SafeFile.FinalDirectoryPath(dir) is not { } finalDir || !SafeFile.DeleteFileUnder(path, finalDir, out long len))
            return Skip(path, "silinemedi (kullanımda ya da izin yok)");
        Log($"Kalıcı      {Format(len),10}  {path}");
        return new One(true, len);
    }

    private static One Recycle(string path, long size)
    {
        if (ShellDelete(new[] { path }, recycle: true) && !Path.Exists(path))
        {
            Log($"Çöp Kutusu  {Format(size),10}  {path}");
            return new One(true, size);
        }
        return Skip(path, "taşınamadı (kullanımda olabilir)");
    }

    private static One EmptyRecycleBin()
    {
        long size = JunkLocations.RecycleBinSize();
        const uint SHERB_NOCONFIRMATION = 0x1, SHERB_NOPROGRESSUI = 0x2, SHERB_NOSOUND = 0x4;
        int hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        if (hr != 0 && JunkLocations.RecycleBinSize() > 0) return Skip("Geri Dönüşüm Kutusu", $"boşaltılamadı (0x{hr:X})");
        Log($"Boşaltıldı  {Format(size),10}  Geri Dönüşüm Kutusu");
        return new One(true, size);
    }

    private static One Skip(string path, string why)
    {
        Log($"Atlandı                 {path}  ({why})");
        return new One(false, 0);
    }

    // ───────────── Yönetici izni gerekenler ─────────────

    /// <summary>
    /// Yönetici izni gereken öğeleri UAC ile kısa ömürlü bir yardımcı süreçte temizler.
    /// Kullanıcı izin vermezse hiçbir şey yapılmaz (Denied sayısı döner).
    /// </summary>
    public static CleanResult RunElevated(IReadOnlyList<Leftover> items, CancellationToken ct)
    {
        string dir = Path.Combine(Path.GetTempPath(), "Penguin");
        Directory.CreateDirectory(dir);
        string job = Path.Combine(dir, $"temizlik-{Guid.NewGuid():N}.json");
        string result = job + ".sonuc";
        File.WriteAllText(job, JsonSerializer.Serialize(items.Select(i => i.Path).ToArray(), CleanJson.Default.StringArray));

        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, $"--temizle-yonetici \"{job}\"")
            {
                UseShellExecute = true,
                Verb = "runas",       // UAC sorar
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi)!;
            p.WaitForExit();
            if (File.Exists(result))
                return JsonSerializer.Deserialize(File.ReadAllText(result), CleanJson.Default.CleanResult) ?? new CleanResult(0, 0, items.Count, 0);
            return new CleanResult(0, 0, items.Count, 0);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // kullanıcı UAC'de "Hayır" dedi
        {
            Log($"Yönetici izni verilmedi; {items.Count} öğe atlandı.");
            return new CleanResult(0, 0, 0, items.Count);
        }
        finally
        {
            try { File.Delete(job); } catch { }
            try { File.Delete(result); } catch { }
        }
    }

    /// <summary>Yardımcı sürecin giriş noktası (Program.Main'den, yönetici olarak). Kendi doğrulamasını yapar.</summary>
    public static int ElevatedMain(string jobFile)
    {
        try
        {
            // İş dosyası sadece bu kullanıcının Temp\Penguin klasöründen kabul edilir.
            string dir = SafetyGuard.Normalize(Path.Combine(Path.GetTempPath(), "Penguin"));
            string job = SafetyGuard.Normalize(jobFile);
            if (!LeftoverScanner.IsUnder(job, dir) || !job.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || SafeFile.HasLinkInPath(job))
                return 2;

            var paths = JsonSerializer.Deserialize(File.ReadAllText(job), CleanJson.Default.StringArray) ?? Array.Empty<string>();
            long freed = 0;
            int done = 0, skipped = 0;
            Log($"── Yönetici izniyle temizlik ({paths.Length} öğe) ──");
            foreach (var path in paths)
            {
                var r = CleanOne(path); // her yol burada SIFIRDAN doğrulanır
                freed += r.Freed;
                if (r.Ok) done++; else skipped++;
            }
            // Yönetici olarak kullanıcının klasörüne yazılıyor: bağlantı tuzaklarına karşı sadece SafeFile ile.
            return SafeFile.WriteNew(job + ".sonuc", JsonSerializer.Serialize(new CleanResult(freed, done, skipped, 0), CleanJson.Default.CleanResult)) ? 0 : 1;
        }
        catch { return 1; }
    }

    // ───────────── Yardımcılar ─────────────

    public static void Log(string line)
    {
        try
        {
            lock (LogLock)
            {
                // Yönetici yardımcısı klasör oluşturmaz; dosyaya da sadece bağlantı/hard link değilse yazar.
                if (!Directory.Exists(Settings.Folder))
                {
                    if (SafeFile.Elevated) return;
                    Directory.CreateDirectory(Settings.Folder);
                }
                SafeFile.Append(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
            }
        }
        catch { /* log yazılamadı: temizliği durdurma */ }
    }

    public static string Format(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };

    /// <summary>Kabuk ile silme: recycle=true → Çöp Kutusu. Tek çağrıda birden çok yol.</summary>
    private static bool ShellDelete(IReadOnlyList<string> paths, bool recycle)
    {
        if (paths.Count == 0) return true;
        var sb = new StringBuilder();
        foreach (var p in paths) sb.Append(p).Append('\0');
        sb.Append('\0');

        const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400, FOF_NOCONFIRMMKDIR = 0x200;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = 0x3, // FO_DELETE
            pFrom = sb.ToString(),
            fFlags = (ushort)(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_NOCONFIRMMKDIR | (recycle ? FOF_ALLOWUNDO : 0)),
        };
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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(CleanResult))]
internal partial class CleanJson : System.Text.Json.Serialization.JsonSerializerContext { }
