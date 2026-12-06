import AppKit

/// Program kaldır (Aşama M7b).
///
/// Mac'te bir uygulamayı kaldırmak = `.app` paketini Çöp Sepeti'ne taşımak (geri alınabilir).
/// Hemen ardından o uygulamanın ~/Library'de bıraktıkları da (aynı onayla) Çöp'e taşınır.
///
/// Güvenlik:
///  • Sadece /Applications ve ~/Applications'ın içindeki (ya da bir alt klasöründeki) `.app` paketleri.
///  • Apple'ın sistem uygulamaları (Safari vb.), korumalı (restricted) paketler ve Penguin'in kendisi listelenmez.
///  • Yol sembolik bağlantı içeremez; kaldırmadan hemen önce her şey yeniden doğrulanır.
///  • Uygulama açıksa önce kapanması istenir (zorla kapatılmaz; kaydedilmemiş iş kaybolmasın).
///  • Kullanıcının olmayan paketler (App Store, root) Finder'a taşıtılır: şifreyi macOS sorar.
enum Uninstaller {
    struct AppEntry {
        let path: String
        let name: String
        let bundleId: String
        let exec: String
        let version: String
        let lastUsed: Date?
        let appStore: Bool
        /// Aynı klasördeki üreticinin kendi kaldırıcısı (ör. "/Applications/Firma/Uninstall Firma.app").
        let uninstaller: String?
        var size: Int64?

        var removed: LeftoverScanner.RemovedApp { .init(bundleId: bundleId, name: name, exec: exec) }
    }

    static var roots: [String] { ["/Applications", SafetyGuard.home + "/Applications"] }

    // ───────────── Liste ─────────────

    static func list() -> [AppEntry] {
        let fm = FileManager.default
        var result: [AppEntry] = []
        for root in roots {
            for item in (try? fm.contentsOfDirectory(atPath: root)) ?? [] where !item.hasPrefix(".") {
                let p = root + "/" + item
                if item.hasSuffix(".app") {
                    if let e = entry(at: p, uninstaller: nil) { result.append(e) }
                    continue
                }
                // Alt klasör (ör. "/Applications/Microsoft Office/…", "/Applications/Utilities")
                guard !SafetyGuard.hasSymlink(p), let sub = try? fm.contentsOfDirectory(atPath: p) else { continue }
                let apps = sub.filter { $0.hasSuffix(".app") }
                let uninst = apps.first { isUninstallerName($0) }.map { p + "/" + $0 }
                for a in apps where !isUninstallerName(a) {
                    if let e = entry(at: p + "/" + a, uninstaller: uninst) { result.append(e) }
                }
            }
        }
        return result.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
    }

    private static func isUninstallerName(_ s: String) -> Bool {
        let n = s.lowercased()
        return n.contains("uninstall") || n.contains("kaldır")
    }

    private static func entry(at path: String, uninstaller: String?) -> AppEntry? {
        guard isRemovable(path), let bundle = Bundle(path: path), let id = bundle.bundleIdentifier else { return nil }
        let appStore = FileManager.default.fileExists(atPath: path + "/Contents/_MASReceipt/receipt")
        // Apple uygulamaları: sadece App Store'dan gelenler (Xcode, Pages, iMovie…) kaldırılabilir.
        if id.lowercased().hasPrefix("com.apple."), !appStore { return nil }
        let info = bundle.infoDictionary ?? [:]
        let rawName = (info["CFBundleDisplayName"] as? String) ?? (info["CFBundleName"] as? String)
            ?? ((path as NSString).lastPathComponent as NSString).deletingPathExtension
        // Bazı adlarda görünmez yön işaretleri var ("\u{200E}WhatsApp"): sıralamayı bozmasın.
        let name = String(String.UnicodeScalarView(rawName.unicodeScalars.filter { $0.properties.generalCategory != .format }))
        let version = (info["CFBundleShortVersionString"] as? String) ?? ""
        let exec = (info["CFBundleExecutable"] as? String) ?? ""
        return AppEntry(path: path, name: name, bundleId: id, exec: exec, version: version,
                        lastUsed: lastUsed(path), appStore: appStore, uninstaller: uninstaller)
    }

    /// Spotlight'ın tuttuğu "son açılma" tarihi (dosyaya dokunmadan okunur).
    private static func lastUsed(_ path: String) -> Date? {
        guard let item = MDItemCreate(nil, path as CFString) else { return nil }
        return MDItemCopyAttribute(item, kMDItemLastUsedDate) as? Date
    }

    /// Paketin kapladığı yer (pencere açıkken, satır satır arka planda hesaplanır).
    static func size(of path: String, cancelled: () -> Bool) -> Int64 {
        let keys: [URLResourceKey] = [.totalFileAllocatedSizeKey, .isRegularFileKey]
        guard let e = FileManager.default.enumerator(at: URL(fileURLWithPath: path), includingPropertiesForKeys: keys,
                                                     options: [], errorHandler: { _, _ in true }) else { return 0 }
        var total: Int64 = 0
        var n = 0
        for case let url as URL in e {
            n += 1
            if n % 2000 == 0, cancelled() { return 0 }
            if let v = try? url.resourceValues(forKeys: Set(keys)), v.isRegularFile == true {
                total += Int64(v.totalFileAllocatedSize ?? 0)
            }
        }
        return total
    }

    // ───────────── Doğrulama ─────────────

    /// Listelenebilir / kaldırılabilir mi? (Kaldırmadan hemen önce yeniden çağrılır.)
    static func isRemovable(_ raw: String) -> Bool {
        validate(raw) == nil
    }

    /// nil → güvenli. Aksi hâlde neden.
    static func validate(_ raw: String) -> String? {
        guard let path = SafetyGuard.cleanPath(raw), path == raw, path.hasSuffix(".app") else {
            return L.t("geçersiz yol", "invalid path")
        }
        let parent = (path as NSString).deletingLastPathComponent
        let grand = (parent as NSString).deletingLastPathComponent
        guard roots.contains(parent) || roots.contains(grand) else {
            return L.t("Uygulamalar klasöründe değil", "not in an Applications folder")
        }
        if SafetyGuard.hasSymlink(path) { return L.t("yolunda sembolik bağlantı var", "path contains a symbolic link") }
        var st = stat()
        guard lstat(path, &st) == 0, (st.st_mode & S_IFMT) == S_IFDIR else { return L.t("bulunamadı", "not found") }
        if st.st_flags & UInt32(SF_RESTRICTED) != 0 { return L.t("macOS tarafından korunuyor", "protected by macOS") }
        // Penguin kendini kaldırmaz.
        let own = Bundle.main.bundlePath
        if path == own || own.hasPrefix(path + "/") { return L.t("Penguin'in kendisi", "Penguin itself") }
        if let id = Bundle(path: path)?.bundleIdentifier?.lowercased(), SafetyGuard.ownIds.contains(id) {
            return L.t("Penguin'in kendisi", "Penguin itself")
        }
        return nil
    }

    // ───────────── Kapatma ─────────────

    static func runningInstances(_ path: String) -> [NSRunningApplication] {
        NSWorkspace.shared.runningApplications.filter { app in
            guard let p = app.bundleURL?.path else { return false }
            return p == path || p.hasPrefix(path + "/")    // paketin içindeki yardımcı uygulamalar dahil
        }
    }

    /// Kibarca kapanmasını ister, en fazla `timeout` saniye bekler. Kapanmazsa false (zorla kapatılmaz).
    static func quit(_ path: String, timeout: TimeInterval = 15) -> Bool {
        let apps = runningInstances(path)
        if apps.isEmpty { return true }
        DispatchQueue.main.sync { apps.forEach { _ = $0.terminate() } }
        let deadline = Date().addingTimeInterval(timeout)
        while Date() < deadline {
            if apps.allSatisfy(\.isTerminated) { return true }
            Thread.sleep(forTimeInterval: 0.3)
        }
        return apps.allSatisfy(\.isTerminated)
    }

    // ───────────── Çöp'e taşıma ─────────────

    enum Outcome { case trashed, cancelled, failed(String) }

    struct LeftoverResult {
        var trashed = 0
        var freed: Int64 = 0
        /// Tam Disk Erişimi olmadığı için dokunulamayanlar.
        var locked = 0
        var skipped = 0
    }

    /// Kaldırılan uygulamanın artıkları: tarar, sadece ona ait olanları Çöp'e taşır.
    static func cleanLeftovers(_ removed: LeftoverScanner.RemovedApp) -> LeftoverResult {
        let items = LeftoverScanner.scan(justRemoved: removed).filter(\.fromRemovedApp)
        var r = LeftoverResult()
        r.locked = items.filter(\.locked).reduce(0) { $0 + $1.paths.count }
        let todo = items.filter { !$0.locked }
        guard !todo.isEmpty else { return r }
        let c = Cleaner.clean(todo)
        r.trashed = c.trashed
        r.freed = c.freed
        r.locked += c.permissionDenied
        r.skipped = c.skipped.count - c.permissionDenied
        return r
    }

    static func moveToTrash(_ e: AppEntry) -> Outcome {
        if let why = validate(e.path) { return .failed(why) }
        let fm = FileManager.default
        do {
            try fm.trashItem(at: URL(fileURLWithPath: e.path), resultingItemURL: nil)
        } catch {
            // Kullanıcının olmayan paket (App Store / root): Finder taşısın, şifreyi macOS sorsun.
            // Yol komuta metin olarak gömülmez; argüman olarak verilir.
            let script = ["on run argv", "tell application \"Finder\" to delete (POSIX file (item 1 of argv) as alias)", "end run"]
            let r = Run.capture("/usr/bin/osascript", script.flatMap { ["-e", $0] } + [e.path], timeout: 300, mergeErrors: true)
            let text = r.output.flatMap { String(data: $0, encoding: .utf8) } ?? ""
            if r.status != 0 {
                if text.contains("-128") { return .cancelled }   // kullanıcı şifre penceresinde vazgeçti
                if text.contains("-1743") {
                    return .failed(L.t("Penguin'in Finder'ı kullanma izni yok (Sistem Ayarları → Gizlilik ve Güvenlik → Otomasyon).",
                                       "Penguin isn't allowed to control Finder (System Settings → Privacy & Security → Automation)."))
                }
                return .failed(text.trimmingCharacters(in: .whitespacesAndNewlines))
            }
        }
        if fm.fileExists(atPath: e.path) { return .failed(L.t("uygulama hâlâ yerinde", "the app is still there")) }
        Log.write("Kaldırıldı  \(e.name) (\(e.bundleId))  \(e.path) → Çöp Sepeti")
        return .trashed
    }
}
