using System.Runtime.InteropServices;

namespace Penguin.Features;

/// <summary>
/// Yeni ekran görüntülerini panoya alır → hemen Ctrl+V yapılabilir.
/// İzlenen klasörler: Ekran görüntüleri (Win+PrtSc) ve Videolar\Yakalamalar (Xbox Game Bar, Win+Alt+PrtSc).
/// FileSystemWatcher olay tabanlıdır: yeni dosya gelmedikçe hiçbir şey çalışmaz (CPU %0).
/// </summary>
internal sealed class ScreenshotCopier : IDisposable
{
    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".bmp" };

    private readonly Control _ui;                 // panoya yazma UI (STA) thread'inde olmalı
    private readonly List<FileSystemWatcher> _watchers = new();
    private bool _enabled;

    /// <summary>Bir görüntü panoya alınınca (penguen sevinsin diye).</summary>
    public event Action? Copied;

    public ScreenshotCopier(Control ui) => _ui = ui;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled) return;
            _enabled = value;
            if (value) Start(); else Stop();
        }
    }

    public static IEnumerable<string> Folders()
    {
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string? screenshots = KnownFolder(new Guid("b7bede81-df94-4682-a7d8-57a52620b86f"))  // FOLDERID_Screenshots
                              ?? Path.Combine(pictures, "Screenshots");
        string? captures = KnownFolder(new Guid("edc0fe71-98d8-4f4a-b920-c8dc133cb165"))      // FOLDERID_Captures
                           ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures");
        return new[] { screenshots, captures }.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private void Start()
    {
        foreach (var folder in Folders())
        {
            try
            {
                // Windows'un kendi varsayılan klasörü; yoksa oluştur ki ilk görüntü de yakalansın.
                Directory.CreateDirectory(folder);
                var w = new FileSystemWatcher(folder)
                {
                    NotifyFilter = NotifyFilters.FileName,
                    IncludeSubdirectories = false,
                };
                w.Created += OnCreated;
                w.Renamed += (s, e) => OnCreated(s, e);
                // İzleyici bozulursa (uyku/uyanma, OneDrive klasörü, tampon taşması) sessizce ölmesin: yeniden kur.
                w.Error += (_, _) =>
                {
                    try { _ui.BeginInvoke(() => { if (_enabled) { Stop(); Start(); } }); }
                    catch { }
                };
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch { /* klasör izlenemiyorsa atla */ }
        }
    }

    private void Stop()
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
    }

    // Thread havuzunda çalışır.
    private void OnCreated(object? sender, FileSystemEventArgs e)
    {
        string ext = Path.GetExtension(e.FullPath);
        if (!ImageExt.Contains(ext))
            return;

        // Aynı dosya için Created + Renamed gelebilir: tek sefer işle.
        lock (_inFlight)
            if (!_inFlight.Add(e.FullPath)) return;
        try
        {
            byte[]? data = ReadWhenComplete(e.FullPath, ext);
            if (data == null)
                return;
            try { _ui.BeginInvoke(() => SetClipboard(data)); }
            catch { /* uygulama kapanıyor */ }
        }
        finally
        {
            lock (_inFlight) _inFlight.Remove(e.FullPath);
        }
    }

    private readonly HashSet<string> _inFlight = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Dosya TAMAMEN yazılana kadar bekler (en çok ~15 sn). Eskiden ilk okunabilen anda okunuyordu;
    /// Windows dosyayı hâlâ yazarken okununca görüntünün alt yarısı gri çıkıyordu.
    /// Tamam sayılması için: boyut iki okuma arasında değişmemeli ve dosya kendi bitiş işaretiyle
    /// bitmeli (PNG: IEND, JPEG: FFD9). Kilit beklenmez: Snipping Tool dosyayı kaydettikten sonra da
    /// bir süre açık tutabiliyor; kilide bakınca bazı görüntüler hiç yakalanmıyordu.
    /// </summary>
    private static byte[]? ReadWhenComplete(string path, string ext)
    {
        long lastLen = -1;
        for (int i = 0; i < 60; i++)
        {
            Thread.Sleep(i < 10 ? 150 : 300);
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long len = fs.Length;
                if (len == 0 || len != lastLen) { lastLen = len; continue; }
                var data = new byte[len];
                fs.ReadExactly(data);
                if (IsComplete(data, ext))
                    return data;
            }
            catch (FileNotFoundException) { return null; }      // geçici dosyaydı, silindi/yeniden adlandırıldı
            catch (DirectoryNotFoundException) { return null; }
            catch (IOException) { /* hâlâ yazılıyor */ }
            catch (UnauthorizedAccessException) { /* kilitli */ }
            catch { return null; }
        }
        return null; // tamamlanmadı: yarım görüntüyü panoya koymaktansa hiç koyma
    }

    private static bool IsComplete(byte[] d, string ext)
    {
        if (ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            // PNG her zaman "IEND" parçası + 4 bayt CRC ile biter.
            return d.Length > 12 && d[^8] == (byte)'I' && d[^7] == (byte)'E' && d[^6] == (byte)'N' && d[^5] == (byte)'D';
        }
        if (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            // JPEG FF D9 ile biter (sonda birkaç dolgu baytı olabilir).
            for (int i = d.Length - 1; i >= Math.Max(1, d.Length - 64); i--)
                if (d[i - 1] == 0xFF && d[i] == 0xD9) return true;
            return false;
        }
        if (ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
        {
            // BMP başlığında dosya boyutu yazar.
            return d.Length >= 6 && BitConverter.ToUInt32(d, 2) <= d.Length;
        }
        return true;
    }

    private void SetClipboard(byte[] data)
    {
        try
        {
            using var ms = new MemoryStream(data);
            using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: true);
            using var bmp = new Bitmap(img); // akıştan bağımsız tam kopya
            var obj = new DataObject();
            obj.SetImage(bmp);
            // Çoğu modern uygulama (tarayıcı, Discord, Office) PNG biçimini tercih eder: kayıpsız ve şeffaflıklı.
            if (data.Length > 8 && data[0] == 0x89 && data[1] == (byte)'P' && data[2] == (byte)'N' && data[3] == (byte)'G')
                obj.SetData("PNG", false, new MemoryStream(data));
            // Pano başka bir program tarafından meşgulse 10 kez dene (eskiden ilk denemede vazgeçiliyordu).
            Clipboard.SetDataObject(obj, true, 10, 100);
            Copied?.Invoke();
        }
        catch { /* bozuk görüntü / pano sürekli meşgul: sessizce geç */ }
    }

    public void Dispose() => Stop();

    // ───────────── Bilinen klasör yolu ─────────────

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    private static string? KnownFolder(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out IntPtr p) != 0)
            return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }
}
