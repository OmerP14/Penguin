using System.Runtime.InteropServices;

namespace Penguin;

/// <summary>
/// Gerçek Windows dosya ikonları. Windows'un zaten bellekte tuttuğu sistem ikon listesinden
/// çizilir; Penguin kendi ikon kopyasını tutmaz (sadece "uzantı → sıra numarası" cache'i).
/// </summary>
internal static class ShellIcons
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("comctl32.dll")]
    private static extern bool ImageList_Draw(IntPtr himl, int i, IntPtr hdc, int x, int y, uint style);

    private const uint SHGFI_SYSICONINDEX = 0x4000;
    private const uint SHGFI_LARGEICON = 0x0;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    private const uint ILD_TRANSPARENT = 0x1;

    /// <summary>Kendi ikonu olan dosyalar: bunlar için dosyanın kendisine bakılır.</summary>
    private static readonly HashSet<string> OwnIconExt = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".lnk", ".ico", ".url", ".cpl", ".msc" };

    private static readonly Dictionary<string, int> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static IntPtr _imageList;

    public const int Size = 32;

    /// <summary>İkonu (x, y) noktasına 32×32 çizer.</summary>
    public static void Draw(Graphics g, string path, bool isFolder, int x, int y)
    {
        int index = IndexOf(path, isFolder);
        if (index < 0 || _imageList == IntPtr.Zero)
            return;
        IntPtr hdc = g.GetHdc();
        try { ImageList_Draw(_imageList, index, hdc, x, y, ILD_TRANSPARENT); }
        finally { g.ReleaseHdc(hdc); }
    }

    private static int IndexOf(string path, bool isFolder)
    {
        string ext = isFolder ? "" : Path.GetExtension(path);
        bool own = !isFolder && OwnIconExt.Contains(ext);
        string key = isFolder ? "<klasör>" : own ? path : ext;

        if (Cache.TryGetValue(key, out int cached))
            return cached;

        var info = new SHFILEINFO();
        uint flags = SHGFI_SYSICONINDEX | SHGFI_LARGEICON;
        string query;
        uint attrs;
        if (own)
        {
            query = path; attrs = 0; // dosyanın kendi ikonu
        }
        else
        {
            // Diske dokunmadan, sadece uzantıya göre.
            flags |= SHGFI_USEFILEATTRIBUTES;
            query = isFolder ? "klasor" : "x" + ext;
            attrs = isFolder ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
        }

        IntPtr himl = SHGetFileInfo(query, attrs, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        int index = himl == IntPtr.Zero ? -1 : info.iIcon;
        if (himl != IntPtr.Zero && _imageList == IntPtr.Zero)
            _imageList = himl; // sistem listesi: Windows'a ait, yok edilmez

        if (Cache.Count > 2000) Cache.Clear();
        Cache[key] = index;
        return index;
    }
}
