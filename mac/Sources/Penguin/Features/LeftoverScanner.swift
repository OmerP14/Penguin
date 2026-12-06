import Foundation

/// Temizlik listesindeki bir kalem.
final class CleanItem {
    enum Group: Int, CaseIterable { case sure, maybe, caches, dev }
    /// Nasıl temizlenir: klasör/dosya Çöp'e gider (geri alınabilir) ya da sadece İÇİ kalıcı silinir.
    enum Kind { case trash, contents }

    let title: String
    var detail: String
    let paths: [String]
    let group: Group
    let kind: Kind
    var size: Int64 = 0
    var newest: Date?
    var checked: Bool
    /// Uygulamanın simgesini göstermek için (bilinen bundle id ya da ad).
    let hint: String
    /// macOS koruması: Tam Disk Erişimi olmadan silinemez (işaretsiz gelir, 🔒 gösterilir).
    var locked = false
    /// Program kaldır'da az önce kaldırılan uygulamaya ait (kaldırmayla birlikte otomatik Çöp'e gider).
    var fromRemovedApp = false

    init(title: String, detail: String, paths: [String], group: Group, kind: Kind, checked: Bool, hint: String = "") {
        self.title = title
        self.detail = detail
        self.paths = paths
        self.group = group
        self.kind = kind
        self.checked = checked
        self.hint = hint
    }
}

/// Kaldırılmış uygulamaların artıklarını ve gereksiz önbellekleri bulur. SADECE bulur; silmez.
///
/// Nasıl: `~/Library` altındaki bilinen yerlerin 1. seviye öğeleri yüklü uygulamalarla eşleştirilir.
/// Hiçbir yüklü/çalışan uygulamaya, komut satırı aracına ya da macOS bileşenine ait olmayanlar adaydır.
///  🟢 Kesin: bilinen bir uygulamanın (KnownApps) artığı ve o uygulama yüklü değil; ya da sahipsiz,
///     uzun süredir dokunulmamış (kimlikli adlarda 30 gün, düz adlarda 90 gün) ve kullanıcı verisi
///     barındırabilen bir yerde (Application Support, Containers, Group Containers) değil.
///  🟡 Belki: sahipsiz ama yakın zamanda değişmiş. Varsayılan işaretsiz.
/// İçinde proje olan, sembolik bağlantı olan ya da korunan adlı her şey listeden çıkar.
enum LeftoverScanner {
    static var library: String { SafetyGuard.library }

    /// Taranan yerler ve düz adlara (Unity, Focusrite…) bakılıp bakılmayacağı.
    /// Düz adlı öğeler Ayarlar/Containers gibi yerlerde çoğunlukla macOS servisleridir → sadece kimlikli adlar.
    static let roots: [(dir: String, plainNames: Bool)] = [
        ("Application Support", true), ("Caches", true), ("Logs", true),
        ("Preferences", false), ("Containers", false), ("Group Containers", false),
        ("Saved Application State", false), ("HTTPStorages", false), ("WebKit", false), ("LaunchAgents", false),
    ]
    static var rootPaths: [String] { roots.map { library + "/" + $0.dir } }

    /// Kullanıcı verisi barındırabilen yerler (belgeler, oyun kayıtları, sohbetler…). Buradaki sahipsiz
    /// öğeler ne kadar eski olursa olsun 🟢 olmaz; sadece bilinen uygulamalarda 🟢 olur.
    static let dataDirs: [String] = ["Application Support", "Containers", "Group Containers"]

    /// Geliştirici önbellekleri (silinince araçlar kendisi yeniden oluşturur). Varsayılan işaretsiz.
    static let devCaches: [(title: String, path: String)] = [
        ("Xcode DerivedData", "~/Library/Developer/Xcode/DerivedData"),
        ("Xcode iOS DeviceSupport", "~/Library/Developer/Xcode/iOS DeviceSupport"),
        ("Simülatör önbellekleri", "~/Library/Developer/CoreSimulator/Caches"),
        ("Swift paketleri önbelleği", "~/Library/Caches/org.swift.swiftpm"),
        ("Homebrew indirmeleri", "~/Library/Caches/Homebrew"),
        ("npm önbelleği", "~/.npm/_cacache"),
        ("Gradle önbelleği", "~/.gradle/caches"),
        ("pip önbelleği", "~/Library/Caches/pip"),
        ("CocoaPods önbelleği", "~/Library/Caches/CocoaPods"),
        ("Yarn önbelleği", "~/Library/Caches/Yarn"),
    ]

    private static let staleDNS: TimeInterval = 30 * 86400
    private static let stalePlain: TimeInterval = 90 * 86400
    private static let recentDays: TimeInterval = 7 * 86400

    static func expand(_ p: String) -> String {
        p.hasPrefix("~/") ? SafetyGuard.home + "/" + p.dropFirst(2) : library + "/" + p
    }

    // ───────────── Tarama ─────────────

    /// Penguin'in az önce kaldırdığı uygulama. Onun artıkları yeni değişmiş olsa da (hatta aynı
    /// üreticinin başka bir uygulaması yüklü olsa da) 🟢 ve `fromRemovedApp` işaretli gelir: kullanıcı
    /// kaldırmayı kendisi onayladı, Program kaldır bunları uygulamayla birlikte Çöp'e taşır.
    /// Proje içeren öğeler yine listeye girmez; silmeden önce Cleaner her yolu yeniden doğrular.
    struct RemovedApp {
        let bundleId: String          // küçük harf
        let names: Set<String>        // normalleştirilmiş ad / çalıştırılabilir adı (≥3 harf)
        let displayName: String

        init(bundleId: String, name: String, exec: String) {
            self.bundleId = bundleId.lowercased()
            displayName = name
            names = Set([name, exec].map(InstalledApps.normalize).filter { $0.count >= 3 })
        }

        /// Tarayıcının gruplama anahtarı bu uygulamaya mı ait?
        func matches(key: String, dns: Bool) -> Bool {
            if dns {
                var k = key.lowercased()
                if k.hasPrefix("team:") { k = k.split(separator: ":", maxSplits: 2).dropFirst(2).first.map(String.init) ?? "" }
                let id3 = bundleId.split(separator: ".").prefix(3).joined(separator: ".")
                return !k.isEmpty && (k == bundleId || k == id3 || k.hasPrefix(bundleId + "."))
            }
            return names.contains(InstalledApps.normalize(key))
        }
    }

    static func scan(justRemoved: RemovedApp? = nil, cancelled: () -> Bool = { false }) -> [CleanItem] {
        let fm = FileManager.default
        let installed = InstalledApps.load()
        var items: [CleanItem] = []
        var claimed = Set<String>()      // başka bir kalemde zaten olan yollar

        // 1) Bilinen uygulamalar
        for app in KnownApps.all {
            let isInstalled = app.bundlePrefixes.contains { p in installed.bundleIds.contains { $0.hasPrefix(p) } }
                || app.installedIfExists.contains { fm.fileExists(atPath: $0) }
                || app.installedIfCommand.contains { installed.names.contains(InstalledApps.normalize($0)) }
            let paths = app.paths.flatMap(expandPattern).filter { isCandidatePath($0) }
            paths.forEach { claimed.insert($0) }    // yüklü olsun olmasın, genel taramada tekrar ele alınmaz
            guard !isInstalled, !paths.isEmpty else { continue }
            let removed = justRemoved.map { r in app.bundlePrefixes.contains { r.bundleId.hasPrefix($0) } } ?? false
            items.append(CleanItem(title: app.name, detail: removed ? "removed" : "", paths: paths,
                                   group: app.sure ? .sure : .maybe, kind: .trash, checked: app.sure, hint: app.name))
        }

        // Geliştirici önbellekleri kendi grubunda gösterilir, sahipsiz taramasına girmez.
        let devPaths = Set(devCaches.map { expand($0.path) })
        claimed.formUnion(devPaths)

        // 2) Sahipsiz öğeler (kimliğe göre gruplanır: com.firma.uygulama ya da düz ad)
        var orphans: [String: (title: String, paths: [String], dns: Bool)] = [:]
        var orphanOrder: [String] = []
        var removedKeys = Set<String>()
        for root in roots {
            if cancelled() { return [] }
            let dir = library + "/" + root.dir
            for name in (try? fm.contentsOfDirectory(atPath: dir)) ?? [] {
                let path = dir + "/" + name
                guard !claimed.contains(path), isCandidatePath(path), !SafetyGuard.isProtectedName(name) else { continue }
                let (key, title, dns) = identity(of: name, in: root.dir)
                guard let key else { continue }
                if !dns && !root.plainNames { continue }
                let removed = justRemoved?.matches(key: key, dns: dns) ?? false
                if removed {
                    // Aynı kimlikle hâlâ yüklü bir kopya varsa yine de dokunma.
                    if installed.bundleIds.contains(key.lowercased()) { continue }
                    removedKeys.insert(key)
                } else if dns ? owned(dns: key, rawName: name, in: root.dir, installed) : installed.ownsName(key) { continue }
                if orphans[key] == nil { orphanOrder.append(key); orphans[key] = (removed ? justRemoved!.displayName : title, [], dns) }
                orphans[key]!.paths.append(path)
            }
        }
        var lonePrefs: [String] = []
        for key in orphanOrder {
            let o = orphans[key]!
            // Sadece tek bir ayar dosyasından oluşanlar tek kalemde toplanır (liste kalabalık olmasın).
            if !removedKeys.contains(key), o.paths.allSatisfy({ $0.hasPrefix(library + "/Preferences/") }) {
                lonePrefs += o.paths
                continue
            }
            o.paths.forEach { claimed.insert($0) }
            let item = CleanItem(title: o.title, detail: o.dns ? key : "", paths: o.paths,
                                 group: .maybe, kind: .trash, checked: false, hint: key)
            item.detail = removedKeys.contains(key) ? "removed" : o.dns ? "dns" : "plain"   // yaş kuralı ölçümden sonra uygulanır
            items.append(item)
        }
        if !lonePrefs.isEmpty {
            items.append(CleanItem(title: L.t("Sahipsiz ayar dosyaları", "Orphaned preference files"),
                                   detail: "prefs", paths: lonePrefs, group: .maybe, kind: .trash, checked: false))
        }

        // 3) Önbellekler ve günlükler
        let crash = library + "/Logs/DiagnosticReports"
        if fm.fileExists(atPath: crash) {
            items.append(CleanItem(title: L.t("Çökme raporları", "Crash reports"), detail: "",
                                   paths: [crash], group: .caches, kind: .contents, checked: true))
        }
        for name in (try? fm.contentsOfDirectory(atPath: library + "/Caches")) ?? [] {
            let path = library + "/Caches/" + name
            guard !claimed.contains(path), !devPaths.contains(path), isCandidatePath(path),
                  !SafetyGuard.isProtectedName(name), isDirectory(path) else { continue }
            items.append(CleanItem(title: name, detail: "", paths: [path], group: .caches, kind: .contents,
                                   checked: false, hint: name))
        }

        // 4) Geliştirici önbellekleri
        for dev in devCaches {
            let path = expand(dev.path)
            guard fm.fileExists(atPath: path), !SafetyGuard.hasSymlink(path) else { continue }
            items.append(CleanItem(title: dev.title, detail: "", paths: [path], group: .dev, kind: .contents, checked: false))
        }

        // 5) Boyut, son değişiklik, proje kontrolü (ağır kısım)
        var result: [CleanItem] = []
        for item in items {
            if cancelled() { return [] }
            var size: Int64 = 0
            var newest: Date?
            var project = false
            for p in item.paths {
                let m = measure(p)
                size += m.size
                if let n = m.newest, n > (newest ?? .distantPast) { newest = n }
                project = project || m.hasProject
            }
            // İçinde proje var → asla aday değil. Adıyla bilinen geliştirici önbellekleri hariç
            // (Swift/npm önbellekleri indirilen kütüphanelerin .git klasörlerini içerir).
            if project && item.group != .dev { continue }
            item.size = size
            item.newest = newest
            if size == 0 && item.kind == .contents { continue }   // boş önbellek göstermeye değmez

            // Az önce kaldırılan uygulamanın artıkları: 🟢 ve işaretli.
            if item.detail == "removed" {
                let r = CleanItem(title: item.title, detail: placesSummary(item.paths), paths: item.paths,
                                  group: .sure, kind: .trash, checked: true, hint: item.hint).with(size: size, newest: newest)
                r.fromRemovedApp = true
                result.append(r)
                continue
            }

            // Son 7 günde değişmiş bir şey hâlâ kullanılıyor olabilir → asla 🟢 değil (bilinenler dahil).
            let recentlyUsed = Date().timeIntervalSince(newest ?? .distantPast) < recentDays
            if item.group == .sure && recentlyUsed {
                item.detail = placesSummary(item.paths)
                result.append(CleanItem(title: item.title, detail: item.detail, paths: item.paths,
                                        group: .maybe, kind: .trash, checked: false, hint: item.hint)
                                .with(size: size, newest: newest))
                continue
            }

            // Yaş kuralı: uzun süredir dokunulmamış sahipsiz → 🟢
            if item.detail == "dns" || item.detail == "plain" {
                let limit = item.detail == "dns" ? staleDNS : stalePlain
                let age = Date().timeIntervalSince(newest ?? .distantPast)
                let inDataDir = item.paths.contains { p in dataDirs.contains { p.hasPrefix(library + "/" + $0 + "/") } }
                let sure = age > limit && !inDataDir
                result.append(CleanItem(title: item.title, detail: placesSummary(item.paths), paths: item.paths,
                                        group: sure ? .sure : .maybe, kind: .trash, checked: sure, hint: item.hint)
                                .with(size: size, newest: newest))
                continue
            }
            item.detail = placesSummary(item.paths)
            result.append(item)
        }
        // Tam Disk Erişimi yoksa korumalı yerlerdeki kalemler kilitli ve işaretsiz gelir.
        if !SafetyGuard.hasFullDiskAccess() {
            for item in result where item.paths.contains(where: SafetyGuard.needsFullDiskAccess) {
                item.locked = true
                item.checked = false
            }
        }
        // Önbelleklerde 1 MB altını gösterme (kalabalık olmasın)
        return result.filter { !($0.group == .caches && $0.kind == .contents && $0.size < 1_000_000 && $0.paths.first != crash) }
            .sorted { ($0.group.rawValue, -$0.size) < ($1.group.rawValue, -$1.size) }
    }

    // ───────────── Yardımcılar ─────────────

    /// "Preferences/com.unity3d.*" → eşleşen gerçek yollar.
    private static func expandPattern(_ pattern: String) -> [String] {
        let full = expand(pattern)
        guard full.hasSuffix("*") else { return FileManager.default.fileExists(atPath: full) ? [full] : [] }
        let dir = (full as NSString).deletingLastPathComponent
        let prefix = String((full as NSString).lastPathComponent.dropLast()).lowercased()
        return ((try? FileManager.default.contentsOfDirectory(atPath: dir)) ?? [])
            .filter { $0.lowercased().hasPrefix(prefix) }
            .map { dir + "/" + $0 }
    }

    /// Aday olabilir mi: yasak yol değil, sembolik bağlantı içermiyor.
    static func isCandidatePath(_ path: String) -> Bool {
        !SafetyGuard.isForbiddenPath(path, scanRoots: rootPaths) && !SafetyGuard.hasSymlink(path)
            && SafetyGuard.isOwnedByUser(path)
    }

    private static func isDirectory(_ path: String) -> Bool {
        var dir: ObjCBool = false
        return FileManager.default.fileExists(atPath: path, isDirectory: &dir) && dir.boolValue
    }

    private static let dnsTLDs: Set<String> = [
        "com", "org", "net", "io", "de", "us", "ru", "cx", "uk", "fr", "jp", "co", "me", "app", "dev", "sh",
        "ai", "tv", "ch", "nl", "se", "at", "it", "es", "eu", "info", "biz", "edu", "ca", "au", "in", "br",
        "cn", "kr", "pl", "be", "dk", "fi", "no", "cz", "tr", "is", "ly", "so", "to", "cc", "xyz", "pro",
    ]

    /// Öğenin kimliği: (gruplama anahtarı, görünen ad, kimlik biçimli mi).
    private static func identity(of rawName: String, in root: String) -> (String?, String, Bool) {
        var name = rawName
        for ext in [".plist", ".savedState", ".binarycookies"] where name.hasSuffix(ext) {
            name = String(name.dropLast(ext.count))
        }
        // Group Containers: "TAKIM.com.firma.x" ya da "group.com.firma.x"
        if root == "Group Containers" {
            if name.hasPrefix("group.") { name = String(name.dropFirst(6)) }
            else if let dot = name.firstIndex(of: "."), name.distance(from: name.startIndex, to: dot) == 10 {
                let rest = String(name[name.index(after: dot)...])
                // Takım önekini anahtarda tut ki aynı takımın öğeleri birlikte gruplansın
                return ("team:" + name[..<dot].lowercased() + ":" + rest.lowercased(), prettyTitle(rest), true)
            }
        }
        let parts = name.split(separator: ".")
        if parts.count >= 2, dnsTLDs.contains(parts[0].lowercased()) {
            let key = parts.prefix(3).joined(separator: ".").lowercased()
            return (key, prettyTitle(name), true)
        }
        return (name.isEmpty ? nil : name, name, false)
    }

    private static func owned(dns key: String, rawName: String, in root: String, _ installed: InstalledApps) -> Bool {
        if key.hasPrefix("team:") {
            let parts = key.split(separator: ":", maxSplits: 2).map(String.init)
            let team = parts[1], rest = parts.count > 2 ? parts[2] : ""
            return installed.ownsTeam(team) || installed.ownsReverseDNS(rest) || installed.ownsName(rest)
        }
        return installed.ownsReverseDNS(key)
    }

    /// "com.microsoft.Powerpoint" → "Powerpoint"; "BJ4HAAB9B3.ZoomClient3rd" → "ZoomClient3rd"
    private static func prettyTitle(_ id: String) -> String {
        let parts = id.split(separator: ".").map(String.init)
        guard parts.count >= 2 else { return id }
        let tail = parts.count >= 3 ? parts[2] : parts[1]
        return tail.prefix(1).uppercased() + tail.dropFirst()
    }

    /// "Application Support, Caches, Preferences"
    static func placesSummary(_ paths: [String]) -> String {
        var places: [String] = []
        for p in paths {
            let place: String
            if p.hasPrefix(library + "/") {
                place = String(p.dropFirst(library.count + 1).split(separator: "/").first ?? "")
            } else {
                place = "~/" + (p.hasPrefix(SafetyGuard.home + "/") ? String(p.dropFirst(SafetyGuard.home.count + 1)) : p)
            }
            if !places.contains(place) { places.append(place) }
        }
        return places.joined(separator: ", ")
    }

    /// Boyut (diskte kapladığı), en yeni değişiklik zamanı ve içinde proje olup olmadığı.
    /// Sembolik bağlantılara girilmez; erişilemeyen yerler sessizce atlanır.
    static func measure(_ path: String) -> (size: Int64, newest: Date?, hasProject: Bool) {
        let keys: [URLResourceKey] = [.totalFileAllocatedSizeKey, .contentModificationDateKey, .isDirectoryKey, .isSymbolicLinkKey]
        let url = URL(fileURLWithPath: path)
        guard let top = try? url.resourceValues(forKeys: Set(keys)) else { return (0, nil, false) }
        if top.isSymbolicLink == true { return (0, nil, false) }
        if top.isDirectory != true {
            return (Int64(top.totalFileAllocatedSize ?? 0), top.contentModificationDate, false)
        }
        var size: Int64 = 0
        var newest = top.contentModificationDate
        var project = false
        let en = FileManager.default.enumerator(at: url, includingPropertiesForKeys: keys, options: [],
                                                errorHandler: { _, _ in true })
        while let u = en?.nextObject() as? URL {
            let name = u.lastPathComponent
            if SafetyGuard.isProjectMarker(name) {
                // Unity: ProjectSettings tek başına yetmez, yanında Assets olmalı
                if name != "ProjectSettings" || FileManager.default.fileExists(atPath: u.deletingLastPathComponent().path + "/Assets") {
                    project = true
                }
            }
            guard let v = try? u.resourceValues(forKeys: Set(keys)) else { continue }
            if v.isSymbolicLink == true { continue }
            size += Int64(v.totalFileAllocatedSize ?? 0)
            if let d = v.contentModificationDate, d > (newest ?? .distantPast) { newest = d }
        }
        return (size, newest, project)
    }
}

private extension CleanItem {
    func with(size: Int64, newest: Date?) -> CleanItem {
        self.size = size
        self.newest = newest
        return self
    }
}
