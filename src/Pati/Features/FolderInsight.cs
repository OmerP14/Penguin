using System.Diagnostics;

namespace Pati.Features;

internal enum Verdict
{
    Junk,    // silinmesi güvenli → 🟢 işaretli
    Keep,    // dokunma → listede gösterilmez
    Unsure,  // kullanıcı karar versin → 🟡, açıklamayla
}

internal sealed record Insight(string What, Verdict Verdict);

/// <summary>
/// "Bu klasör ne?" sorusunu kullanıcı yerine cevaplar. Sadece okur.
///  1) Sık görülen klasörler için hazır açıklama
///  2) İçindeki .exe'lerin üretici / ürün adı (dosya sürüm bilgisi)
///  3) İçerik türü: günlük/önbellek mi, oyun kaydı mı, ayar mı?
/// </summary>
internal static class FolderInsight
{
    private static readonly Dictionary<string, (string What, Verdict Verdict)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ms-playwright"] = ("Playwright (web test aracı) için indirilmiş tarayıcılar. Gerekirse yeniden indirilir.", Verdict.Junk),
        ["dotslash"] = ("Meta'nın dotslash aracının indirdiği program önbelleği. Gerekirse yeniden indirilir.", Verdict.Junk),
        [".matplotlib"] = ("Python matplotlib kütüphanesinin yazı tipi önbelleği. Yeniden oluşturulur.", Verdict.Junk),
        [".expo"] = ("Expo (React Native) geliştirici aracının ayarları.", Verdict.Junk),
        ["astro"] = ("Astro (web sitesi çatısı) ayarları ve kullanım istatistikleri.", Verdict.Junk),
        ["soliddocuments"] = ("Solid PDF araçlarından kalan ayarlar.", Verdict.Junk),
        ["plastic4"] = ("Unity Plastic SCM (sürüm kontrolü) ayarları.", Verdict.Junk),
        ["defaultcompany"] = ("Kendi Unity projelerinin denerken kaydettiği ayarlar (PlayerPrefs).", Verdict.Junk),
        ["awstoolkit"] = ("VS Code / Visual Studio AWS eklentisinin verileri. Eklentiyi kullanıyorsan dokunma.", Verdict.Unsure),
        ["wand"] = ("Wand (eski adı WeMod) oyun modu uygulamasının verileri.", Verdict.Unsure),
        ["wyvrn"] = ("Razer Chroma ışık efektleri verisi; Razer yazılımı kullanıyor.", Verdict.Keep),
    };

    private static readonly HashSet<string> JunkDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cache", "caches", "gpucache", "code cache", "shadercache", "grshadercache", "dawncache", "logs", "log",
        "crashpad", "crashes", "crashdumps", "crash reports", "temp", "tmp", "telemetry", "updater", "update", "updates",
    };

    private static readonly HashSet<string> JunkExt = new(StringComparer.OrdinalIgnoreCase)
        { ".log", ".tmp", ".temp", ".dmp", ".etl", ".old", ".lock" };

    private static readonly HashSet<string> SaveExt = new(StringComparer.OrdinalIgnoreCase)
        { ".sav", ".save", ".es3", ".savegame" };

    public static Insight Analyze(Leftover item, CancellationToken ct)
    {
        string name = Path.GetFileName(item.Path);
        if (Known.TryGetValue(name, out var known))
            return new Insight(known.What, known.Verdict);

        long total = 0, junk = 0, saves = 0, config = 0;
        FileInfo? biggestExe = null;
        int files = 0;
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

        try
        {
            foreach (var f in new DirectoryInfo(item.Path).EnumerateFiles("*", opts))
            {
                if (ct.IsCancellationRequested || ++files > 5000) break;
                long len = f.Length;
                total += len;
                string rel = Path.GetRelativePath(item.Path, f.DirectoryName ?? item.Path);
                bool inJunkDir = rel.Split('\\').Any(JunkDirNames.Contains);

                if (inJunkDir || JunkExt.Contains(f.Extension)) junk += len;
                else if (SaveExt.Contains(f.Extension) || f.Name.Contains("save", StringComparison.OrdinalIgnoreCase)
                         || rel.Contains("save", StringComparison.OrdinalIgnoreCase)) saves += len;
                else if (f.Extension is ".json" or ".ini" or ".cfg" or ".xml" or ".yaml" or ".yml" or ".toml" or ".config") config += len;

                if (f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) && (biggestExe is null || len > biggestExe.Length))
                    biggestExe = f;
            }
        }
        catch { /* erişilemedi */ }

        if (total == 0)
            return new Insight("Boş klasör; içinde hiçbir dosya yok.", Verdict.Junk);

        if (saves > 0)
            return new Insight("İçinde oyun kayıtları var. Oyunu bir daha oynamayacaksan silebilirsin; kayıtlar geri gelmez.", Verdict.Unsure);

        if (biggestExe != null)
        {
            string who = DescribeExe(biggestExe);
            return new Insight($"İçinde bir program var: {who}. Kaldırma kaydı yok; kurulumsuz çalışan bir program olabilir.", Verdict.Unsure);
        }

        if (junk >= total * 0.9)
            return new Insight("İçinde sadece günlük (log) ve önbellek dosyaları var.", Verdict.Junk);

        if (config >= total * 0.8)
            return new Insight("Sadece bir programın ayar dosyaları; program bilgisayarda yok.", Verdict.Junk);

        return new Insight("Ne olduğunu kesin çıkaramadım; hiçbir yüklü programa ait değil.", Verdict.Unsure);
    }

    private static string DescribeExe(FileInfo exe)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe.FullName);
            string product = !string.IsNullOrWhiteSpace(v.ProductName) ? v.ProductName.Trim()
                           : !string.IsNullOrWhiteSpace(v.FileDescription) ? v.FileDescription.Trim()
                           : exe.Name;
            return string.IsNullOrWhiteSpace(v.CompanyName) ? product : $"{product} ({v.CompanyName.Trim()})";
        }
        catch { return exe.Name; }
    }
}
