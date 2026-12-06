import Foundation
import IOKit
import IOKit.hid

enum DeviceKind: Int { case headphones, mouse, keyboard, trackpad, gamepad, other }

/// Bir kablosuz cihazın pil durumu. Birden çok pili olabilir (AirPods: sol, sağ, kutu).
struct DeviceBatteryInfo {
    struct Part { let label: String; let percent: Int }
    var name: String
    var kind: DeviceKind
    var parts: [Part]              // boş → pil bilgisi yok
    var charging = false
    var connection: String
    var note: String?
}

/// Kablosuz cihazların pil seviyesi. SADECE OKUR; cihaz ayarlarına/ışıklarına dokunmaz, internet yok.
///  1) macOS'un Bluetooth bilgisi (system_profiler): AirPods (sol/sağ/kutu), kulaklıklar, fare,
///     klavye, oyun kolu… pilini macOS'a bildiren her Bluetooth cihazı.
///  2) IOKit "BatteryPercent" özelliği: Magic Mouse/Keyboard/Trackpad ve pilini HID ile bildirenler.
///  3) Razer (USB alıcı / kablo): Razer'ın kendi pil sorgusu (HID özellik raporu, sadece GET).
///  4) Diğer USB alıcılı cihazlar (HyperX vb.): standart HID pil alanı, sadece okunur.
/// Tam okuma pencere açılınca / Yenile'ye basınca yapılır. "Şarj süresi tahmini" açıksa 30 dakikada bir
/// HAFİF okuma yapılır: cihaza deneme-yanılma sorusu gitmez (Razer'a bilinen tek soru, standart HID'de
/// sadece daha önce pil verdiği görülen cihaz). Art arda sorular alıcıyı meşgul edip fareyi takılabiliyordu.
enum DeviceBattery {
    private static let lock = NSLock()
    /// Tam okumada öğrenilenler (hafif okuma sadece bunları sorar).
    private static var knownRazerTid: [Int: UInt8] = [:]
    private static var knownHID = Set<String>()

    static func readAll() -> (devices: [DeviceBatteryInfo], bluetoothOff: Bool) {
        lock.lock()
        defer { lock.unlock() }
        return readCore(light: false)
    }

    /// Arka plan (şarj tahmini) okuması. Pencere o sırada okuyorsa bu tur atlanır (nil).
    static func readLight() -> [DeviceBatteryInfo]? {
        guard lock.try() else { return nil }
        defer { lock.unlock() }
        return readCore(light: true).devices.filter { !$0.parts.isEmpty }
    }

    private static func readCore(light: Bool) -> (devices: [DeviceBatteryInfo], bluetoothOff: Bool) {
        var list: [DeviceBatteryInfo] = []
        let (bt, off) = readBluetooth()
        list += bt
        // Aynı cihaz iki kaynaktan gelirse pil bilgisi olanı tut.
        for d in readIOKit() {
            if let i = list.firstIndex(where: { sameDevice($0.name, d.name) }) {
                if list[i].parts.isEmpty { list[i].parts = d.parts; list[i].charging = d.charging }
            } else {
                list.append(d)
            }
        }
        list += readRazer(light: light)
        // Standart HID pil alanı (USB alıcılı kulaklık/fare/klavye — HyperX vb.)
        for d in readStandardHID(light: light) where !list.contains(where: { sameDevice($0.name, d.name) }) {
            list.append(d)
        }
        list.sort { ($0.parts.isEmpty ? 1 : 0, $0.kind.rawValue, $0.name) < ($1.parts.isEmpty ? 1 : 0, $1.kind.rawValue, $1.name) }
        return (list, off)
    }

    private static func sameDevice(_ a: String, _ b: String) -> Bool {
        InstalledApps.normalize(a) == InstalledApps.normalize(b)
    }

    // ───────────── 1) Bluetooth (system_profiler) ─────────────

    private static func readBluetooth() -> ([DeviceBatteryInfo], Bool) {
        guard let data = run("/usr/sbin/system_profiler", ["SPBluetoothDataType", "-json"]) else { return ([], false) }
        return parseBluetooth(data)
    }

    /// system_profiler çıktısını çözer (ayrı tutuldu: örnek veriyle test edilebilsin).
    static func parseBluetooth(_ data: Data) -> ([DeviceBatteryInfo], Bool) {
        guard let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let controllers = json["SPBluetoothDataType"] as? [[String: Any]]
        else { return ([], false) }

        var result: [DeviceBatteryInfo] = []
        var off = false
        for c in controllers {
            if let props = c["controller_properties"] as? [String: Any],
               (props["controller_state"] as? String) == "attrib_off" { off = true }
            for entry in (c["device_connected"] as? [[String: Any]]) ?? [] {
                for (name, value) in entry {
                    guard let info = value as? [String: Any] else { continue }
                    var parts: [DeviceBatteryInfo.Part] = []
                    // Bilinen sıralama: tek pil, sol, sağ, kutu; bilinmeyenler sona.
                    let order = ["Main", "Left", "Right", "Case"]
                    let keys = info.keys.filter { $0.hasPrefix("device_batteryLevel") }
                        .sorted { (order.firstIndex(of: suffix($0)) ?? 9) < (order.firstIndex(of: suffix($1)) ?? 9) }
                    for key in keys {
                        guard let raw = info[key] as? String, let pct = Int(raw.filter(\.isNumber)), (0...100).contains(pct)
                        else { continue }
                        parts.append(.init(label: partLabel(suffix(key)), percent: pct))
                    }
                    let minor = (info["device_minorType"] as? String) ?? ""
                    result.append(DeviceBatteryInfo(
                        name: name, kind: guessKind(name + " " + minor), parts: parts,
                        connection: "Bluetooth",
                        note: parts.isEmpty ? L.t("Bu cihaz pil seviyesini macOS'a bildirmiyor.",
                                                  "This device doesn't report its battery to macOS.") : nil))
                }
            }
        }
        return (result, off)
    }

    private static func suffix(_ key: String) -> String { String(key.dropFirst("device_batteryLevel".count)) }

    private static func partLabel(_ s: String) -> String {
        switch s {
        case "Left": return L.t("Sol", "Left")
        case "Right": return L.t("Sağ", "Right")
        case "Case": return L.t("Kutu", "Case")
        default: return ""
        }
    }

    // ───────────── 2) IOKit BatteryPercent ─────────────

    private static func readIOKit() -> [DeviceBatteryInfo] {
        var result: [DeviceBatteryInfo] = []
        let matching = IOServiceMatching("IOService") as NSMutableDictionary
        matching["IOPropertyExistsMatch"] = ["BatteryPercent"]
        var iterator: io_iterator_t = 0
        guard IOServiceGetMatchingServices(kIOMainPortDefault, matching, &iterator) == KERN_SUCCESS else { return [] }
        defer { IOObjectRelease(iterator) }
        var seen = Set<String>()
        while case let service = IOIteratorNext(iterator), service != 0 {
            defer { IOObjectRelease(service) }
            func prop(_ key: String) -> Any? {
                IORegistryEntrySearchCFProperty(service, kIOServicePlane, key as CFString, kCFAllocatorDefault,
                                                IOOptionBits(kIORegistryIterateRecursively | kIORegistryIterateParents))
            }
            guard let pct = (prop("BatteryPercent") as? NSNumber)?.intValue, (0...100).contains(pct) else { continue }
            let name = (prop("Product") as? String) ?? L.t("Kablosuz cihaz", "Wireless device")
            guard seen.insert(name).inserted else { continue }
            // BatteryStatusFlags: 3 = şarj oluyor (Apple aksesuarları)
            let flags = (prop("BatteryStatusFlags") as? NSNumber)?.intValue ?? 0
            let transport = (prop("Transport") as? String) ?? "Bluetooth"
            result.append(DeviceBatteryInfo(name: name, kind: guessKind(name), parts: [.init(label: "", percent: pct)],
                                            charging: flags == 3, connection: transport))
        }
        return result
    }

    // ───────────── 3) Razer (HID özellik raporu, sadece GET) ─────────────

    private static let razerVid = 0x1532
    /// 64 baytlık "kulaklık" protokolünü konuşan Razer ürünleri (sadece bunlara gönderilir).
    private static let headset64Pids: Set<Int> = [0x057C, 0x057D]
    /// Fare/klavye protokolünde cihaza göre değişen işlem kimlikleri; çalışan ilki kullanılır.
    private static let transactionIds: [UInt8] = [0x1F, 0x3F, 0xFF, 0x08]

    private static func readRazer(light: Bool) -> [DeviceBatteryInfo] {
        let manager = IOHIDManagerCreate(kCFAllocatorDefault, IOOptionBits(kIOHIDOptionsTypeNone))
        IOHIDManagerSetDeviceMatching(manager, [kIOHIDVendorIDKey: razerVid] as CFDictionary)
        guard let set = IOHIDManagerCopyDevices(manager) as? Set<IOHIDDevice>, !set.isEmpty else { return [] }

        var byPid: [Int: [IOHIDDevice]] = [:]
        for d in set {
            let pid = (IOHIDDeviceGetProperty(d, kIOHIDProductIDKey as CFString) as? NSNumber)?.intValue ?? 0
            byPid[pid, default: []].append(d)
        }
        var result: [DeviceBatteryInfo] = []
        for (pid, devices) in byPid {
            var name = devices.compactMap { IOHIDDeviceGetProperty($0, kIOHIDProductKey as CFString) as? String }
                .first { !$0.isEmpty } ?? String(format: "Razer 0x%04X", pid)
            name = name.replacingOccurrences(of: " USB", with: "").trimmingCharacters(in: .whitespaces)
            if !name.lowercased().hasPrefix("razer") { name = "Razer " + name }

            var supported = false
            var reading: (pct: Double?, charging: Bool, denied: Bool) = (nil, false, false)
            for d in devices {
                let featureSize = (IOHIDDeviceGetProperty(d, kIOHIDMaxFeatureReportSizeKey as CFString) as? NSNumber)?.intValue ?? 0
                if headset64Pids.contains(pid) ? featureSize >= 64 : featureSize >= 90 {
                    supported = true
                    reading = headset64Pids.contains(pid) ? queryHeadset(d, light: light) : queryMouseKeyboard(d, pid: pid, light: light)
                    if reading.pct != nil { break }
                }
            }
            guard supported else { continue }   // pil bilgisi olmayan (kablolu) bir Razer ürünü
            let note: String? = reading.pct != nil ? nil
                : reading.denied ? L.t("macOS izin vermedi: Sistem Ayarları › Gizlilik ve Güvenlik › Giriş İzleme'de Penguin'i aç.",
                                       "macOS denied access: turn on Penguin in System Settings › Privacy & Security › Input Monitoring.")
                : L.t("Kapalı, uykuda ya da alıcıya bağlı değil.", "Off, asleep or not connected to the receiver.")
            result.append(DeviceBatteryInfo(
                name: name, kind: guessKind(name),
                parts: reading.pct.map { [.init(label: "", percent: Int($0.rounded()))] } ?? [],
                charging: reading.charging,
                connection: reading.charging ? L.t("Kabloyla şarj oluyor", "Charging over cable") : L.t("Razer kablosuz alıcı", "Razer wireless receiver"),
                note: note))
        }
        return result
    }

    private static func open(_ d: IOHIDDevice) -> (ok: Bool, denied: Bool) {
        let r = IOHIDDeviceOpen(d, IOOptionBits(kIOHIDOptionsTypeNone))
        return (r == kIOReturnSuccess, r == kIOReturnNotPermitted)
    }

    private static func queryMouseKeyboard(_ d: IOHIDDevice, pid: Int, light: Bool) -> (Double?, Bool, Bool) {
        let o = open(d)
        guard o.ok else { return (nil, false, o.denied) }
        defer { IOHIDDeviceClose(d, IOOptionBits(kIOHIDOptionsTypeNone)) }
        // Hafif okumada tek kimlik (bilinen ya da en yaygını), tek deneme.
        let known = knownRazerTid[pid]
        let tids = light ? [known ?? transactionIds[0]] : (known.map { [$0] } ?? []) + transactionIds.filter { $0 != known }
        let attempts = light ? 1 : 3
        for tid in tids {
            guard let bat = razerQuery90(d, tid: tid, cls: 0x07, id: 0x80, attempts: attempts) else { continue }
            knownRazerTid[pid] = tid
            let chg = razerQuery90(d, tid: tid, cls: 0x07, id: 0x84, attempts: attempts)
            return (Double(bat[9]) / 255 * 100, chg?[9] == 1, false)   // hassas değer (0-255)
        }
        return (nil, false, false)
    }

    /// 90 baytlık Razer raporu (rapor kimliği 0): [1]=işlem no, [5]=arg sayısı, [6]=sınıf, [7]=komut, [88]=XOR(2..87).
    private static func razerQuery90(_ d: IOHIDDevice, tid: UInt8, cls: UInt8, id: UInt8, attempts: Int) -> [UInt8]? {
        var req = [UInt8](repeating: 0, count: 90)
        req[1] = tid; req[5] = 0x02; req[6] = cls; req[7] = id
        req[88] = req[2...87].reduce(0, ^)
        for _ in 0..<attempts {
            guard IOHIDDeviceSetReport(d, kIOHIDReportTypeFeature, 0, req, req.count) == kIOReturnSuccess else { return nil }
            usleep(60_000)
            var resp = [UInt8](repeating: 0, count: 90)
            var len = resp.count
            guard IOHIDDeviceGetReport(d, kIOHIDReportTypeFeature, 0, &resp, &len) == kIOReturnSuccess else { return nil }
            if resp[0] == 0x01 { usleep(60_000); continue }                   // meşgul: tekrar
            if resp[0] == 0x02 && resp[6] == cls && resp[7] == id { return resp }
            return nil
        }
        return nil
    }

    private static var headsetTid: UInt8 = 1

    private static func queryHeadset(_ d: IOHIDDevice, light: Bool) -> (Double?, Bool, Bool) {
        let o = open(d)
        guard o.ok else { return (nil, false, o.denied) }
        defer { IOHIDDeviceClose(d, IOOptionBits(kIOHIDOptionsTypeNone)) }
        let attempts = light ? 1 : 4
        guard let bat = razerQuery64(d, cls: 0x07, id: 0x80, attempts: attempts), bat[10] <= 100 else { return (nil, false, false) } // >100: bağlı değil
        let chg = razerQuery64(d, cls: 0x07, id: 0x84, attempts: attempts)
        return (Double(bat[10]), chg?[10] == 1, false)
    }

    /// 64 baytlık kulaklık raporu: [0]=0x07 (rapor kimliği), [2]=işlem no, [6]=arg sayısı, [7]=sınıf, [8]=komut, [62]=XOR(3..60).
    private static func razerQuery64(_ d: IOHIDDevice, cls: UInt8, id: UInt8, attempts: Int) -> [UInt8]? {
        for _ in 0..<attempts {
            let tid = headsetTid
            headsetTid &+= 1
            var req = [UInt8](repeating: 0, count: 64)
            req[0] = 0x07; req[2] = tid; req[6] = 0x02; req[7] = cls; req[8] = id
            req[62] = req[3...60].reduce(0, ^)
            guard IOHIDDeviceSetReport(d, kIOHIDReportTypeFeature, 0x07, req, req.count) == kIOReturnSuccess else { return nil }
            usleep(50_000)
            var resp = [UInt8](repeating: 0, count: 64)
            resp[0] = 0x07
            var len = resp.count
            guard IOHIDDeviceGetReport(d, kIOHIDReportTypeFeature, 0x07, &resp, &len) == kIOReturnSuccess else { return nil }
            let rc = resp[3...60].reduce(0, ^)
            if resp[0] == 0x07 && resp[1] != 0 && resp[2] == tid && resp[7] == cls && resp[8] == id && resp[62] == rc {
                return resp
            }
            usleep(50_000)
        }
        return nil
    }

    // ───────────── 4) Standart HID pil alanı (her marka) ─────────────

    /// USB ile bağlı (alıcılı ya da kablolu) cihazların standart HID pil alanı:
    /// "Battery Strength" (Generic Device Controls 0x06/0x20) ya da Battery System
    /// "AbsoluteStateOfCharge"/"RemainingCapacity" (0x85/0x65, 0x66). Sadece okunur.
    /// Apple aksesuarları (IOKit'ten gelir) ve Razer (kendi sorgusu) hariç.
    private static func readStandardHID(light: Bool) -> [DeviceBatteryInfo] {
        let manager = IOHIDManagerCreate(kCFAllocatorDefault, IOOptionBits(kIOHIDOptionsTypeNone))
        IOHIDManagerSetDeviceMatching(manager, nil)
        guard let set = IOHIDManagerCopyDevices(manager) as? Set<IOHIDDevice> else { return [] }

        var result: [DeviceBatteryInfo] = []
        var seen = Set<String>()
        for d in set {
            let vid = (IOHIDDeviceGetProperty(d, kIOHIDVendorIDKey as CFString) as? NSNumber)?.intValue ?? 0
            let transport = (IOHIDDeviceGetProperty(d, kIOHIDTransportKey as CFString) as? String) ?? ""
            guard vid != 0x05AC, vid != razerVid, vid != 0, transport == "USB" else { continue }
            guard let elements = IOHIDDeviceCopyMatchingElements(d, nil, IOOptionBits(kIOHIDOptionsTypeNone)) as? [IOHIDElement]
            else { continue }
            let battery = elements.filter { e in
                let page = IOHIDElementGetUsagePage(e), usage = IOHIDElementGetUsage(e)
                let type = IOHIDElementGetType(e)
                guard type == kIOHIDElementTypeFeature || type == kIOHIDElementTypeInput_Misc else { return false }
                return (page == 0x06 && usage == 0x20) || (page == 0x85 && (usage == 0x65 || usage == 0x66))
            }
            guard !battery.isEmpty else { continue }
            let name = (IOHIDDeviceGetProperty(d, kIOHIDProductKey as CFString) as? String) ?? L.t("USB cihazı", "USB device")
            guard seen.insert(name).inserted else { continue }
            if light && !knownHID.contains(name) { continue }   // arka planda sadece daha önce pil verenler

            var pct: Int?
            var denied = false
            let r = IOHIDDeviceOpen(d, IOOptionBits(kIOHIDOptionsTypeNone))
            if r == kIOReturnSuccess {
                // 0x00020000 = kIOHIDDeviceGetValueWithUpdate: değeri cihazdan taze iste (GET report)
                let valuePtr = UnsafeMutablePointer<Unmanaged<IOHIDValue>>.allocate(capacity: 1)
                defer { valuePtr.deallocate() }
                for e in battery {
                    guard IOHIDDeviceGetValueWithOptions(d, e, valuePtr, 0x0002_0000) == kIOReturnSuccess else { continue }
                    let v = valuePtr.pointee.takeUnretainedValue()
                    let raw = IOHIDValueGetIntegerValue(v)
                    let lo = IOHIDElementGetLogicalMin(e), hi = IOHIDElementGetLogicalMax(e)
                    let p = hi > lo && hi != 100 ? (raw - lo) * 100 / (hi - lo) : raw
                    if (0...100).contains(p) { pct = p; break }
                }
                IOHIDDeviceClose(d, IOOptionBits(kIOHIDOptionsTypeNone))
            } else {
                denied = r == kIOReturnNotPermitted
            }
            if pct != nil { knownHID.insert(name) }
            result.append(DeviceBatteryInfo(
                name: name, kind: guessKind(name), parts: pct.map { [.init(label: "", percent: $0)] } ?? [],
                connection: L.t("USB alıcı", "USB receiver"),
                note: pct != nil ? nil
                    : denied ? L.t("macOS izin vermedi: Sistem Ayarları › Gizlilik ve Güvenlik › Giriş İzleme'de Penguin'i aç.",
                                   "macOS denied access: turn on Penguin in System Settings › Privacy & Security › Input Monitoring.")
                    : L.t("Kapalı, uykuda ya da alıcıya bağlı değil.", "Off, asleep or not connected to the receiver.")))
        }
        return result
    }

    // ───────────── Yardımcılar ─────────────

    static func guessKind(_ text: String) -> DeviceKind {
        let n = text.lowercased()
        func any(_ words: [String]) -> Bool { words.contains { n.contains($0) } }
        if any(["speaker", "hoparlör", "soundbar", "flip", "charge 5", "boombox"]) { return .other }
        if any(["airpods", "headphone", "headset", "kulaklık", "buds", "beats", "earbuds", "blackshark", "kraken",
                "barracuda", "hammerhead", "hyperx cloud", "cloud iii", "cloud 3", "cloud alpha", "cloud flight", "wh-1000", "wf-1000", "jbl", "bose", "sony"]) { return .headphones }
        if any(["trackpad"]) { return .trackpad }
        if any(["mouse", "fare", "deathadder", "basilisk", "viper", "naga", "orochi", "cobra", "mamba", "pulsefire", "mx master", "mx anywhere"]) { return .mouse }
        if any(["keyboard", "klavye", "blackwidow", "huntsman", "deathstalker", "ornata", "alloy", "mx keys"]) { return .keyboard }
        if any(["controller", "gamepad", "dualsense", "dualshock", "xbox", "joy-con", "kumanda"]) { return .gamepad }
        return .other
    }

    /// Bir komut çalıştırıp çıktısını döndürür (en fazla 10 sn).
    private static func run(_ path: String, _ args: [String]) -> Data? {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        let pipe = Pipe()
        p.standardOutput = pipe
        p.standardError = FileHandle.nullDevice
        do { try p.run() } catch { return nil }
        let killer = DispatchWorkItem { if p.isRunning { p.terminate() } }
        DispatchQueue.global().asyncAfter(deadline: .now() + 10, execute: killer)
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        killer.cancel()
        return data
    }
}
