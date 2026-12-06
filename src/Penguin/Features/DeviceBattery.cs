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
///  2) Bluetooth (klasik, ör. AirPods): Windows'un Ayarlar'da gösterdiği pil özelliği (DEVPKEY_Bluetooth_Battery).
///  3) Bluetooth LE: standart "Pil Servisi" (GATT 0x180F, özellik 0x2A19) — çoğu BLE fare/klavye/kulaklık.
///  4) Standart HID pil bilgisi (USB alıcılı kulaklıklar, ör. HyperX): rapor tanımında pil kullanımı
///     (Generic Device 0x06/0x20 ya da Battery System 0x85/0x65-0x66) olan cihazlardan sadece OKUNUR (GET).
///
/// Tam okuma sadece kullanıcı pencereyi açınca / yenileyince yapılır.
/// Arka plan okuması (30 dakikada bir, şarj tahmini için) HAFİFTİR: cihaza deneme-yanılma sorusu
/// gönderilmez. Razer'a sadece daha önce çalıştığı bilinen tek soru, standart HID'de sadece daha önce
/// pil verdiği görülen cihaz sorulur, Bluetooth LE'de Windows'un son bildiği değer kullanılır.
/// (Alıcıya art arda soru gitmesi fare/klavye girişini anlık dondurabiliyordu.)
/// </summary>
internal static class DeviceBattery
{
    private const ushort RazerVid = 0x1532;

    /// <summary>64 baytlık "kulaklık" protokolünü konuşan Razer ürünleri (sadece bunlara gönderilir).</summary>
    private static readonly HashSet<ushort> Headset64Pids = new() { 0x057C, 0x057D };

    /// <summary>Fare/klavye protokolünde cihaza göre değişen işlem kimlikleri; çalışan ilki kullanılır.</summary>
    private static readonly byte[] TransactionIds = { 0x1F, 0x3F, 0xFF, 0x08 };

    private static readonly object ReadLock = new(); // aynı anda iki okuma cihaza karışık soru göndermesin

    /// <summary>Tam okumada öğrenilenler; hafif okuma sadece bunları sorar.</summary>
    private static readonly Dictionary<ushort, byte> KnownRazerTid = new();          // PID → çalışan işlem kimliği
    private static readonly HashSet<(ushort, ushort)> KnownHidBattery = new();       // pil veren (VID, PID)

    /// <param name="background">true: hafif okuma (cihaza deneme sorusu yok). Pencere açıkken false.</param>
    public static List<DeviceBatteryInfo> ReadAll(CancellationToken ct, bool background = false)
    {
        // Arka plan okuması, pencerenin okumasını beklemez: kilit alınamazsa bu turu atla.
        if (background)
        {
            if (!Monitor.TryEnter(ReadLock)) return new();
            try { return ReadAllCore(ct, true); } finally { Monitor.Exit(ReadLock); }
        }
        lock (ReadLock) return ReadAllCore(ct, false);
    }

    private static List<DeviceBatteryInfo> ReadAllCore(CancellationToken ct, bool light)
    {
        var list = new List<DeviceBatteryInfo>();
        try { list.AddRange(ReadRazer(ct, light)); } catch { }
        try { list.AddRange(ReadBluetooth()); } catch { }
        try { list.AddRange(ReadBleBattery(ct, light)); } catch { }
        try { list.AddRange(ReadStandardHid(ct, light)); } catch { }
        return list
            .GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(d => d.Percent.HasValue).First()) // aynı cihaz birden çok yoldan görünürse okunabileni al
            .OrderBy(d => d.Kind).ThenBy(d => d.Name)
            .ToList();
    }

    // ───────────── Razer ─────────────

    private sealed record HidPath(string Path, ushort Pid, string Product, int FeatureLen);

    private static IEnumerable<DeviceBatteryInfo> ReadRazer(CancellationToken ct, bool light)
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
                    result = QueryHeadset(p.Path, light);
                    if (result.pct.HasValue) break;
                }
            }
            else
            {
                foreach (var p in dev.Where(d => d.FeatureLen == 91))
                {
                    supported = true;
                    result = QueryMouseKeyboard(p.Path, dev.Key, light);
                    if (result.pct.HasValue) break;
                }
            }
            if (!supported) continue; // pil bilgisi olmayan (kablolu) bir Razer ürünü: gösterme
            if (light && result.pct is null) continue; // hafif okumada okunamayanı listeye koyma

            yield return new DeviceBatteryInfo(name, kind, result.pct is double v ? (int)Math.Round(v) : null, result.charging,
                result.charging ? L.T("Kabloyla şarj oluyor", "Charging over cable") : L.T("Razer kablosuz alıcı", "Razer wireless receiver"),
                result.pct is null ? L.T("Kapalı, uykuda ya da alıcıya bağlı değil.", "Off, asleep or not connected to the receiver.") : null, result.pct);
        }
    }

    private static (double?, bool) QueryMouseKeyboard(string path, ushort pid, bool light)
    {
        // Fare/klavye arayüzünü Windows özel kullanır; erişim hakkı istemeden açılan bağlantı
        // yine de özellik raporu gönderebilir.
        using var h = Open(path);
        if (h.IsInvalid) return (null, false);
        // Hafif okumada tek kimlik (bilinen ya da en yaygını), tek deneme.
        var tids = light ? new[] { KnownRazerTid.TryGetValue(pid, out var k) ? k : TransactionIds[0] }
                 : KnownRazerTid.TryGetValue(pid, out var known) ? TransactionIds.Prepend(known).Distinct().ToArray() : TransactionIds;
        int attempts = light ? 1 : 3;
        foreach (var tid in tids)
        {
            var bat = RazerQuery90(h, tid, 0x07, 0x80, attempts);
            if (bat is null) continue;
            KnownRazerTid[pid] = tid;
            var chg = RazerQuery90(h, tid, 0x07, 0x84, attempts);
            double pct = bat[9] / 255.0 * 100; // hassas değer (0,4 puan adım); tahmin için yuvarlanmaz
            return (pct, chg is not null && chg[9] == 1);
        }
        return (null, false);
    }

    /// <summary>90 baytlık Razer raporu (+1 bayt rapor kimliği 0). Sadece GET komutları.</summary>
    private static byte[]? RazerQuery90(SafeFileHandle h, byte tid, byte cls, byte id, int attempts)
    {
        var req = new byte[91];
        req[2] = tid; req[6] = 0x02; req[7] = cls; req[8] = id;
        byte crc = 0;
        for (int k = 3; k < 89; k++) crc ^= req[k];
        req[89] = crc;

        for (int attempt = 0; attempt < attempts; attempt++)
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

    private static (double?, bool) QueryHeadset(string path, bool light)
    {
        using var h = Open(path);
        if (h.IsInvalid) return (null, false);
        int attempts = light ? 1 : 4;
        var bat = RazerQuery64(h, 0x07, 0x80, attempts);
        if (bat is null || bat[10] > 100) return (null, false);      // >100: kulaklık alıcıya bağlı değil
        var chg = RazerQuery64(h, 0x07, 0x84, attempts);
        return ((double)bat[10], chg is not null && chg[10] == 1);
    }

    /// <summary>64 baytlık kulaklık raporu: [0]=0x07, [2]=işlem no, [6]=arg sayısı, [7]=sınıf, [8]=komut, [62]=XOR(3..60).</summary>
    private static byte[]? RazerQuery64(SafeFileHandle h, byte cls, byte id, int attempts)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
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
        foreach (var path in HidInterfacePaths())
        {
            if (!path.Contains($"vid_{vid:x4}", StringComparison.OrdinalIgnoreCase)) continue;
            using var h = Open(path);
            if (h.IsInvalid) continue;
            var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
            if (!HidD_GetAttributes(h, ref attr)) continue;
            string product = ProductString(h);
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
        return result;
    }

    /// <summary>Bağlı tüm HID arayüzlerinin yolları.</summary>
    private static List<string> HidInterfacePaths()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        return InterfacePaths(hidGuid).Select(p => p.Path).ToList();
    }

    /// <summary>Bir arayüz sınıfındaki şu an bağlı arayüzler: (yol, cihaz düğümü).</summary>
    private static List<(string Path, uint DevInst)> InterfacePaths(Guid classGuid)
    {
        var result = new List<(string, uint)>();
        IntPtr set = SetupDiGetClassDevs(ref classGuid, IntPtr.Zero, IntPtr.Zero, 0x12 /* PRESENT | DEVICEINTERFACE */);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;
        try
        {
            var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref classGuid, i, ref ifData); i++)
            {
                var info = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                SetupDiGetDeviceInterfaceDetail(set, ref ifData, IntPtr.Zero, 0, out int need, ref info);
                if (need <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(need);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref ifData, buf, need, out _, ref info)
                        && Marshal.PtrToStringUni(buf + 4) is string path)
                        result.Add((path, info.DevInst));
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    private static string ProductString(SafeFileHandle h)
    {
        var name = new char[128];
        return HidD_GetProductString(h, name, 256) ? new string(name).TrimEnd('\0').Trim() : "";
    }

    private static string ManufacturerString(SafeFileHandle h)
    {
        var name = new char[128];
        return HidD_GetManufacturerString(h, name, 256) ? new string(name).TrimEnd('\0').Trim() : "";
    }

    // ───────────── Standart HID pil bilgisi (HyperX vb.) ─────────────

    private const int HidpSuccess = 0x00110000;
    private const int ValueCapsSize = 72; // HIDP_VALUE_CAPS

    private static IEnumerable<DeviceBatteryInfo> ReadStandardHid(CancellationToken ct, bool light)
    {
        var found = new List<DeviceBatteryInfo>();
        var seen = new HashSet<(ushort, ushort)>();
        foreach (var path in HidInterfacePaths())
        {
            if (ct.IsCancellationRequested) break;
            using var h = Open(path);
            if (h.IsInvalid) continue;
            var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
            if (!HidD_GetAttributes(h, ref attr)) continue;
            if (attr.VendorID is 0 or RazerVid) continue;              // Razer kendi protokolüyle okunuyor
            if (seen.Contains((attr.VendorID, attr.ProductID))) continue; // aynı cihazın başka arayüzü
            if (light && !KnownHidBattery.Contains((attr.VendorID, attr.ProductID))) continue; // arka planda sadece bilinenler
            if (!HidD_GetPreparsedData(h, out IntPtr pp)) continue;
            int? pct = null;
            try
            {
                var caps = new HIDP_CAPS();
                if (HidP_GetCaps(pp, ref caps) != HidpSuccess) continue;
                if (caps.UsagePage is 0x84 or 0x85) continue;            // UPS / güç kaynağı: cihaz değil
                pct = ReadHidBattery(h, pp, caps);
            }
            finally { HidD_FreePreparsedData(pp); }
            if (pct is null) continue;

            seen.Add((attr.VendorID, attr.ProductID));
            KnownHidBattery.Add((attr.VendorID, attr.ProductID));
            string name = ProductString(h);
            if (name.Length == 0)
            {
                string mfr = ManufacturerString(h);
                name = mfr.Length > 0 ? L.T($"{mfr} cihazı", $"{mfr} device") : L.T($"Cihaz ({attr.VendorID:X4}:{attr.ProductID:X4})", $"Device ({attr.VendorID:X4}:{attr.ProductID:X4})");
            }
            // Bluetooth HID yolları hizmet kimliğini taşır: 1812 = BLE HID, 1124 = klasik HID.
            bool bt = path.Contains("00001812", StringComparison.OrdinalIgnoreCase) || path.Contains("00001124", StringComparison.OrdinalIgnoreCase);
            found.Add(new DeviceBatteryInfo(name, GuessKind(name), pct, false,
                bt ? "Bluetooth" : L.T("USB / kablosuz alıcı", "USB / wireless receiver"), null, pct));
        }
        return found;
    }

    /// <summary>Rapor tanımında pil kullanımı varsa değeri okur (sadece GET). Bulunamazsa null.</summary>
    private static int? ReadHidBattery(SafeFileHandle h, IntPtr pp, HIDP_CAPS caps)
    {
        // Önce özellik (Feature) raporları, sonra giriş (Input) raporları.
        foreach (var (type, count, len) in new[] { (2, caps.NumberFeatureValueCaps, caps.FeatureReportByteLength),
                                                   (0, caps.NumberInputValueCaps, caps.InputReportByteLength) })
        {
            if (count == 0 || len == 0) continue;
            var vc = new byte[count * ValueCapsSize];
            ushort n = count;
            if (HidP_GetValueCaps(type, vc, ref n, pp) != HidpSuccess) continue;
            for (int k = 0; k < n; k++)
            {
                int o = k * ValueCapsSize;
                ushort page = BitConverter.ToUInt16(vc, o);
                byte reportId = vc[o + 2];
                ushort link = BitConverter.ToUInt16(vc, o + 6);
                bool isRange = vc[o + 12] != 0;
                int lmin = BitConverter.ToInt32(vc, o + 40), lmax = BitConverter.ToInt32(vc, o + 44);
                ushort u1 = BitConverter.ToUInt16(vc, o + 56), u2 = isRange ? BitConverter.ToUInt16(vc, o + 58) : u1;
                if (BatteryUsage(page, u1, u2) is not ushort usage) continue;

                var report = new byte[len];
                report[0] = reportId;
                bool ok = type == 2 ? HidD_GetFeature(h, report, len) : HidD_GetInputReport(h, report, len);
                if (!ok) continue;
                if (HidP_GetUsageValue(type, page, link, usage, out uint raw, pp, report, (uint)len) != HidpSuccess) continue;
                long v = raw;
                long p = lmax > lmin && lmax != 100 ? (v - lmin) * 100 / (lmax - lmin) : v;
                if (p is >= 0 and <= 100) return (int)p;
            }
        }
        return null;
    }

    /// <summary>Generic Device 0x06 / Battery Strength 0x20; Battery System 0x85 / Relative 0x65, Absolute 0x66 State of Charge.</summary>
    private static ushort? BatteryUsage(ushort page, ushort lo, ushort hi)
    {
        ushort[] wanted = page switch { 0x06 => new ushort[] { 0x20 }, 0x85 => new ushort[] { 0x65, 0x66 }, _ => Array.Empty<ushort>() };
        foreach (var u in wanted) if (u >= lo && u <= hi) return u;
        return null;
    }

    // ───────────── Bluetooth LE: standart Pil Servisi ─────────────

    private static readonly Guid BatteryServiceGuid = new("0000180F-0000-1000-8000-00805F9B34FB");
    private static readonly Guid BatteryLevelGuid = new("00002A19-0000-1000-8000-00805F9B34FB");
    private const int GattCharSize = 36; // BTH_LE_GATT_CHARACTERISTIC
    private const uint DnDeviceDisconnected = 0x02000000;

    private static IEnumerable<DeviceBatteryInfo> ReadBleBattery(CancellationToken ct, bool light)
    {
        var found = new List<DeviceBatteryInfo>();
        var nameKey = new DEVPROPKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 }; // FriendlyName
        var descKey = new DEVPROPKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 2 };  // DeviceDesc
        foreach (var (path, devInst) in InterfacePaths(BatteryServiceGuid))
        {
            if (ct.IsCancellationRequested) break;
            // Pil servisi düğümünün üstü, cihazın kendisi (adı ve bağlantı durumu orada).
            if (CM_Get_Parent(out uint parent, devInst, 0) != 0) continue;
            string name = NodeString(parent, ref nameKey) ?? NodeString(parent, ref descKey) ?? L.T("Bluetooth cihazı", "Bluetooth device");
            bool connected = CM_Get_DevNode_Status(out uint status, out _, parent, 0) != 0 || (status & DnDeviceDisconnected) == 0;
            int? pct = connected ? ReadGattBattery(path, light) : null;
            if (light && pct is null) continue;
            found.Add(new DeviceBatteryInfo(name, GuessKind(name), pct, false, "Bluetooth LE",
                pct is null ? L.T("Bağlı değil ya da uykuda.", "Not connected or asleep.") : null, pct));
        }
        return found;
    }

    private static int? ReadGattBattery(string path, bool light)
    {
        using var h = CreateFile(path, 0x80000000 /* GENERIC_READ */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;
        BluetoothGATTGetCharacteristics(h, IntPtr.Zero, 0, null, out ushort count, 0);
        if (count == 0 || count > 64) return null;
        var chars = new byte[count * GattCharSize];
        if (BluetoothGATTGetCharacteristics(h, IntPtr.Zero, count, chars, out count, 0) != 0) return null;
        for (int k = 0; k < count; k++)
        {
            var c = chars.AsSpan(k * GattCharSize, GattCharSize).ToArray();
            bool isShort = c[4] != 0;
            bool isLevel = isShort ? BitConverter.ToUInt16(c, 8) == 0x2A19 : new Guid(c.AsSpan(8, 16)) == BatteryLevelGuid;
            if (!isLevel || c[29] == 0 /* IsReadable */) continue;
            // Tam okuma: önce cihazdan taze değer, olmazsa Windows'un son bildiği. Hafif: sadece son bilinen.
            var flagList = light ? new uint[] { 0x8 /* FORCE_READ_FROM_CACHE */ } : new uint[] { 0x4 /* FORCE_READ_FROM_DEVICE */, 0 };
            foreach (uint flags in flagList)
            {
                var val = new byte[64]; // BTH_LE_GATT_CHARACTERISTIC_VALUE: ULONG DataSize + Data
                if (BluetoothGATTGetCharacteristicValue(h, c, (uint)val.Length, val, out _, flags) != 0) continue;
                if (BitConverter.ToUInt32(val, 0) >= 1 && val[4] <= 100) return val[4];
            }
        }
        return null;
    }

    private static string? NodeString(uint devInst, ref DEVPROPKEY key)
    {
        var buf = new byte[512];
        int size = buf.Length;
        if (CM_Get_DevNode_Property(devInst, ref key, out _, buf, ref size, 0) != 0 || size < 2) return null;
        var s = System.Text.Encoding.Unicode.GetString(buf, 0, size).TrimEnd('\0').Trim();
        return s.Length > 0 ? s : null;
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
        if (new[] { "headset", "kulaklık", "headphone", "earbuds", "buds", "airpods", "blackshark", "kraken", "barracuda", "nari", "hammerhead",
                    "cloud", "arctis", "g435", "g733", "void", "virtuoso", "hs80", "wh-1000", "wf-1000" }.Any(n.Contains)) return DeviceKind.Headset;
        if (new[] { "mouse", "fare", "deathadder", "basilisk", "viper", "naga", "orochi", "cobra", "mamba", "lancehead", "atheris",
                    "pulsefire", "haste", "mx master", "mx anywhere", "g502", "g305", "g pro wireless", "superlight" }.Any(n.Contains)) return DeviceKind.Mouse;
        if (new[] { "keyboard", "klavye", "blackwidow", "huntsman", "deathstalker", "ornata", "cynosa", "alloy", "mx keys", "k70", "k100" }.Any(n.Contains)) return DeviceKind.Keyboard;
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
    [DllImport("hid.dll")] private static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] private static extern bool HidD_GetManufacturerString(SafeFileHandle h, char[] b, int len);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int reportType, byte[] caps, ref ushort len, IntPtr pp);
    [DllImport("hid.dll")] private static extern int HidP_GetUsageValue(int reportType, ushort page, ushort link, ushort usage, out uint value, IntPtr pp, byte[] report, uint len);

    [DllImport("BluetoothApis.dll")] private static extern int BluetoothGATTGetCharacteristics(SafeFileHandle h, IntPtr service, ushort count, byte[]? buf, out ushort actual, uint flags);
    [DllImport("BluetoothApis.dll")] private static extern int BluetoothGATTGetCharacteristicValue(SafeFileHandle h, byte[] ch, uint size, byte[] value, out ushort required, uint flags);

    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")] private static extern int CM_Get_DevNode_Property(uint devInst, ref DEVPROPKEY key, out uint type, byte[] buf, ref int size, uint flags);

    [DllImport("setupapi.dll")] private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
    [DllImport("setupapi.dll")] private static extern IntPtr SetupDiGetClassDevs(IntPtr g, IntPtr e, IntPtr w, int f);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int need, ref SP_DEVINFO_DATA dev);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInfo(IntPtr s, uint i, ref SP_DEVINFO_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceProperty(IntPtr s, ref SP_DEVINFO_DATA d, ref DEVPROPKEY key, out uint type, byte[] buf, int size, out int req, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);
}
