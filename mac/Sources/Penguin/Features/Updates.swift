import Foundation

/// Güncellemeler (Aşama M7a).
///
///  • Sistem raporu: tamamen ÇEVRİMDIŞI (system_profiler + dosya sistemi). Pencere açılınca okunur.
///  • İnternet SADECE kullanıcı "Güncellemeleri kontrol et" / "Güncelle" deyince:
///      - macOS:     /usr/sbin/softwareupdate -l   (kurulum Sistem Ayarları'na bırakılır: yönetici şifresi
///                   ve yeniden başlatma macOS'un kendi akışında olsun; Penguin asla yeniden başlatmaz)
///      - Homebrew:  brew outdated --json=v2  →  onaylananlar için  brew upgrade <ad>
///  • İş bitince hiçbir süreç / zamanlayıcı açık kalmaz. Arka planda otomatik kontrol YOK.
enum Updates {

    // ───────────── Sistem raporu (çevrimdışı) ─────────────

    struct SystemReport {
        var model = ""
        var chip = ""
        var memory = ""
        var macOS = ""
        var diskFree: Int64 = 0
        var diskTotal: Int64 = 0
        var batteryHealth: String?      // "Good" / "Service Recommended" …
        var batteryCapacity: String?    // "%96"
        var batteryCycles: Int?
    }

    static func systemReport() -> SystemReport {
        var r = SystemReport()
        // Seri numarası vb. kimlik bilgileri bilerek okunmaz / gösterilmez.
        if let hw = profiler("SPHardwareDataType")?.first {
            r.model = hw["machine_name"] as? String ?? ""
            r.chip = hw["chip_type"] as? String ?? hw["cpu_type"] as? String ?? ""
            r.memory = hw["physical_memory"] as? String ?? ""
        }
        let v = ProcessInfo.processInfo.operatingSystemVersion
        r.macOS = "\(v.majorVersion).\(v.minorVersion)" + (v.patchVersion > 0 ? ".\(v.patchVersion)" : "")
        if let values = try? URL(fileURLWithPath: "/").resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey, .volumeTotalCapacityKey]) {
            r.diskFree = values.volumeAvailableCapacityForImportantUsage ?? 0
            r.diskTotal = Int64(values.volumeTotalCapacity ?? 0)
        }
        for p in profiler("SPPowerDataType") ?? [] {
            guard let h = p["sppower_battery_health_info"] as? [String: Any] else { continue }
            r.batteryHealth = h["sppower_battery_health"] as? String
            r.batteryCapacity = h["sppower_battery_health_maximum_capacity"] as? String
            r.batteryCycles = h["sppower_battery_cycle_count"] as? Int
        }
        return r
    }

    private static func profiler(_ type: String) -> [[String: Any]]? {
        guard let out = Run.capture("/usr/sbin/system_profiler", [type, "-json"], timeout: 20).output,
              let json = try? JSONSerialization.jsonObject(with: out) as? [String: Any] else { return nil }
        return json[type] as? [[String: Any]]
    }

    // ───────────── macOS güncellemeleri ─────────────

    struct MacUpdate {
        let label: String
        let title: String
        let version: String
        let sizeKB: Int64
        let recommended: Bool
        let restart: Bool
    }

    /// nil → kontrol edilemedi (internet yok vb.).
    static func checkMacOS() -> [MacUpdate]? {
        let r = Run.capture("/usr/sbin/softwareupdate", ["-l"], timeout: 180, mergeErrors: true)
        guard r.status == 0, let out = r.output, let text = String(data: out, encoding: .utf8) else { return nil }
        return parseSoftwareUpdate(text)
    }

    /// "* Label: X" satırını izleyen "\tTitle: …, Version: …, Size: …KiB, Recommended: YES, Action: restart," satırı.
    static func parseSoftwareUpdate(_ text: String) -> [MacUpdate] {
        var result: [MacUpdate] = []
        var label: String?
        for raw in text.components(separatedBy: .newlines) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.hasPrefix("* Label:") {
                label = line.dropFirst("* Label:".count).trimmingCharacters(in: .whitespaces)
                continue
            }
            guard let l = label, line.hasPrefix("Title:") else { continue }
            var fields: [String: String] = [:]
            for part in line.components(separatedBy: ", ") {
                guard let colon = part.firstIndex(of: ":") else { continue }
                fields[String(part[..<colon]).trimmingCharacters(in: .whitespaces)] =
                    part[part.index(after: colon)...].trimmingCharacters(in: CharacterSet(charactersIn: " ,"))
            }
            let size = Int64((fields["Size"] ?? "").filter(\.isNumber)) ?? 0
            result.append(MacUpdate(label: l, title: fields["Title"] ?? l, version: fields["Version"] ?? "",
                                    sizeKB: size, recommended: fields["Recommended"]?.uppercased() == "YES",
                                    restart: fields["Action"]?.lowercased() == "restart"))
            label = nil
        }
        return result
    }

    // ───────────── Homebrew ─────────────

    struct BrewPackage {
        let name: String
        let installed: String
        let latest: String
        let isCask: Bool
        /// Kullanıcının kendi kurduğu (bağımlılık olarak gelmemiş) paket.
        let requested: Bool
    }

    /// Sadece bilinen sabit yerler (PATH'e güvenilmez).
    static var brewPath: String? {
        ["/opt/homebrew/bin/brew", "/usr/local/bin/brew"].first { FileManager.default.isExecutableFile(atPath: $0) }
    }

    private static func brewEnv(noUpdate: Bool) -> [String: String] {
        let bin = (brewPath.map { ($0 as NSString).deletingLastPathComponent }) ?? "/opt/homebrew/bin"
        var env = [
            "PATH": "\(bin):/usr/bin:/bin:/usr/sbin:/sbin",
            "HOME": NSHomeDirectory(),
            "HOMEBREW_NO_ENV_HINTS": "1",
            "HOMEBREW_NO_COLOR": "1",
            "LANG": "en_US.UTF-8",
        ]
        if noUpdate { env["HOMEBREW_NO_AUTO_UPDATE"] = "1" }
        return env
    }

    /// nil → kontrol edilemedi. Homebrew yoksa boş liste döner (çağıran brewPath'e bakar).
    static func checkBrew() -> [BrewPackage]? {
        guard let brew = brewPath else { return [] }
        // Paket listesini tazelemek için brew kendi otomatik güncellemesini yapar (internet; kullanıcı istedi).
        let r = Run.capture(brew, ["outdated", "--json=v2"], env: brewEnv(noUpdate: false), timeout: 300)
        guard r.status == 0, let out = r.output,
              let json = try? JSONSerialization.jsonObject(with: out) as? [String: Any] else { return nil }
        let leaves = Run.capture(brew, ["leaves", "--installed-on-request"], env: brewEnv(noUpdate: true), timeout: 60)
        let requested = Set((leaves.output.flatMap { String(data: $0, encoding: .utf8) } ?? "")
            .split(whereSeparator: \.isNewline).map(String.init))

        var result: [BrewPackage] = []
        for (key, cask) in [("formulae", false), ("casks", true)] {
            for p in json[key] as? [[String: Any]] ?? [] {
                guard let name = p["name"] as? String, isSafeName(name) else { continue }
                if p["pinned"] as? Bool == true { continue } // kullanıcı sabitlemiş: dokunma
                let installed = (p["installed_versions"] as? [String])?.last ?? "?"
                let latest = p["current_version"] as? String ?? "?"
                result.append(BrewPackage(name: name, installed: installed, latest: latest, isCask: cask,
                                          requested: cask || requested.contains(name)))
            }
        }
        return result.sorted { ($0.requested ? 0 : 1, $0.name) < ($1.requested ? 0 : 1, $1.name) }
    }

    /// brew'e verilecek ad bir komut satırı seçeneği gibi görünmesin ("-…") ve sadece paket adı karakterleri içersin.
    static func isSafeName(_ name: String) -> Bool {
        guard let first = name.first, first != "-" else { return false }
        return name.allSatisfy { $0.isLetter || $0.isNumber || "@+._-/".contains($0) }
    }

    /// Tek paketi günceller (internet). Dönüş: başarılı mı + hata olursa son satırlar.
    static func upgrade(_ p: BrewPackage, process: @escaping (Process) -> Void) -> (ok: Bool, message: String) {
        guard let brew = brewPath, isSafeName(p.name) else { return (false, "") }
        let r = Run.capture(brew, ["upgrade", p.isCask ? "--cask" : "--formula", p.name],
                            env: brewEnv(noUpdate: true), timeout: nil, mergeErrors: true, started: process)
        let text = r.output.flatMap { String(data: $0, encoding: .utf8) } ?? ""
        let tail = text.split(whereSeparator: { $0.isNewline }).suffix(3).joined(separator: "\n")
        return (r.status == 0, tail)
    }
}

/// Komut çalıştırıcı: tam yol, kabuk YOK, girdi /dev/null (şifre sorusunda takılmasın), isteğe bağlı süre sınırı.
enum Run {
    struct Result { let status: Int32; let output: Data? }

    static func capture(_ path: String, _ args: [String], env: [String: String]? = nil, timeout: TimeInterval?,
                        mergeErrors: Bool = false, started: ((Process) -> Void)? = nil) -> Result {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        if let env { p.environment = env }
        let pipe = Pipe()
        p.standardOutput = pipe
        p.standardError = mergeErrors ? pipe : FileHandle.nullDevice
        p.standardInput = FileHandle.nullDevice
        do { try p.run() } catch { return Result(status: -1, output: nil) }
        started?(p)

        var killer: DispatchWorkItem?
        if let timeout {
            let k = DispatchWorkItem { if p.isRunning { p.terminate() } }
            DispatchQueue.global().asyncAfter(deadline: .now() + timeout, execute: k)
            killer = k
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile() // boru dolup kilitlenmesin diye sonuna kadar oku
        p.waitUntilExit()
        killer?.cancel()
        return Result(status: p.terminationStatus, output: data)
    }
}
