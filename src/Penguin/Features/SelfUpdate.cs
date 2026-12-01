using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Penguin.Features;

/// <summary>Penguin'in GitHub'daki son sürümü.</summary>
internal sealed record PenguinRelease(Version Version, string Tag, string DownloadUrl, long Size);

/// <summary>
/// Penguin'in kendini güncellemesi (PLAN.md bölüm 4'ün ikinci istisnası):
///  - Açılıştan kısa süre sonra, günde EN FAZLA 1 kez GitHub'daki son sürüme bakar (Ayarlar'dan kapatılabilir).
///    Timer yok, arka planda sürekli bağlantı yok: tek istek, iş bitince her şey kapanır.
///  - Yeni sürüm varsa kullanıcıya SORAR; onaylarsa indirir, doğrular, kurar ve yeniden açar.
///  - İndirme sadece HTTPS ile ve sadece GitHub'dan; dosya bir Windows exe'si olmalı, ürün adı "Penguin"
///    ve sürümü sürüm etiketiyle aynı olmalı, boyutu GitHub'ın bildirdiğiyle tutmalı.
/// </summary>
internal static class SelfUpdate
{
    private const string LatestApi = "https://api.github.com/repos/OmerP14/Penguin/releases/latest";
    private static readonly string[] AllowedHosts = { "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com" };

    public static Version Current => Assembly.GetExecutingAssembly().GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    private static HttpClient NewClient()
    {
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 }) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Penguin-Updater");
        return http;
    }

    /// <summary>Son sürüm bundan yeniyse onu, değilse (ya da bakılamazsa) null döner.</summary>
    public static async Task<PenguinRelease?> CheckAsync()
    {
        try
        {
            using var http = NewClient();
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestApi));
            var root = doc.RootElement;
            if (root.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
            if (root.TryGetProperty("prerelease", out var p) && p.GetBoolean()) return null;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return null;
            v = new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            Cleaner.Log($"Penguin     sürüm denetimi: GitHub'da {tag}, kurulu {Current}");
            if (v <= Current) return null;

            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (!string.Equals(asset.GetProperty("name").GetString(), "Penguin.exe", StringComparison.OrdinalIgnoreCase)) continue;
                string url = asset.GetProperty("browser_download_url").GetString() ?? "";
                if (!IsAllowed(url)) return null;
                return new PenguinRelease(v, tag, url, asset.GetProperty("size").GetInt64());
            }
            return null;
        }
        catch (Exception ex)
        {
            // internet yok, GitHub cevap vermedi...: kullanıcıyı rahatsız etme, sadece log'a yaz
            Cleaner.Log($"Penguin     sürüm denetimi yapılamadı: {(ex.InnerException ?? ex).GetType().Name}: {(ex.InnerException ?? ex).Message}");
            return null;
        }
    }

    /// <summary>İndirir, doğrular ve kurulumu başlatır. true dönerse çağıran Penguin'i kapatmalı.</summary>
    public static async Task<(bool Ok, string? Error)> DownloadAndStartAsync(PenguinRelease r)
    {
        string dir = Path.Combine(Path.GetTempPath(), "Penguin");
        string file = Path.Combine(dir, $"Penguin-{r.Version}-{Guid.NewGuid():N}.exe");
        try
        {
            if (r.Size is < 100_000 or > 50_000_000) return (false, L.T("beklenmeyen dosya boyutu", "unexpected file size"));
            Directory.CreateDirectory(dir);
            using (var http = NewClient())
            {
                http.Timeout = TimeSpan.FromMinutes(5);
                using var resp = await http.GetAsync(r.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                if (resp.RequestMessage?.RequestUri is not { } final || !IsAllowed(final.ToString()))
                    return (false, L.T("indirme GitHub dışına yönlendirildi", "the download was redirected outside GitHub"));
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var buf = new byte[81920];
                long total = 0;
                int n;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    total += n;
                    if (total > r.Size) return (false, L.T("dosya beklenenden büyük", "the file is larger than expected"));
                    await dst.WriteAsync(buf.AsMemory(0, n));
                }
                if (total != r.Size) return (false, L.T("indirme yarım kaldı", "the download was incomplete"));
            }

            if (Verify(file, r.Version) is { } why) { TryDelete(file); return (false, why); }

            // Yeni exe, bu kopya kapanınca (--bekle) kendini kurulum klasörüne kurar ve kurulu kopyayı açar.
            Process.Start(new ProcessStartInfo(file, "--bekle") { UseShellExecute = false })?.Dispose();
            Cleaner.Log($"Penguin     {Current} → {r.Version} güncellemesi indirildi, kuruluyor");
            return (true, null);
        }
        catch (Exception ex)
        {
            TryDelete(file);
            return (false, ex.Message);
        }
    }

    /// <summary>İndirilen dosya gerçekten Penguin'in beklenen sürümü mü? Değilse sebep döner.</summary>
    private static string? Verify(string file, Version expected)
    {
        using (var fs = File.OpenRead(file))
            if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') return L.T("indirilen dosya bir program değil", "the downloaded file isn't a program");
        var info = FileVersionInfo.GetVersionInfo(file);
        if (info.ProductName != "Penguin") return L.T("indirilen dosya Penguin değil", "the downloaded file isn't Penguin");
        if (new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) != expected)
            return L.T("indirilen dosyanın sürümü tutmuyor", "the downloaded file's version doesn't match");
        return null;
    }

    private static bool IsAllowed(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && AllowedHosts.Any(h => u.Host.Equals(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Önceki güncellemelerden Temp'te kalan Penguin-*.exe dosyalarını siler (kurulu kopyadan çalışırken).</summary>
    public static void CleanupOldDownloads()
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "Penguin");
            if (!Directory.Exists(dir) || !Installer.RunningFromInstallDir) return;
            foreach (var f in Directory.EnumerateFiles(dir, "Penguin-*.exe")) TryDelete(f);
        }
        catch { }
    }

    private static void TryDelete(string f) { try { File.Delete(f); } catch { } }
}
