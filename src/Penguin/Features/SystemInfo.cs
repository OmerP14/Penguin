using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Penguin.Features;

/// <summary>Sistem raporunda bir satır. DriverDate varsa sürücü yaşı hesaplanır.</summary>
internal sealed record SysItem(string Group, string Title, string Detail, DateTime? DriverDate = null)
{
    /// <summary>2 yıldan eski sürücü.</summary>
    public bool IsOld => DriverDate is DateTime d && (DateTime.Now - d).TotalDays > 730;
}

/// <summary>
/// Bilgisayarın donanımı ve sürücüleri — TAMAMEN ÇEVRİMDIŞI (registry + SetupAPI, sadece okuma).
/// </summary>
internal static class SystemInfo
{
    public const string HardwareGroup = "Donanım";
    public const string DriverGroup = "Sürücüler";

    private static readonly (Guid Class, string Label, bool SkipMicrosoft)[] DriverClasses =
    {
        (new("4d36e968-e325-11ce-bfc1-08002be10318"), L.T("Ekran kartı", "Graphics card"), false),
        (new("4d36e972-e325-11ce-bfc1-08002be10318"), L.T("Ağ", "Network"), true),
        (new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974"), "Bluetooth", true),
        (new("4d36e96c-e325-11ce-bfc1-08002be10318"), L.T("Ses", "Audio"), true),
        (new("4d36e97b-e325-11ce-bfc1-08002be10318"), L.T("Depolama", "Storage"), true),
    };

    public static List<SysItem> Read()
    {
        var list = new List<SysItem>();
        try { list.AddRange(Hardware()); } catch { }
        try { list.AddRange(Drivers()); } catch { }
        return list;
    }

    private static IEnumerable<SysItem> Hardware()
    {
        // Windows
        using (var nt = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
        {
            string build = nt?.GetValue("CurrentBuild") as string ?? "";
            string product = int.TryParse(build, out int b) && b >= 22000 ? "Windows 11" : "Windows 10";
            string edition = (nt?.GetValue("EditionID") as string) is { } ed ? " " + ed : "";
            string disp = nt?.GetValue("DisplayVersion") as string ?? "";
            string ubr = nt?.GetValue("UBR") is int u ? "." + u : "";
            yield return new SysItem(HardwareGroup, "Windows", L.T($"{product}{edition} {disp} (derleme {build}{ubr})", $"{product}{edition} {disp} (build {build}{ubr})").Trim());
        }

        // İşlemci
        using (var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
        {
            string name = (cpu?.GetValue("ProcessorNameString") as string ?? L.T("Bilinmiyor", "Unknown")).Trim();
            yield return new SysItem(HardwareGroup, L.T("İşlemci", "Processor"), L.T($"{name}, {Environment.ProcessorCount} iş parçacığı", $"{name}, {Environment.ProcessorCount} threads"));
        }

        // RAM
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
            yield return new SysItem(HardwareGroup, L.T("Bellek (RAM)", "Memory (RAM)"), $"{Math.Round(mem.ullTotalPhys / (1024.0 * 1024 * 1024))} GB");

        // Anakart + BIOS
        using (var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
        {
            if (bios != null)
            {
                string board = $"{bios.GetValue("BaseBoardManufacturer")} {bios.GetValue("BaseBoardProduct")}".Trim();
                if (board.Length > 0) yield return new SysItem(HardwareGroup, L.T("Anakart", "Motherboard"), board);
                string ver = bios.GetValue("BIOSVersion") as string ?? "";
                DateTime? date = DateTime.TryParse(bios.GetValue("BIOSReleaseDate") as string, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var d) ? d : null;
                yield return new SysItem(HardwareGroup, "BIOS", $"{bios.GetValue("BIOSVendor")} {ver}".Trim(), date);
            }
        }
    }

    private static IEnumerable<SysItem> Drivers()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (cls, label, skipMs) in DriverClasses)
        {
            var g = cls;
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x2 /* PRESENT */);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) continue;
            try
            {
                var info = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
                {
                    string? name = GetString(set, ref info, Key("a45c254e-df1c-4efd-8020-67d146a850e0", 14))
                                ?? GetString(set, ref info, Key("a45c254e-df1c-4efd-8020-67d146a850e0", 2));
                    string? version = GetString(set, ref info, Key("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 3));
                    string? provider = GetString(set, ref info, Key("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 9));
                    DateTime? date = GetFileTime(set, ref info, Key("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 2));
                    if (name is null || version is null) continue;
                    if (skipMs && provider is not null && provider.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) continue; // Windows'un kendi genel sürücüleri
                    if (!seen.Add(name)) continue;
                    yield return new SysItem(DriverGroup, $"{label}: {name}", L.T($"{provider ?? "?"}, sürüm {version}", $"{provider ?? "?"}, version {version}"), date);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }
    }

    // ───────────── P/Invoke ─────────────

    private static DEVPROPKEY Key(string g, uint pid) => new() { fmtid = new Guid(g), pid = pid };

    private static string? GetString(IntPtr set, ref SP_DEVINFO_DATA info, DEVPROPKEY key)
    {
        var buf = new byte[1024];
        if (!SetupDiGetDeviceProperty(set, ref info, ref key, out _, buf, buf.Length, out int size, 0) || size < 2) return null;
        string s = System.Text.Encoding.Unicode.GetString(buf, 0, size).TrimEnd('\0').Trim();
        return s.Length == 0 ? null : s;
    }

    private static DateTime? GetFileTime(IntPtr set, ref SP_DEVINFO_DATA info, DEVPROPKEY key)
    {
        var buf = new byte[8];
        if (!SetupDiGetDeviceProperty(set, ref info, ref key, out _, buf, buf.Length, out int size, 0) || size != 8) return null;
        try { return DateTime.FromFileTimeUtc(BitConverter.ToInt64(buf, 0)).ToLocalTime(); } catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("setupapi.dll")] private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInfo(IntPtr s, uint i, ref SP_DEVINFO_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceProperty(IntPtr s, ref SP_DEVINFO_DATA d, ref DEVPROPKEY key, out uint type, byte[] buf, int size, out int req, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
}
