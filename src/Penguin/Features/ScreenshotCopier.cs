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
        if (!ImageExt.Contains(Path.GetExtension(e.FullPath)))
            return;

        // Dosya henüz yazılıyor olabilir: kısa aralıklarla birkaç kez dene.
        byte[]? data = null;
        for (int i = 0; i < 20 && data == null; i++)
        {
            try
            {
                Thread.Sleep(100);
                using var fs = new FileStream(e.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (fs.Length == 0) continue;
                data = new byte[fs.Length];
                fs.ReadExactly(data);
            }
            catch (IOException) { data = null; }
            catch { return; }
        }
        if (data == null)
            return;

        try
        {
            _ui.BeginInvoke(() => SetClipboard(data));
        }
        catch { /* uygulama kapanıyor */ }
    }

    private void SetClipboard(byte[] data)
    {
        try
        {
            using var ms = new MemoryStream(data);
            using var img = Image.FromStream(ms);
            Clipboard.SetImage(img); // pano kendi kopyasını alır
            Copied?.Invoke();
        }
        catch { /* pano meşgul / bozuk görüntü: sessizce geç */ }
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
