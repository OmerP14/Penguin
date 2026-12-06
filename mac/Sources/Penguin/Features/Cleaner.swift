import AppKit

/// Onaylanan kalemleri temizler. Taramaya GÜVENMEZ: her yol silinmeden hemen önce baştan doğrulanır.
///  · Program artıkları → Çöp Kutusu (geri alınabilir).
///  · Önbellekler / raporlar → sadece İÇLERİ kalıcı silinir; klasörün kendisi asla.
/// Kilitli / erişilemeyen dosyalar sessizce atlanır. Her işlem log.txt'ye yazılır.
enum Cleaner {
    struct Result {
        var trashed = 0
        var deleted = 0
        var freed: Int64 = 0
        var skipped: [(path: String, reason: String)] = []
        /// macOS izin vermediği için atlananlar (Tam Disk Erişimi gerekir).
        var permissionDenied = 0
    }

    static func clean(_ items: [CleanItem]) -> Result {
        var result = Result()
        Log.write("── Temizlik başladı: \(items.count) kalem")
        for item in items {
            for path in item.paths {
                switch item.kind {
                case .trash:
                    if let reason = validateTrash(path) {
                        result.skipped.append((path, reason))
                        Log.write("ATLANDI \(path) — \(reason)")
                        continue
                    }
                    let size = LeftoverScanner.measure(path).size
                    do {
                        try FileManager.default.trashItem(at: URL(fileURLWithPath: path), resultingItemURL: nil)
                        result.trashed += 1
                        result.freed += size
                        Log.write("ÇÖP \(path) (\(Fmt.size(size)))")
                    } catch {
                        let code = (error as NSError).code
                        if code == NSFileWriteNoPermissionError || code == NSFileReadNoPermissionError {
                            result.permissionDenied += 1
                            result.skipped.append((path, L.t("macOS izin vermedi", "macOS denied permission")))
                        } else {
                            result.skipped.append((path, error.localizedDescription))
                        }
                        Log.write("ATLANDI \(path) — \(error.localizedDescription)")
                    }

                case .contents:
                    if let reason = validateContents(path, dev: item.group == .dev) {
                        result.skipped.append((path, reason))
                        Log.write("ATLANDI \(path) — \(reason)")
                        continue
                    }
                    let (n, freed) = deleteContents(of: path)
                    result.deleted += n
                    result.freed += freed
                    Log.write("İÇİ SİLİNDİ \(path): \(n) öğe (\(Fmt.size(freed)))")
                }
            }
        }
        Log.write("── Bitti: \(result.trashed) Çöp'e, \(result.deleted) silindi, \(Fmt.size(result.freed)) açıldı, \(result.skipped.count) atlandı")
        return result
    }

    // ───────────── Doğrulama (silmeden hemen önce, sıfırdan) ─────────────

    /// Çöp'e gidecek bir yol güvenli mi? nil = güvenli; değilse sebebi.
    static func validateTrash(_ raw: String) -> String? {
        if let reason = basicChecks(raw) { return reason }
        guard let path = SafetyGuard.cleanPath(raw) else { return L.t("geçersiz yol", "invalid path") }
        let name = (path as NSString).lastPathComponent
        let parent = (path as NSString).deletingLastPathComponent

        let known = knownAppPaths()
        let directChildOfRoot = LeftoverScanner.rootPaths.contains(parent)
        guard directChildOfRoot || known.contains(path) else {
            return L.t("tarama yerlerinden birinin doğrudan içinde değil", "not directly inside a scanned location")
        }
        if !known.contains(path), SafetyGuard.isProtectedName(name) {
            return L.t("korunan bir ad", "a protected name")
        }
        if LeftoverScanner.measure(path).hasProject {
            return L.t("içinde bir proje var", "contains a project")
        }
        if isOwnedByRunningApp(name) {
            return L.t("çalışan bir uygulamaya ait", "belongs to a running app")
        }
        return nil
    }

    /// İçi silinecek bir önbellek yolu güvenli mi?
    static func validateContents(_ raw: String, dev: Bool) -> String? {
        if let reason = basicChecks(raw) { return reason }
        guard let path = SafetyGuard.cleanPath(raw) else { return L.t("geçersiz yol", "invalid path") }
        let name = (path as NSString).lastPathComponent
        let library = SafetyGuard.library

        let devPaths = Set(LeftoverScanner.devCaches.map { LeftoverScanner.expand($0.path) })
        let isCrash = path == library + "/Logs/DiagnosticReports"
        let isAppCache = (path as NSString).deletingLastPathComponent == library + "/Caches"
            && !SafetyGuard.isProtectedName(name)
        guard isCrash || devPaths.contains(path) || isAppCache else {
            return L.t("bilinen bir önbellek yeri değil", "not a known cache location")
        }
        var dir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: path, isDirectory: &dir), dir.boolValue else {
            return L.t("klasör değil", "not a folder")
        }
        // Uygulama önbelleklerinde proje koruması geçerli (adıyla bilinen geliştirici önbellekleri hariç).
        if isAppCache && !devPaths.contains(path) && LeftoverScanner.measure(path).hasProject {
            return L.t("içinde bir proje var", "contains a project")
        }
        return nil
    }

    /// Her yol için ortak kurallar.
    private static func basicChecks(_ raw: String) -> String? {
        guard let path = SafetyGuard.cleanPath(raw) else {
            return L.t("geçersiz yol", "invalid path")
        }
        if SafetyGuard.isForbiddenPath(path, scanRoots: LeftoverScanner.rootPaths) {
            return L.t("korunan bir yol", "a protected path")
        }
        if SafetyGuard.hasSymlink(path) {
            return L.t("yolda sembolik bağlantı var", "the path contains a symbolic link")
        }
        guard FileManager.default.fileExists(atPath: path) else {
            return L.t("artık yok", "no longer exists")
        }
        return nil
    }

    /// KnownApps yollarının şu anki karşılığı (taramadan bağımsız, yeniden hesaplanır).
    private static func knownAppPaths() -> Set<String> {
        var set = Set<String>()
        for app in KnownApps.all {
            for pattern in app.paths {
                let full = LeftoverScanner.expand(pattern)
                if full.hasSuffix("*") {
                    let dir = (full as NSString).deletingLastPathComponent
                    let prefix = String((full as NSString).lastPathComponent.dropLast()).lowercased()
                    for item in (try? FileManager.default.contentsOfDirectory(atPath: dir)) ?? []
                    where item.lowercased().hasPrefix(prefix) {
                        set.insert(dir + "/" + item)
                    }
                } else {
                    set.insert(full)
                }
            }
        }
        return set
    }

    /// Çalışan bir uygulamanın kimliği bu adla başlıyor mu? (O uygulama açıkken verisini silme.)
    private static func isOwnedByRunningApp(_ name: String) -> Bool {
        var base = name.lowercased()
        for ext in [".plist", ".savedstate", ".binarycookies"] where base.hasSuffix(ext) { base = String(base.dropLast(ext.count)) }
        let n = InstalledApps.normalize(base)
        for app in NSWorkspaceRunning.bundleIds() {
            if app == base || app.hasPrefix(base + ".") || base.hasPrefix(app + ".") { return true }
            if n.count >= 4, InstalledApps.normalize(app.split(separator: ".").last.map(String.init) ?? "") == n { return true }
        }
        return false
    }

    // ───────────── Silme ─────────────

    /// Klasörün İÇİNDEKİLERİ kalıcı siler; klasörün kendisine dokunmaz.
    /// Sembolik bağlantılar takip edilmez (bağlantının kendisi silinir, hedefi değil).
    private static func deleteContents(of dir: String) -> (count: Int, freed: Int64) {
        var count = 0
        var freed: Int64 = 0
        for name in (try? FileManager.default.contentsOfDirectory(atPath: dir)) ?? [] {
            let child = dir + "/" + name
            let size = LeftoverScanner.measure(child).size
            do {
                try FileManager.default.removeItem(atPath: child)
                count += 1
                freed += size
            } catch {
                // Kilitli / kullanımda → sessizce atla
            }
        }
        return (count, freed)
    }
}

/// Çalışan uygulamaların kimlikleri (küçük harf). Arka plan thread'inden de çağrılabilir.
enum NSWorkspaceRunning {
    static func bundleIds() -> [String] {
        var ids: [String] = []
        let fetch = { ids = NSWorkspace.shared.runningApplications.compactMap { $0.bundleIdentifier?.lowercased() } }
        if Thread.isMainThread { fetch() } else { DispatchQueue.main.sync(execute: fetch) }
        return ids
    }
}
