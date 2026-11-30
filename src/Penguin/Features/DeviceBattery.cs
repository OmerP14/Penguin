using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Penguin.Features;

internal enum DeviceKind { Mouse, Keyboard, Headset, Other }

/// <summary>Bir kablosuz cihazın pil durumu. Percent null → okunamadı (kapalı / bağlı değil).</summary>
internal sealed record DeviceBatteryInfo(string Name, DeviceKind Kind, int? Percent, bool Charging, string Connection, string? Note, double? Precise = null);

/// <summary>
/// Kablosuz cihazların pil seviyesi. SADECE OKUR; cihaz ayarlarına/ışıklarına dokunmaz.
///
///  1) Razer (USB alıcı / kablo): Razer'ın kendi "pil seviyesi" sorgusu (HID özellik raporu).
///     - Fare/klavye: 90 baytlık rapor, komut 07 80 (pil, 0-255) ve 07 84 (şarj).
///     - BlackShark V3 X kulaklık: 64 baytlık rapor (kimlik 0x07), komut 07 80 (pil, 0-100), 07 84 (şarj).
///     Protokol: açık kaynak OpenRazer sürücüsü ve topluluk notları.
///  2) Bluetooth: Windows'un Ayarlar'da gösterdiği pil özelliği (DEVPKEY_Bluetooth_Battery).
///
/// Sadece kullanıcı pencereyi açınca / yenileyince okunur; arka planda takip yok.
/// (Sık sorgu bazı kulaklıklarda bağlantıyı koparabildiği için bilerek seyrek.)
/// </summary>
internal static class DeviceBattery
{
    private const ushort RazerVid = 0x1532;

    /// <summary>64 baytlık "kulaklık" protokolünü konuşan Razer ürünleri (sadece bunlara gönderilir).</summary>
    private static readonly HashSet<ushort> Headset64Pids = new() { 0x057C, 0x057D };

    /// <summary>Fare/klavye protokolünde cihaza göre değişen işlem kimlikleri; çalışan ilki kullanılır.</summary>
    private static readonly byte[] TransactionIds = { 0x1F, 0x3F, 0xFF, 0x08 };

    private static readonly object ReadLock = new(); // aynı anda iki okuma cihaza karışık soru göndermesin

    public static List<DeviceBatteryInfo> ReadAll(CancellationToken ct)
    {
        lock (ReadLock) return ReadAllCore(ct);
    }

    private static List<DeviceBatteryInfo> ReadAllCore(CancellationToken ct)
    {
        var list = new List<DeviceBatteryInfo>();
        try { list.AddRange(ReadRazer(ct)); } catch { }
        try { list.AddRange(ReadBluetooth()); } catch { }
        return list
            .GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(d => d.Percent.HasValue).First()) // aynı cihaz birden çok yoldan görünürse okunabileni al
            .OrderBy(d => d.Kind).ThenBy(d => d.Name)
            .ToList();
    }

    // ───────────── Razer ─────────────

    private sealed record HidPath(string Path, ushort Pid, string Product, int FeatureLen);

    private static IEnumerable<DeviceBatteryInfo> ReadRazer(CancellationToken ct)
    {
        var byPid = EnumerateHid(RazerVid).GroupBy(h => h.Pid);
        foreach (var dev in byPid)
        {
            if (ct.IsCancellationRequested) yield break;
            string name = dev.Select(d => d.Product).FirstOrDefault(p => p.Length > 0) ?? L.T($"Razer cihazı (0x{dev.Key:X4})", $"Razer device (0x{dev.Key:X4})");
            name = name.Replace(" USB", "").Replace("Tenkeyless", "TKL").Trim();
            if (!name.StartsWith("Razer", StringComparison.OrdinalIgnoreCase)) name = "Razer " + name;
            var kind = GuessKind(name);

            (double? pct, bool charging) result = (null, false);
            bool supported = false;

            if (Headset64Pids.Contains(dev.Key))
            {
                foreach (var p in dev.Where(d => d.FeatureLen == 64))
                {
                    supported = true;
                    result = QueryHeadset(p.Path);
                    if (result.pct.HasValue) break;
                }
            }
            else
            {
                foreach (var p in dev.Where(d => d.FeatureLen == 91))
                {
                    supported = true;
                    result = QueryMouseKeyboard(p.Path);
                    if (result.pct.HasValue) break;
                }
            }
            if (!supported) continue; // pil bilgisi olmayan (kablolu) bir Razer ürünü: gösterme

            yield return new DeviceBatteryInfo(name, kind, result.pct is double v ? (int)Math.Round(v) : null, result.charging,
                result.charging ? L.T("Kabloyla şarj oluyor", "Charging over cable") : L.T("Razer kablosuz alıcı", "Razer wireless receiver"),
                result.pct is null ? L.T("Kapalı, uykuda ya da alıcıya bağlı değil.", "Off, asleep or not connected to the receiver.") : null, result.pct);
        }
    }

    private static (double?, bool) QueryMouseKeyboard(string path)
    {
        // Fare/klavye arayüzünü Windows özel kullanır; erişim hakkı istemeden açılan bağlantı
        // yine de özellik raporu gönderebilir.
        using var h = Open(path);
        if (h.IsInvalid) return (null, false);
        foreach (var tid in TransactionIds)
        {
            var bat = RazerQuery90(h, tid, 0x07, 0x80);
            if (bat is null) continue;
            var chg = RazerQuery90(h, tid, 0x07, 0x84);
            double pct = bat[9] / 255.0 * 100; // hassas değer (0,4 puan adım); tahmin için yuvarlanmaz
            return (pct, chg is not null && chg[9] == 1);
        }
        return (null, false);
    }

    /// <summary>90 baytlık Razer raporu (+1 bayt rapor kimliği 0). Sadece GET komutları.</summary>
    private static byte[]? RazerQuery90(SafeFileHandle h, byte tid, byte cls, byte id)
    {
        var req = new byte[91];
        req[2] = tid; req[6] = 0x02; req[7] = cls; req[8] = id;
        byte crc = 0;
        for (int k = 3; k < 89; k++) crc ^= req[k];
        req[89] = crc;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!HidD_SetFeature(h, req, req.Length)) return null;
            Thread.Sleep(60);
            var resp = new byte[91];
            if (!HidD_GetFeature(h, resp, resp.Length)) return null;
            var r = resp[1..];
            if (r[0] == 0x01) { Thread.Sleep(60); continue; }          // meşgul: tekrar
            if (r[0] == 0x02 && r[6] == cls && r[7] == id) return r;     // başarılı
            return null;
        }
        return null;
    }

    private static byte _headsetTid = 1;

    private static (double?, bool) QueryHeadset(string path)
    {
        using var h = Open(path);
        if (h.IsInvalid) return (null, false);
        var bat = RazerQuery64(h, 0x07, 0x80);
        if (bat is null || bat[10] > 100) return (null, false);      // >100: kulaklık alıcıya bağlı değil
        var chg = RazerQuery64(h, 0x07, 0x84);
        return ((double)bat[10], chg is not null && chg[10] == 1);
    }

    /// <summary>64 baytlık kulaklık raporu: [0]=0x07, [2]=işlem no, [6]=arg sayısı, [7]=sınıf, [8]=komut, [62]=XOR(3..60).</summary>
    private static byte[]? RazerQuery64(SafeFileHandle h, byte cls, byte id)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            byte tid = _headsetTid++;
            var req = new byte[64];
            req[0] = 0x07; req[2] = tid; req[6] = 0x02; req[7] = cls; req[8] = id;
            byte crc = 0;
            for (int k = 3; k <= 60; k++) crc ^= req[k];
            req[62] = crc;
            if (!HidD_SetFeature(h, req, 64)) return null;
            Thread.Sleep(50);

            var resp = new byte[64];
            resp[0] = 0x07;
            if (!HidD_GetFeature(h, resp, 64)) return null;
            byte rc = 0;
            for (int k = 3; k <= 60; k++) rc ^= resp[k];
            if (resp[0] == 0x07 && resp[1] != 0x00 && resp[2] == tid && resp[7] == cls && resp[8] == id && resp[62] == rc)
                return resp;
            Thread.Sleep(50);
        }
        return null;
    }

    private static SafeFileHandle Open(string path) =>
        CreateFile(path, 0, 3 /* paylaşımlı okuma+yazma */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);

    private static List<HidPath> EnumerateHid(ushort vid)
    {
        var result = new List<HidPath>();
        HidD_GetHidGuid(out Guid hidGuid);
        IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12 /* PRESENT | DEVICEINTERFACE */);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;
        try
        {
            var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref ifData); i++)
            {
                SetupDiGetDeviceInterfaceDetail(set, ref ifData, IntPtr.Zero, 0, out int need, IntPtr.Zero);
                if (need <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(need);
                string? path = null;
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref ifData, buf, need, out _, IntPtr.Zero))
                        path = Marshal.PtrToStringUni(buf + 4);
                }
                finally { Marshal.FreeHGlobal(buf); }
                if (path is null || !path.Contains($"vid_{vid:x4}", StringComparison.OrdinalIgnoreCase)) continue;

                using var h = Open(path);
                if (h.IsInvalid) continue;
                var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(h, ref attr)) continue;
                var name = new char[128];
                string product = HidD_GetProductString(h, name, 256) ? new string(name).TrimEnd('\0') : "";
                int feat = 0;
                if (HidD_GetPreparsedData(h, out IntPtr pp))
                {
                    var caps = new HIDP_CAPS();
                    HidP_GetCaps(pp, ref caps);
                    feat = caps.FeatureReportByteLength;
                    HidD_FreePreparsedData(pp);
                }
                result.Add(new HidPath(path, attr.ProductID, product, feat));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    // ───────────── Bluetooth (Windows'un pil özelliği) ─────────────

    private static IEnumerable<DeviceBatteryInfo> ReadBluetooth()
    {
        var batteryKey = new DEVPROPKEY { fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), pid = 2 };
        var nameKey = new DEVPROPKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 }; // FriendlyName
        var descKey = new DEVPROPKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 2 };  // DeviceDesc

        IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x6 /* PRESENT | ALLCLASSES */);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) yield break;
        var found = new List<DeviceBatteryInfo>();
        try
        {
            var info = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
            var buf = new byte[512];
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
            {
                if (!SetupDiGetDeviceProperty(set, ref info, ref batteryKey, out uint type, buf, buf.Length, out int size, 0) || size < 1)
                    continue;
                int pct = buf[0];
                if (pct > 100) continue;
                string name = ReadString(set, ref info, ref nameKey) ?? ReadString(set, ref info, ref descKey) ?? L.T("Bluetooth cihazı", "Bluetooth device");
                found.Add(new DeviceBatteryInfo(name, GuessKind(name), pct, false, "Bluetooth", null, pct));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        foreach (var d in found) yield return d;
    }

    private static string? ReadString(IntPtr set, ref SP_DEVINFO_DATA info, ref DEVPROPKEY key)
    {
        var buf = new byte[512];
        if (!SetupDiGetDeviceProperty(set, ref info, ref key, out _, buf, buf.Length, out int size, 0) || size < 2) return null;
        return System.Text.Encoding.Unicode.GetString(buf, 0, size).TrimEnd('\0');
    }

    private static DeviceKind GuessKind(string name)
    {
        string n = name.ToLowerInvariant();
        if (new[] { "mouse", "fare", "deathadder", "basilisk", "viper", "naga", "orochi", "cobra", "mamba", "lancehead", "atheris" }.Any(n.Contains)) return DeviceKind.Mouse;
        if (new[] { "keyboard", "klavye", "blackwidow", "huntsman", "deathstalker", "ornata", "cynosa" }.Any(n.Contains)) return DeviceKind.Keyboard;
        if (new[] { "headset", "kulaklık", "headphone", "buds", "blackshark", "kraken", "barracuda", "nari", "hammerhead", "airpods" }.Any(n.Contains)) return DeviceKind.Headset;
        return DeviceKind.Other;
    }

    // ───────────── P/Invoke ─────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] private static extern bool HidD_GetProductString(SafeFileHandle h, char[] b, int len);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pp);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr pp);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr pp, ref HIDP_CAPS c);
    [DllImport("hid.dll")] private static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll")] private static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int len);

    [DllImport("setupapi.dll")] private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
    [DllImport("setupapi.dll")] private static extern IntPtr SetupDiGetClassDevs(IntPtr g, IntPtr e, IntPtr w, int f);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int need, IntPtr dev);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInfo(IntPtr s, uint i, ref SP_DEVINFO_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceProperty(IntPtr s, ref SP_DEVINFO_DATA d, ref DEVPROPKEY key, out uint type, byte[] buf, int size, out int req, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);
}
