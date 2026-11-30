namespace Pati.Features;

/// <summary>
/// Programdan bağımsız çöp: geçici dosyalar, hata raporları, önbellekler.
/// Bu klasörlerin KENDİSİ asla silinmez, sadece içindekiler (ContentsOnly).
/// Liste sabit ve dar tutulur; tarayıcı verilerine / çerezlere dokunulmaz.
/// </summary>
internal static class JunkLocations
{
    private sealed record Spot(string Path, string Name, string Reason, JunkCategory Category, bool Checked,
        bool Admin = false, int MinAgeHours = 0, bool IsFile = false);

    private static IEnumerable<Spot> Spots()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());

        // Geçici dosyalar (1 günden eski olanlar: o an kullanılan dosyalara dokunmamak için)
        yield return new(temp, "Senin geçici dosyaların (Temp)", "Programların bırakıp unuttuğu geçici dosyalar; 1 günden eski olanlar", JunkCategory.Temp, true, MinAgeHours: 24);
        yield return new(Path.Combine(win, "Temp"), "Windows geçici dosyaları", "Windows ve kurulum programlarının geçici dosyaları; 1 günden eski olanlar", JunkCategory.Temp, true, Admin: true, MinAgeHours: 24);

        // Hata raporları ve çökme dökümleri
        yield return new(Path.Combine(local, "CrashDumps"), "Program çökme dökümleri", "Çöken programların bıraktığı döküm dosyaları", JunkCategory.Reports, true);
        yield return new(Path.Combine(local, "Microsoft", "Windows", "WER", "ReportArchive"), "Windows hata raporları (senin)", "Gönderilmiş eski hata raporları", JunkCategory.Reports, true);
        yield return new(Path.Combine(local, "Microsoft", "Windows", "WER", "ReportQueue"), "Bekleyen hata raporları (senin)", "Gönderilmeyi bekleyen hata raporları", JunkCategory.Reports, true);
        yield return new(Path.Combine(pd, "Microsoft", "Windows", "WER", "ReportArchive"), "Windows hata raporları (sistem)", "Gönderilmiş eski hata raporları", JunkCategory.Reports, true, Admin: true);
        yield return new(Path.Combine(pd, "Microsoft", "Windows", "WER", "ReportQueue"), "Bekleyen hata raporları (sistem)", "Gönderilmeyi bekleyen hata raporları", JunkCategory.Reports, true, Admin: true);
        yield return new(Path.Combine(win, "Minidump"), "Mavi ekran mini dökümleri", "Eski sistem çökmelerinden kalan küçük döküm dosyaları", JunkCategory.Reports, true, Admin: true);
        yield return new(Path.Combine(win, "MEMORY.DMP"), "Mavi ekran tam dökümü", "Son sistem çökmesinin tam bellek dökümü (çoğu zaman çok büyük)", JunkCategory.Reports, true, Admin: true, IsFile: true);

        // Ekran kartı gölgelendirici (shader) önbellekleri: SADECE 60 günden uzun süredir değişmemiş dosyalar.
        // Şu an oynanan oyunların önbelleği yerinde kalır → oyunlar yavaşlamaz. Ayarlar bu klasörlerde değildir.
        const string shader = "Sadece 2 aydır kullanılmayan oyunların önbelleği. Oynadığın oyunlar ve ayarların etkilenmez";
        const int shaderAge = 60 * 24;
        yield return new(Path.Combine(local, "D3DSCache"), "DirectX gölgelendirici önbelleği (eski)", shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "NVIDIA", "DXCache"), "NVIDIA DirectX önbelleği (eski)", shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "NVIDIA", "GLCache"), "NVIDIA OpenGL önbelleği (eski)", shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "AMD", "DxCache"), "AMD DirectX önbelleği (eski)", shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "AMD", "GLCache"), "AMD OpenGL önbelleği (eski)", shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);
        yield return new(Path.Combine(local, "Intel", "ShaderCache"), "Intel gölgelendirici önbelleği (eski)", shader, JunkCategory.ShaderCache, true, MinAgeHours: shaderAge);

        const string dev = "İndirilen paketlerin önbelleği; silinirse gerektiğinde yeniden indirilir";
        yield return new(Path.Combine(local, "npm-cache"), "npm önbelleği", dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(local, "pip", "cache"), "pip (Python) önbelleği", dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(local, "uv", "cache"), "uv (Python) önbelleği", dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(local, "Yarn", "Cache"), "Yarn önbelleği", dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(local, "NuGet", "v3-cache"), "NuGet önbelleği", dev, JunkCategory.Cache, false);
        yield return new(Path.Combine(user, ".gradle", "caches"), "Gradle önbelleği", dev, JunkCategory.Cache, false);
    }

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
            };
        }
    }
}
