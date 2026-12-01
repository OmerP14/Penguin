using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Penguin;

/// <summary>
/// Junction / symlink saldırılarına dayanıklı dosya işlemleri (SECURITY.md).
/// Yol metnine güvenmez: dosyayı bağlantıyı TAKİP ETMEDEN açar, tanıtıcının (handle) GERÇEK yolunu
/// Windows'a sorar ve beklenen yerde değilse dokunmaz. Silme ve yazma aynı tanıtıcı üzerinden yapılır,
/// böylece kontrol ile işlem arasında yol değiştirilse bile (TOCTOU) başka bir dosyaya dokunulmaz.
/// Özellikle yönetici izniyle çalışan yardımcılar, kullanıcının yazabildiği klasörlere SADECE bununla yazar.
/// </summary>
internal static class SafeFile
{
    /// <summary>Program yönetici yardımcısı olarak mı çalışıyor? (Program.Main ayarlar)</summary>
    public static bool Elevated { get; set; }

    /// <summary>
    /// Pratik yollar için tam yol: Windows klasöründeki programlar uygulama klasöründen ya da çalışma
    /// klasöründen değil, her zaman System32 / Windows'tan çalıştırılır (DLL/EXE ele geçirme önlemi).
    /// </summary>
    public static string System32(string exe) => Path.Combine(Environment.SystemDirectory, exe);
    public static string WindowsDir(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), exe);

    // ───────────── Yol kontrolleri ─────────────

    /// <summary>
    /// Yolun kendisi ya da üst klasörlerinden biri junction / symlink (ad yönlendiren bir bağlantı) mı?
    /// Var olmayan parçalar atlanır. Okunamayan bir parça varsa güvenli tarafta kalıp true döner.
    /// OneDrive gibi bulut yer tutucuları ad yönlendirmediği için sayılmaz.
    /// </summary>
    public static bool HasLinkInPath(string path)
    {
        string p;
        try { p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); } catch { return true; }
        string root = Path.TrimEndingDirectorySeparator(Path.GetPathRoot(p) ?? "");
        for (string? d = p; !string.IsNullOrEmpty(d) && !d.Equals(root, StringComparison.OrdinalIgnoreCase); d = Path.GetDirectoryName(d))
        {
            var h = FindFirstFileW(d, out var data);
            if (h == INVALID_HANDLE)
            {
                int err = Marshal.GetLastWin32Error();
                if (err is 2 or 3) continue; // yok: sorun değil
                return true;
            }
            FindClose(h);
            if ((data.dwFileAttributes & (uint)FileAttributes.ReparsePoint) != 0 && (data.dwReserved0 & 0x20000000) != 0)
                return true; // IsReparseTagNameSurrogate: junction, symlink...
        }
        return false;
    }

    /// <summary>Klasörün gerçek (çözülmüş, uzun adlı) yolu; açılamazsa null.</summary>
    public static string? FinalDirectoryPath(string dir)
    {
        using var h = CreateFileW(dir, FILE_READ_ATTRIBUTES, ShareAll, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        return h.IsInvalid ? null : FinalPath(h);
    }

    // ───────────── Silme ─────────────

    /// <summary>
    /// Dosyayı SADECE gerçekten <paramref name="finalRoot"/> altındaysa siler (salt okunursa da).
    /// Klasörlere ve bağlantı dosyalarına dokunmaz. Kilitli / izinsiz dosyada false döner.
    /// </summary>
    public static bool DeleteFileUnder(string file, string finalRoot, out long length)
    {
        length = 0;
        using var h = CreateFileW(file, DELETE | FILE_READ_ATTRIBUTES | FILE_WRITE_ATTRIBUTES, ShareAll, IntPtr.Zero,
            OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (h.IsInvalid) return false;
        if (!GetFileInformationByHandle(h, out var info)) return false;
        if ((info.dwFileAttributes & (uint)(FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return false;

        string? final = FinalPath(h);
        if (final is null || !final.StartsWith(Path.TrimEndingDirectorySeparator(finalRoot) + "\\", StringComparison.OrdinalIgnoreCase))
            return false; // dosya beklenen klasörde değil (bağlantıyla başka yere yönlendirilmiş): dokunma

        if ((info.dwFileAttributes & (uint)FileAttributes.ReadOnly) != 0)
        {
            uint attrs = info.dwFileAttributes & ~(uint)FileAttributes.ReadOnly;
            var basic = new FILE_BASIC_INFO { FileAttributes = attrs == 0 ? (uint)FileAttributes.Normal : attrs };
            if (!SetFileInformationByHandle(h, FileBasicInfo, ref basic, (uint)Marshal.SizeOf<FILE_BASIC_INFO>())) return false;
        }
        var disp = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
        if (!SetFileInformationByHandle(h, FileDispositionInfo, ref disp, (uint)Marshal.SizeOf<FILE_DISPOSITION_INFO>())) return false;
        length = ((long)info.nFileSizeHigh << 32) | info.nFileSizeLow;
        return true; // tanıtıcı kapanınca silinir
    }

    // ───────────── Yazma ─────────────

    /// <summary>YENİ bir dosya oluşturup yazar (dosya zaten varsa yazmaz). Bağlantıyla başka yere gidiyorsa geri siler.</summary>
    public static bool WriteNew(string path, byte[] content)
    {
        using var h = CreateFileW(path, GENERIC_WRITE | DELETE | FILE_READ_ATTRIBUTES, 0, IntPtr.Zero,
            CREATE_NEW, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (h.IsInvalid) return false;
        if (!IsWhereExpected(h, path))
        {
            var disp = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
            SetFileInformationByHandle(h, FileDispositionInfo, ref disp, (uint)Marshal.SizeOf<FILE_DISPOSITION_INFO>());
            return false;
        }
        using var fs = new FileStream(h, FileAccess.Write);
        fs.Write(content);
        return true;
    }

    public static bool WriteNew(string path, string text) => WriteNew(path, new UTF8Encoding(false).GetBytes(text));

    /// <summary>
    /// Dosyanın sonuna ekler (yoksa oluşturur). Dosya bir bağlantıysa, başka bir dosyaya sabit bağlantıysa
    /// (hard link) ya da beklenen klasörde değilse yazmaz.
    /// </summary>
    public static bool Append(string path, string text)
    {
        byte[] bytes = new UTF8Encoding(false).GetBytes(text);
        var h = CreateFileW(path, GENERIC_WRITE | FILE_READ_ATTRIBUTES, FILE_SHARE_READ, IntPtr.Zero,
            OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (h.IsInvalid && Marshal.GetLastWin32Error() == 2)
        {
            h.Dispose();
            return WriteNew(path, new UTF8Encoding(true).GetPreamble().Concat(bytes).ToArray());
        }
        using (h)
        {
            if (h.IsInvalid) return false;
            if (!GetFileInformationByHandle(h, out var info)) return false;
            if ((info.dwFileAttributes & (uint)FileAttributes.ReparsePoint) != 0 || info.nNumberOfLinks != 1) return false;
            if (!IsWhereExpected(h, path)) return false;
            using var fs = new FileStream(h, FileAccess.Write);
            fs.Seek(0, SeekOrigin.End);
            fs.Write(bytes);
            return true;
        }
    }

    /// <summary>Açık dosya, gerçekten istenen klasörde ve istenen adla mı? (klasör yolunda bağlantı da olmamalı)</summary>
    private static bool IsWhereExpected(SafeFileHandle h, string path)
    {
        string full = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(full);
        if (dir is null) return false;
        string? final = FinalPath(h);
        string? finalDir = FinalDirectoryPath(dir);
        if (final is null || finalDir is null || HasLinkInPath(dir)) return false;
        return final.Equals(Path.Combine(finalDir, Path.GetFileName(full)), StringComparison.OrdinalIgnoreCase);
    }

    private static string? FinalPath(SafeFileHandle h)
    {
        var sb = new StringBuilder(1024);
        uint n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
        if (n == 0 || n >= sb.Capacity) return null;
        string s = sb.ToString();
        if (s.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + s[8..];
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) return s[4..];
        return s;
    }

    // ───────────── Win32 ─────────────

    private const uint GENERIC_WRITE = 0x40000000, DELETE = 0x00010000, FILE_READ_ATTRIBUTES = 0x80, FILE_WRITE_ATTRIBUTES = 0x100;
    private const uint FILE_SHARE_READ = 1, ShareAll = 7;
    private const uint CREATE_NEW = 1, OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000, FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const int FileBasicInfo = 0, FileDispositionInfo = 4;
    private static readonly IntPtr INVALID_HANDLE = new(-1);

    // Pack = 4: FILETIME iki DWORD'dur, 8 bayta hizalanmaz.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint dwFileAttributes;
        public long ftCreationTime, ftLastAccessTime, ftLastWriteTime;
        public uint dwVolumeSerialNumber, nFileSizeHigh, nFileSizeLow, nNumberOfLinks, nFileIndexHigh, nFileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_BASIC_INFO { public long CreationTime, LastAccessTime, LastWriteTime, ChangeTime; public uint FileAttributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_DISPOSITION_INFO { public byte DeleteFile; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct WIN32_FIND_DATAW
    {
        public uint dwFileAttributes;
        public long ftCreationTime, ftLastAccessTime, ftLastWriteTime;
        public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder path, uint size, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle h, out BY_HANDLE_FILE_INFORMATION info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle h, int cls, ref FILE_DISPOSITION_INFO info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle h, int cls, ref FILE_BASIC_INFO info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileW(string name, out WIN32_FIND_DATAW data);

    [DllImport("kernel32.dll")]
    private static extern bool FindClose(IntPtr h);
}
