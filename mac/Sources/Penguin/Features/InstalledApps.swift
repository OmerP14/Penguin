import AppKit
import Security

/// Bu Mac'te "sahibi olan" her şeyin listesi: yüklü uygulamalar, çalışan uygulamalar,
/// komut satırı araçları ve macOS'un kendi bileşen adları. Artık taraması bununla eşleştirir.
/// Sadece tarama sırasında oluşturulur, tutulmaz.
struct InstalledApps {
    struct App {
        let bundleId: String      // küçük harf
        let name: String          // görünen ad
        let exec: String          // çalıştırılabilir dosya adı
        let teamId: String?       // imzalayan geliştirici (Group Containers için)
    }

    private(set) var apps: [App] = []
    /// Küçük harfli bundle id'ler.
    private(set) var bundleIds: Set<String> = []
    /// "com.microsoft" gibi üretici önekleri (bundle id'nin ilk iki parçası).
    private(set) var vendors: Set<String> = []
    private(set) var teamIds: Set<String> = []
    /// Normalleştirilmiş adlar: uygulama adı, çalıştırılabilir adı, bundle id'nin son parçası,
    /// üretici adı (com.google → google), PATH'teki komutlar.
    private(set) var names: Set<String> = []
    /// macOS'un kendi bileşen adları (framework, servis, sistem uygulaması) — normalleştirilmiş.
    private(set) var systemNames: Set<String> = []

    static func load() -> InstalledApps {
        var r = InstalledApps()
        let fm = FileManager.default
        let home = fm.homeDirectoryForCurrentUser.path

        // 1) .app paketleri: /Applications (ve bir alt klasörü), ~/Applications, Setapp vb.
        var appPaths: [String] = []
        for root in ["/Applications", home + "/Applications", "/Applications/Utilities", "/Applications/Setapp"] {
            guard let items = try? fm.contentsOfDirectory(atPath: root) else { continue }
            for item in items {
                let p = root + "/" + item
                if item.hasSuffix(".app") { appPaths.append(p); continue }
                // "/Applications/Microsoft Office/Word.app" gibi klasör içindeki uygulamalar
                if let sub = try? fm.contentsOfDirectory(atPath: p) {
                    appPaths += sub.filter { $0.hasSuffix(".app") }.map { p + "/" + $0 }
                }
            }
        }
        for p in appPaths { r.addApp(at: p) }

        // 2) Çalışan uygulamalar (kurulum yeri farklı olsa da sahibi var demektir).
        for app in NSWorkspace.shared.runningApplications {
            if let url = app.bundleURL, !appPaths.contains(url.path) { r.addApp(at: url.path) }
            else if let id = app.bundleIdentifier { r.addBundleId(id) }
        }

        // 3) Komut satırı araçları (PATH): python, node, dotnet, claude…
        let pathDirs = (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":").map(String.init)
            + ["/opt/homebrew/bin", "/usr/local/bin", home + "/.local/bin", home + "/.cargo/bin", home + "/.dotnet/tools"]
        for dir in Set(pathDirs) {
            for exe in (try? fm.contentsOfDirectory(atPath: dir)) ?? [] {
                r.names.insert(normalize(exe))
            }
        }
        // Homebrew'un kendisi
        if fm.fileExists(atPath: "/opt/homebrew/bin/brew") || fm.fileExists(atPath: "/usr/local/bin/brew") {
            r.names.insert("homebrew")
        }

        // 4) macOS'un kendi bileşenleri: bunlarla aynı adı taşıyan klasörler asla artık sayılmaz.
        let systemDirs = [
            "/System/Library/Frameworks", "/System/Library/PrivateFrameworks", "/System/Library/CoreServices",
            "/System/Library/CoreServices/Applications", "/System/Applications", "/System/Applications/Utilities",
            "/System/Library/PreferencePanes", "/System/Library/ExtensionKit/Extensions",
            "/usr/libexec", "/usr/sbin", "/usr/bin", "/System/Library/Services",
        ]
        for dir in systemDirs {
            for item in (try? fm.contentsOfDirectory(atPath: dir)) ?? [] {
                let base = (item as NSString).deletingPathExtension
                r.systemNames.insert(normalize(base))
            }
        }
        // macOS'un başlattığı tüm servisler (contactsd, identityservicesd, homeenergyd…): sistemin kendi
        // başlatma dosyalarındaki program adları. Bunlar framework'lerin derinlerinde durduğu için
        // yukarıdaki klasör listelerinde görünmez.
        for dir in ["/System/Library/LaunchAgents", "/System/Library/LaunchDaemons"] {
            for file in (try? fm.contentsOfDirectory(atPath: dir)) ?? [] where file.hasSuffix(".plist") {
                guard let plist = NSDictionary(contentsOfFile: dir + "/" + file) else { continue }
                var programs: [String] = []
                if let p = plist["Program"] as? String { programs.append(p) }
                if let args = plist["ProgramArguments"] as? [String], let first = args.first { programs.append(first) }
                for prog in programs { r.systemNames.insert(normalize((prog as NSString).lastPathComponent)) }
                if let label = plist["Label"] as? String, let last = label.split(separator: ".").last {
                    r.systemNames.insert(normalize(String(last)))
                }
            }
        }
        return r
    }

    private mutating func addApp(at path: String) {
        guard let bundle = Bundle(path: path), let id = bundle.bundleIdentifier else { return }
        let name = (bundle.object(forInfoDictionaryKey: "CFBundleDisplayName") as? String)
            ?? (bundle.object(forInfoDictionaryKey: "CFBundleName") as? String)
            ?? ((path as NSString).lastPathComponent as NSString).deletingPathExtension
        let exec = bundle.object(forInfoDictionaryKey: "CFBundleExecutable") as? String ?? ""
        let team = InstalledApps.teamId(of: path)
        apps.append(App(bundleId: id.lowercased(), name: name, exec: exec, teamId: team))
        addBundleId(id)
        names.insert(InstalledApps.normalize(name))
        names.insert(InstalledApps.normalize(((path as NSString).lastPathComponent as NSString).deletingPathExtension))
        if !exec.isEmpty { names.insert(InstalledApps.normalize(exec)) }
        if let team { teamIds.insert(team.lowercased()) }

        // Uygulamanın içindeki yardımcı uygulamalar/eklentiler de aynı sahibe aittir.
        for sub in ["Contents/PlugIns", "Contents/Library/LoginItems", "Contents/Helpers", "Contents/Frameworks"] {
            for item in (try? FileManager.default.contentsOfDirectory(atPath: path + "/" + sub)) ?? []
            where item.hasSuffix(".app") || item.hasSuffix(".appex") {
                if let b = Bundle(path: path + "/" + sub + "/" + item), let bid = b.bundleIdentifier { addBundleId(bid) }
            }
        }
    }

    private mutating func addBundleId(_ id: String) {
        let lower = id.lowercased()
        bundleIds.insert(lower)
        let parts = lower.split(separator: ".")
        if parts.count >= 2 {
            vendors.insert(parts[0] + "." + parts[1])
            names.insert(InstalledApps.normalize(String(parts[1])))   // com.google → google
        }
        if let last = parts.last { names.insert(InstalledApps.normalize(String(last))) }
    }

    /// Uygulamanın imzasındaki geliştirici ekibi (ör. Microsoft = UBF8T346G9). İmza doğrulanmaz, sadece okunur.
    private static func teamId(of path: String) -> String? {
        var code: SecStaticCode?
        guard SecStaticCodeCreateWithPath(URL(fileURLWithPath: path) as CFURL, [], &code) == errSecSuccess, let code
        else { return nil }
        var info: CFDictionary?
        guard SecCodeCopySigningInformation(code, SecCSFlags(rawValue: kSecCSSigningInformation), &info) == errSecSuccess,
              let dict = info as? [String: Any]
        else { return nil }
        return dict[kSecCodeInfoTeamIdentifier as String] as? String
    }

    /// Karşılaştırma için: küçük harf, sadece harf ve rakam ("Visual Studio Code" → "visualstudiocode").
    static func normalize(_ s: String) -> String {
        String(s.lowercased().unicodeScalars.filter { CharacterSet.alphanumerics.contains($0) }.map(Character.init))
    }

    // ───────────── Sahiplik soruları ─────────────

    /// Bundle id biçimli bir ad (com.firma.uygulama) yüklü bir şeye mi ait?
    /// Aynı üreticinin herhangi bir uygulaması yüklüyse de sahipli sayılır (temkinli).
    func ownsReverseDNS(_ id: String) -> Bool {
        let lower = id.lowercased()
        if bundleIds.contains(lower) { return true }
        for b in bundleIds where lower.hasPrefix(b + ".") || b.hasPrefix(lower + ".") { return true }
        let parts = lower.split(separator: ".").map(String.init)
        if parts.count >= 2, vendors.contains(parts[0] + "." + parts[1]) { return true }
        // Üretici ya da son parça yüklü bir uygulama/komut adıyla birebir aynıysa da sahipli:
        // "sh.brew.ollama" (brew kurulu), "com.vercel.cli" (vercel komutu var).
        if parts.count >= 2, names.contains(InstalledApps.normalize(parts[1])) { return true }
        if let last = parts.last, last.count >= 4, names.contains(InstalledApps.normalize(last)) { return true }
        return false
    }

    /// Düz bir ad ("Unity", "Code", "zoom.us") yüklü bir şeye mi ait?
    func ownsName(_ raw: String) -> Bool {
        let n = InstalledApps.normalize(raw)
        guard !n.isEmpty else { return true }
        if names.contains(n) || systemNames.contains(n) { return true }
        // Küçük harfle yazılıp "d" ile biten adlar (contactsd, cloudd…) Unix servis adlandırmasıdır:
        // macOS servisi olma ihtimali yüksek → temkinli davran, sahipli say.
        if raw == raw.lowercased(), raw.hasSuffix("d"), !raw.contains(" "), raw.count >= 4 { return true }
        // Kısmi eşleşme: "Hopper" ↔ "hopperdisassembler", "claude-cli-nodejs" ↔ "claude".
        // Çok kısa adlarla (≤3 harf) kısmi eşleşme yapılmaz, yanlış eşleşir.
        if n.count >= 4 {
            for name in names where name.count >= 4 && (name.contains(n) || n.contains(name)) { return true }
        }
        return false
    }

    func ownsTeam(_ team: String) -> Bool { teamIds.contains(team.lowercased()) }
}
