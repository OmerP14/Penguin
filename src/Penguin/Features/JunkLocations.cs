namespace Penguin.Features;

/// <summary>
/// Programdan bağımsız çöp: geçici dosyalar, hata raporları, önbellekler.
/// Bu klasörlerin KENDİSİ asla silinmez, sadece içindekiler (ContentsOnly).
/// Liste sabit ve dar tutulur; tarayıcı verilerine / çerezlere dokunulmaz.
/// </summary>
internal static class JunkLocations
{
    private sealed record Spot(string Path, string Name, string Reason, JunkCategory Category, bool Checked,
        bool Admin = false, int MinAgeHours = 0, bool IsFile = false,
        string[]? Exts = null, bool TopOnly = false, bool Recycle = false);

    private static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".jxr", ".webp" };

    /// <summary>Geri Dönüşüm Kutusu için özel yol (gerçek bir dosya yolu değildir).</summary>
    public const string RecycleBinPath = "::GeriDonusumKutusu";

    private static IEnumerable<Spot> Spots()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());

        // Geçici dosyalar (1 günden eski olanlar: o an kullanılan dosyalara dokunmamak için)
        yield return new(temp, L.T("Senin geçici dosyaların (Temp)", "Your temporary files (Temp)"), L.T("Programların bırakıp unuttuğu geçici dosyalar; 1 günden eski olanlar", "Temporary files programs forgot about; older than 1 day"), JunkCategory.Temp, true, MinAgeHours: 24);
        yield return new(Path.Combine(win, "Temp"), L.T("Windows geçici dosyaları", "Windows temporary files"), L.T("Windows ve kurulum programlarının geçici dosyaları; 1 günden eski olanlar", "Temporary files from Windows and installers; older than 1 day"), JunkCategory.Temp, true, Admin: true, MinAgeHours: 24);

        // Hata raporları ve çökme dökümleri
        yield return new(Path.Combine(local, "CrashDumps"), L.T("Program çökme dökümleri", "Program crash dumps"), L.T("Çöken programların bıraktığı döküm dosyaları", "Dump files left by programs that crashed"), JunkCategory.Reports, true);
        yield return new(Path.Combine(local, "Microsoft", "Windows", "WER", "ReportArchive"), L.T("Windows hata raporları (senin)", "Windows error reports (yours)"), L.T("Gönderilmiş eski hata raporları", "Old error reports that were already sent"), JunkCategory.Reports, true);
        yield return new(Path.Combine(local, "Microsoft", "Windows", "WER", "ReportQueue"), L.T("Bekleyen hata raporları (senin)", "Pending error reports (yours)"), L.T("Gönderilmeyi bekleyen hata raporları", "Error reports waiting to be sent"), JunkCategory.Reports, true);
        yield return new(Path.Combine(pd, "Microsoft", "Windows", "WER", "ReportArchive"), L.T("Windows hata raporları (sistem)", "Windows error reports (system)"), L.T("Gönderilmiş eski hata raporları", "Old error reports that were already sent"), JunkCategory.Reports, true, Admin: true);
        yield return new(Path.Combine(pd, "Microsoft", "Windows", "WER", "ReportQueue"), L.T("Bekleyen hata raporları (sistem)", "Pending error reports (system)"), L.T("Gönderilmeyi bekleyen hata raporları", "Error reports waiting to be sent"), JunkCategory.Reports, true, Admin: true);
        yield return new(Path.Combine(win, "Minidump"), L.T("Mavi ekran mini dökümleri", "Blue screen minidumps"), L.T("Eski sistem çökmelerinden kalan küçük döküm dosyaları", "Small dump files from old system crashes"), JunkCategory.Reports, true, Admin: true);
        yield return new(Path.Combine(win, "MEMORY.DMP"), L.T("Mavi ekran tam dökümü", "Blue screen full dump"), L.T("Son sistem çökmesinin tam bellek dökümü (çoğu zaman çok büyük)", "Full memory dump of the last system crash (often very large)"), JunkCategory.Reports, true, Admin: true, IsFile: true);

        // Ekran kartı gölgelendirici (shader) önbellekleri: SADECE 60 günden uzun süredir değişmemiş dosyalar.
        // Şu an oynanan oyunların önbelleği yerinde kalır → oyunlar yavaşlamaz. Ayarlar bu klasörlerde değildir.
        string shader = L.T("Sadece 2 aydır kullanılmayan oyunların önbelleği. Oynadığın oyunlar ve ayarların etkilenmez", "Only caches of games unused for 2 months. The games you play and your settings aren't affected");
        const int shaderAge = 60 * 24;
        yield return new(Path.Combine(local, "D3DSCache"), L.T("DirectX gölgelendirici önbelleği (eski)", "DirectX shader cache (old)"), shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "NVIDIA", "DXCache"), L.T("NVIDIA DirectX önbelleği (eski)", "NVIDIA DirectX cache (old)"), shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "NVIDIA", "GLCache"), L.T("NVIDIA OpenGL önbelleği (eski)", "NVIDIA OpenGL cache (old)"), shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "AMD", "DxCache"), L.T("AMD DirectX önbelleği (eski)", "AMD DirectX cache (old)"), shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "AMD", "GLCache"), L.T("AMD OpenGL önbelleği (eski)", "AMD OpenGL cache (old)"), shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "Intel", "ShaderCache"), L.T("Intel gölgelendirici önbelleği (eski)", "Intel shader cache (old)"), shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);

        string dev = L.T("İndirilen paketlerin önbelleği; silinirse gerektiğinde yeniden indirilir", "Cache of downloaded packages; downloaded again when needed");
        yield return new(Path.Combine(local, "npm-cache"), L.T("npm önbelleği", "npm cache"), dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(local, "pip", "cache"), L.T("pip (Python) önbelleği", "pip (Python) cache"), dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(local, "uv", "cache"), L.T("uv (Python) önbelleği", "uv (Python) cache"), dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(local, "Yarn", "Cache"), L.T("Yarn önbelleği", "Yarn cache"), dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(local, "NuGet", "v3-cache"), L.T("NuGet önbelleği", "NuGet cache"), dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(user, ".gradle", "caches"), L.T("Gradle önbelleği", "Gradle cache"), dev, JunkCategory.Cache, false);

        // Ekran görüntüleri: KULLANICININ İSTEĞİYLE kişisel klasör istisnası. Sadece 30 günden eski RESİMLER,
        // sadece üst seviye (alt klasörlere ve videolara dokunulmaz), varsayılan işaretsiz, Çöp Kutusu'na.
        string shots = L.T("30 günden eski ekran görüntüleri. Çöp Kutusu'na gider, istersen geri alırsın", "Screenshots older than 30 days. They go to the Recycle Bin, so you can restore them");
        foreach (var folder in ScreenshotCopier.Folders())
            yield return new(folder, L.T($"Eski ekran görüntüleri ({System.IO.Path.GetFileName(folder)})", $"Old screenshots ({System.IO.Path.GetFileName(folder)})"), shots,
                JunkCategory.Screenshots, false, MinAgeHours: 30 * 24, Exts: ImageExts, TopOnly: true, Recycle: true);
    }

    /// <summary>Bir yol, bilinen çöp konumlarından biri mi? (Silmeden önce yeniden doğrulama için.)</summary>
    public static Leftover? Lookup(string path) =>
        Find().FirstOrDefault(l => string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Geri Dönüşüm Kutusu'ndaki toplam boyut (boşsa 0).</summary>
    public static long RecycleBinSize()
    {
        var info = new SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? info.i64Size : 0;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] // 64 bit: doğal (8 bayt) hizalama
    private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref SHQUERYRBINFO info);

    public static IEnumerable<Leftover> Find()
    {
        foreach (var s in Spots())
        {
            bool exists = s.IsFile ? File.Exists(s.Path) : Directory.Exists(s.Path);
            if (!exists) continue;
            try
            {
                // Kısayol/junction olan bir "önbellek" klasörünü takip etme.
                if (!s.IsFile && (File.GetAttributes(s.Path) & FileAttributes.ReparsePoint) != 0) continue;
            }
            catch { continue; }

            yield return new Leftover
            {
                Path = s.Path,
                Kind = s.IsFile ? LeftoverKind.File : LeftoverKind.Folder,
                Category = s.Category,
                Confidence = s.Checked ? Confidence.High : Confidence.Medium,
                Checked = s.Checked,
                Reason = s.Reason,
                Location = s.Path,
                DisplayName = s.Name,
                NeedsAdmin = s.Admin,
                ContentsOnly = !s.IsFile,
                MinAge = TimeSpan.FromHours(s.MinAgeHours),
                OnlyExtensions = s.Exts,
                TopLevelOnly = s.TopOnly,
                ToRecycleBin = s.Recycle,
            };
        }
    }

    /// <summary>Geri Dönüşüm Kutusu (boşsa null). Boşaltmak kalıcıdır → varsayılan işaretsiz.</summary>
    public static Leftover? RecycleBinItem()
    {
        long size = RecycleBinSize();
        if (size <= 0) return null;
        return new Leftover
        {
            Path = RecycleBinPath,
            Kind = LeftoverKind.File,
            Category = JunkCategory.RecycleBin,
            Confidence = Confidence.Medium,
            Checked = false,
            Reason = L.T("Daha önce sildiklerin. Boşaltılırsa geri alınamaz", "Things you deleted before. Emptying it can't be undone"),
            Location = L.T("Geri Dönüşüm Kutusu", "Recycle Bin"),
            DisplayName = L.T("Geri Dönüşüm Kutusu'nu boşalt", "Empty the Recycle Bin"),
            Size = size,
            LastWrite = DateTime.MinValue,
            ToRecycleBin = false,
        };
    }
}
