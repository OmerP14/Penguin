using System.Diagnostics;

namespace Penguin.Features;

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
        ["ms-playwright"] = (L.T("Playwright (web test aracı) için indirilmiş tarayıcılar. Gerekirse yeniden indirilir.", "Browsers downloaded for Playwright (a web testing tool). Downloaded again if needed."), Verdict.Junk),
        ["dotslash"] = (L.T("Meta'nın dotslash aracının indirdiği program önbelleği. Gerekirse yeniden indirilir.", "Program cache downloaded by Meta's dotslash tool. Downloaded again if needed."), Verdict.Junk),
        [".matplotlib"] = (L.T("Python matplotlib kütüphanesinin yazı tipi önbelleği. Yeniden oluşturulur.", "Font cache of the Python matplotlib library. It's rebuilt automatically."), Verdict.Junk),
        [".expo"] = (L.T("Expo (React Native) geliştirici aracının ayarları.", "Settings of the Expo (React Native) developer tool."), Verdict.Junk),
        ["astro"] = (L.T("Astro (web sitesi çatısı) ayarları ve kullanım istatistikleri.", "Settings and usage stats of Astro (a website framework)."), Verdict.Junk),
        ["soliddocuments"] = (L.T("Solid PDF araçlarından kalan ayarlar.", "Settings left over from Solid PDF tools."), Verdict.Junk),
        ["plastic4"] = (L.T("Unity Plastic SCM (sürüm kontrolü) ayarları.", "Settings of Unity Plastic SCM (version control)."), Verdict.Junk),
        ["defaultcompany"] = (L.T("Kendi Unity projelerinin denerken kaydettiği ayarlar (PlayerPrefs).", "Settings your own Unity projects saved while testing (PlayerPrefs)."), Verdict.Junk),
        ["awstoolkit"] = (L.T("VS Code / Visual Studio AWS eklentisinin verileri. Eklentiyi kullanıyorsan dokunma.", "Data of the AWS extension for VS Code / Visual Studio. Leave it if you use the extension."), Verdict.Unsure),
        ["wand"] = (L.T("Wand (eski adı WeMod) oyun modu uygulamasının verileri.", "Data of the Wand (formerly WeMod) game mod app."), Verdict.Unsure),
        ["wyvrn"] = (L.T("Razer Chroma ışık efektleri verisi; Razer yazılımı kullanıyor.", "Razer Chroma lighting data; used by Razer software."), Verdict.Keep),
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
            return new Insight(L.T("Boş klasör; içinde hiçbir dosya yok.", "Empty folder; there are no files in it."), Verdict.Junk);

        if (saves > 0)
            return new Insight(L.T("İçinde oyun kayıtları var. Oyunu bir daha oynamayacaksan silebilirsin; kayıtlar geri gelmez.", "Contains game saves. You can delete it if you won't play the game again; saves can't be recovered."), Verdict.Unsure);

        if (biggestExe != null)
        {
            string who = DescribeExe(biggestExe);
            return new Insight(L.T($"İçinde bir program var: {who}. Kaldırma kaydı yok; kurulumsuz çalışan bir program olabilir.", $"Contains a program: {who}. It has no uninstall entry; it may be a portable program."), Verdict.Unsure);
        }

        if (junk >= total * 0.9)
            return new Insight(L.T("İçinde sadece günlük (log) ve önbellek dosyaları var.", "Contains only log and cache files."), Verdict.Junk);

        if (config >= total * 0.8)
            return new Insight(L.T("Sadece bir programın ayar dosyaları; program bilgisayarda yok.", "Only settings files of a program that's no longer on this computer."), Verdict.Junk);

        return new Insight(L.T("Ne olduğunu kesin çıkaramadım; hiçbir yüklü programa ait değil.", "I couldn't tell exactly what it is; it isn't owned by any installed program."), Verdict.Unsure);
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
