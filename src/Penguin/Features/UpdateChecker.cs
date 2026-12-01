using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Penguin.Features;

internal enum UpdateSource { Windows, Driver, Program }

/// <summary>Bulunan bir güncelleme. Id: Windows Update'te UpdateID, winget'te paket kimliği.</summary>
internal sealed class UpdateItem
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required UpdateSource Source { get; init; }
    public string? Current { get; init; }
    public string? Available { get; init; }
    public long Size { get; init; }
    public string? Severity { get; init; }
    public bool Checked { get; set; } = true;
    public string? Status { get; set; }      // "Kuruluyor…", "Kuruldu", "Kurulamadı"
}

internal sealed record WuInstallResult(int Installed, int Failed, bool RebootRequired);

/// <summary>
/// Güncellemeleri bulur ve kurar. İNTERNET SADECE BURADA ve sadece kullanıcı "Kontrol et" / "Kur" deyince
/// kullanılır; bağlantıyı Penguin değil Windows Update servisi ve winget yapar. İş bitince hiçbir şey açık kalmaz.
/// </summary>
internal static class UpdateChecker
{
    // ───────────── Windows Update (COM: Microsoft.Update.Session) ─────────────

    /// <summary>Yüklenmemiş Windows ve sürücü güncellemeleri. Birkaç dakika sürebilir. Hata olursa null.</summary>
    /// <param name="online">false: Windows Update'in bilgisayardaki son tarama sonuçları (1-2 sn, internet yok).
    /// true: Microsoft sunucularına sorar (~20 sn).</param>
    public static List<UpdateItem>? SearchWindows(out string? error, bool online = true)
    {
        List<UpdateItem>? result = null;
        string? err = null;
        // WUA nesneleri STA thread'de en sorunsuz çalışır.
        var t = new Thread(() =>
        {
            try { result = SearchWindowsCore(online); }
            catch (Exception ex) { err = (ex.InnerException ?? ex).Message; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        t.Join();
        error = err;
        return result;
    }

    private static List<UpdateItem> SearchWindowsCore(bool online)
    {
        var list = new List<UpdateItem>();
        object session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session")!)!;
        try
        {
            Set(session, "ClientApplicationID", "Penguin");
            object searcher = Call(session, "CreateUpdateSearcher")!;
            Set(searcher, "Online", online);
            object result = Call(searcher, "Search", "IsInstalled=0 and IsHidden=0")!;
            object updates = Get(result, "Updates")!;
            int count = Convert.ToInt32(Get(updates, "Count"));
            for (int i = 0; i < count; i++)
            {
                object u = GetIndexed(updates, "Item", i)!;
                string title = Get(u, "Title") as string ?? "?";
                bool driver = Convert.ToInt32(Get(u, "Type")) == 2;
                string id = Get(Get(u, "Identity")!, "UpdateID") as string ?? "";
                long size = 0;
                try { size = Convert.ToInt64(Get(u, "MaxDownloadSize")); } catch { }
                string? sev = Get(u, "MsrcSeverity") as string;
                bool preview = title.Contains("Preview", StringComparison.OrdinalIgnoreCase) || title.Contains("Önizleme", StringComparison.OrdinalIgnoreCase);
                list.Add(new UpdateItem
                {
                    Id = id, Title = title, Source = driver ? UpdateSource.Driver : UpdateSource.Windows,
                    // Önizleme güncellemeleri ve sürücüler varsayılan işaretsiz: Windows Update bazen yüklü olandan
                    // ESKİ bir sürücü önerebilir; çalışan bir sürücüyü kullanıcı istemeden değiştirmeyelim.
                    Size = size, Severity = sev, Checked = !preview && !driver,
                });
            }
        }
        finally { Marshal.FinalReleaseComObject(session); }
        return list;
    }

    // ───────────── winget ─────────────

    /// <summary>Yeni sürümü olan programlar. winget yoksa null.</summary>
    public static List<UpdateItem>? SearchWinget(out string? error)
    {
        error = null;
        string? output = RunWinget("upgrade --accept-source-agreements --disable-interactivity", out int code, TimeSpan.FromMinutes(3));
        if (output is null) { error = L.T("winget bulunamadı (Microsoft Store'daki \"Uygulama Yükleyici\" gerekli).", "winget wasn't found (\"App Installer\" from the Microsoft Store is needed)."); return null; }
        return ParseWingetTable(output);
    }

    /// <summary>winget tablosunu başlık satırındaki sütun başlangıçlarına göre böler (dilden bağımsız).</summary>
    internal static List<UpdateItem> ParseWingetTable(string output)
    {
        var lines = output.Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Select(l => l.Contains('\r') ? l[(l.LastIndexOf('\r') + 1)..] : l) // ilerleme göstergesi satırları
            .ToList();
        var list = new List<UpdateItem>();

        int dash = lines.FindIndex(l => l.StartsWith("---"));
        if (dash < 1) return list;
        string header = lines[dash - 1];
        var starts = new List<int>();
        for (int i = 0; i < header.Length; i++)
            if (header[i] != ' ' && (i == 0 || header[i - 1] == ' '))
                starts.Add(i);
        if (starts.Count < 4) return list; // Ad, Kimlik, Sürüm, Kullanılabilir (+ Kaynak)

        string Col(string row, int c)
        {
            int s = starts[c];
            if (s >= row.Length) return "";
            int e = c + 1 < starts.Count ? Math.Min(starts[c + 1], row.Length) : row.Length;
            return row[s..e].Trim();
        }

        for (int i = dash + 1; i < lines.Count; i++)
        {
            string row = lines[i];
            if (string.IsNullOrWhiteSpace(row) || row.Length < starts[3]) break; // tablo bitti ("7 upgrades available.")
            string id = Col(row, 1);
            if (id.Length == 0 || id.Contains(' ')) continue;
            list.Add(new UpdateItem
            {
                Id = id, Title = Col(row, 0).TrimEnd('…'), Source = UpdateSource.Program,
                Current = Col(row, 2), Available = Col(row, 3),
            });
        }
        return list;
    }

    /// <summary>Tek bir programı winget ile günceller. Kurulum programı gerekirse kendisi izin ister.</summary>
    public static bool UpgradeWinget(string id)
    {
        if (id.Any(c => char.IsWhiteSpace(c) || c is '"' or '&' or '|' or '<' or '>')) return false; // kimlik doğrulaması
        string? output = RunWinget($"upgrade --id \"{id}\" --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity",
            out int code, TimeSpan.FromMinutes(30));
        Cleaner.Log($"Güncelleme  {id}: winget çıkış kodu {code}");
        return output != null && code == 0;
    }

    private static string? RunWinget(string args, out int exitCode, TimeSpan timeout)
    {
        exitCode = -1;
        try
        {
            // Tam yol: "winget" adıyla uygulama/çalışma klasörüne bırakılmış başka bir exe çalışmasın.
            string winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
            if (!File.Exists(winget)) return null; // winget yok
            var psi = new ProcessStartInfo(winget, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi)!;
            var read = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { try { p.Kill(true); } catch { } return null; }
            exitCode = p.ExitCode;
            return read.Result;
        }
        catch (Win32Exception) { return null; } // winget yok
    }

    // ───────────── Windows güncellemelerini kurma (yönetici yardımcısı) ─────────────

    /// <summary>Seçilen Windows/sürücü güncellemelerini UAC ile açılan yardımcı süreçte kurar.</summary>
    public static WuInstallResult? InstallWindows(IReadOnlyList<string> updateIds, out bool denied)
    {
        denied = false;
        string dir = Path.Combine(Path.GetTempPath(), "Penguin");
        Directory.CreateDirectory(dir);
        string job = Path.Combine(dir, $"guncelleme-{Guid.NewGuid():N}.json");
        string result = job + ".sonuc";
        File.WriteAllText(job, JsonSerializer.Serialize(updateIds.ToArray(), CleanJson.Default.StringArray));
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, $"--guncelle-yonetici \"{job}\"")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi)!;
            p.WaitForExit();
            if (!File.Exists(result)) return null;
            return JsonSerializer.Deserialize(File.ReadAllText(result), UpdateJson.Default.WuInstallResult);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { denied = true; return null; }
        finally
        {
            try { File.Delete(job); } catch { }
            try { File.Delete(result); } catch { }
        }
    }

    /// <summary>
    /// Yönetici yardımcısının giriş noktası. Listeye güvenmez: Windows Update'te KENDİSİ arar ve sadece
    /// hâlâ kurulmamış olup kimliği listede olanları kurar. Asla yeniden başlatmaz.
    /// </summary>
    public static int ElevatedMain(string jobFile)
    {
        try
        {
            string dir = SafetyGuard.Normalize(Path.Combine(Path.GetTempPath(), "Penguin"));
            string job = SafetyGuard.Normalize(jobFile);
            if (!LeftoverScanner.IsUnder(job, dir) || !job.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || SafeFile.HasLinkInPath(job)) return 2;
            var wanted = new HashSet<string>(JsonSerializer.Deserialize(File.ReadAllText(job), CleanJson.Default.StringArray) ?? Array.Empty<string>());

            int installed = 0, failed = 0;
            bool reboot = false;
            object session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session")!)!;
            try
            {
                Set(session, "ClientApplicationID", "Penguin");
                object searcher = Call(session, "CreateUpdateSearcher")!;
                object updates = Get(Call(searcher, "Search", "IsInstalled=0 and IsHidden=0")!, "Updates")!;
                object coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!;
                int count = Convert.ToInt32(Get(updates, "Count"));
                for (int i = 0; i < count; i++)
                {
                    object u = GetIndexed(updates, "Item", i)!;
                    string id = Get(Get(u, "Identity")!, "UpdateID") as string ?? "";
                    if (!wanted.Contains(id)) continue;
                    if (!(bool)Get(u, "EulaAccepted")!) Call(u, "AcceptEula");
                    Call(coll, "Add", u);
                    Cleaner.Log($"Güncelleme  kurulacak: {Get(u, "Title")}");
                }

                if (Convert.ToInt32(Get(coll, "Count")) > 0)
                {
                    object downloader = Call(session, "CreateUpdateDownloader")!;
                    Set(downloader, "Updates", coll);
                    Call(downloader, "Download");

                    object installer = Call(session, "CreateUpdateInstaller")!;
                    Set(installer, "Updates", coll);
                    object res = Call(installer, "Install")!;
                    reboot = (bool)Get(res, "RebootRequired")!;
                    int n = Convert.ToInt32(Get(coll, "Count"));
                    for (int i = 0; i < n; i++)
                    {
                        object r = Call(res, "GetUpdateResult", i)!;
                        int code = Convert.ToInt32(Get(r, "ResultCode")); // 2: başarılı, 3: hatalarla başarılı
                        if (code is 2 or 3) installed++; else failed++;
                    }
                }
            }
            finally { Marshal.FinalReleaseComObject(session); }

            Cleaner.Log($"Güncelleme  Windows: {installed} kuruldu, {failed} kurulamadı{(reboot ? ", yeniden başlatma gerekiyor" : "")}");
            return SafeFile.WriteNew(job + ".sonuc", JsonSerializer.Serialize(new WuInstallResult(installed, failed, reboot), UpdateJson.Default.WuInstallResult)) ? 0 : 1;
        }
        catch (Exception ex)
        {
            Cleaner.Log($"Güncelleme  hata: {(ex.InnerException ?? ex).Message}");
            return 1;
        }
    }

    // ───────────── Hafif COM yardımcıları (dynamic yok) ─────────────

    private static object? Call(object o, string m, params object?[] a) => o.GetType().InvokeMember(m, BindingFlags.InvokeMethod, null, o, a);
    private static object? Get(object o, string p) => o.GetType().InvokeMember(p, BindingFlags.GetProperty, null, o, null);
    private static object? GetIndexed(object o, string p, int i) => o.GetType().InvokeMember(p, BindingFlags.GetProperty, null, o, new object[] { i });
    private static void Set(object o, string p, object v) => o.GetType().InvokeMember(p, BindingFlags.SetProperty, null, o, new[] { v });
}

[System.Text.Json.Serialization.JsonSerializable(typeof(WuInstallResult))]
internal partial class UpdateJson : System.Text.Json.Serialization.JsonSerializerContext { }
