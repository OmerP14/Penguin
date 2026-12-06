import Foundation

struct SearchHit {
    let path: String
    let name: String
    let size: Int64
    let modified: Date
    let isFolder: Bool
}

/// Dosya arama. İki kaynak birlikte çalışır, sonuçlar birleştirilir:
///  1) Spotlight (NSMetadataQuery) — anında sonuç. Tek seferlik: sonuçlar gelince sorgu DURDURULUR
///     (canlı izleme yok → arka planda iş kalmaz).
///  2) Masaüstü / Belgeler / İndirilenler'de hızlı tarama (arka plan thread'i, iptal edilebilir,
///     gereksiz klasörlere girmez). Spotlight kapalıysa ya da bir klasörü dışlamışsa da bulur.
/// Sadece kullanıcı arama yapınca çalışır.
final class FileSearch {
    static let maxResults = 500
    private static let maxScanDepth = 10

    /// Taramada içine girilmeyen klasörler (çok büyük ve aranan şey nadiren içlerinde).
    private static let skipDirs: Set<String> = [
        "node_modules", ".git", ".svn", ".idea", "bin", "obj", "__pycache__", ".venv", "venv",
        "Library", "Temp", "Intermediate", "DerivedData", "DerivedDataCache", ".gradle", "Pods", ".build",
    ]

    static var home: String { FileManager.default.homeDirectoryForCurrentUser.path }

    static var userRoots: [String] {
        ["Desktop", "Documents", "Downloads"].map { home + "/" + $0 }
    }

    // ───────────── Eşleşme ─────────────

    static func splitTerms(_ query: String) -> [String] {
        query.split(separator: " ").map { fold(String($0)) }.filter { !$0.isEmpty }
    }

    /// Ad tüm kelimeleri içeriyor mu? (büyük-küçük harf, Türkçe I/İ/ı ve aksan duyarsız)
    static func matches(_ name: String, _ foldedTerms: [String]) -> Bool {
        let n = fold(name)
        return foldedTerms.allSatisfy { n.contains($0) }
    }

    /// Karşılaştırma için normalleştir: I/İ/ı → i, aksanlar atılır (ş→s, ö→o…), küçük harf.
    static func fold(_ s: String) -> String {
        var out = ""
        out.reserveCapacity(s.count)
        for ch in s {
            switch ch {
            case "I", "İ", "ı": out.append("i")
            default: out.append(contentsOf: String(ch).lowercased())
            }
        }
        return out.folding(options: [.diacriticInsensitive], locale: nil)
    }

    // ───────────── Arama ─────────────

    private var query: NSMetadataQuery?
    private var observer: NSObjectProtocol?
    private var generation = 0

    /// Bir arama başlatır (öncekini iptal eder). `onUpdate` ana thread'de, her yeni sonuç grubunda
    /// çağrılır; `done` = iki kaynak da bitti.
    func start(_ raw: String, onUpdate: @escaping (_ hits: [SearchHit], _ done: Bool, _ spotlightOK: Bool) -> Void) {
        cancel()
        generation += 1
        let gen = generation
        let terms = FileSearch.splitTerms(raw)
        guard !terms.isEmpty else { onUpdate([], true, true); return }

        var merged: [String: SearchHit] = [:]
        var spotlightDone = false, scanDone = false, spotlightOK = true

        func publish() {
            guard gen == generation else { return }
            let sorted = merged.values.sorted { $0.modified > $1.modified }
            onUpdate(Array(sorted.prefix(FileSearch.maxResults)), spotlightDone && scanDone, spotlightOK)
        }

        // 1) Spotlight
        let q = NSMetadataQuery()
        q.predicate = FileSearch.predicate(for: raw)
        q.searchScopes = [NSMetadataQueryUserHomeScope, "/Applications"]
        q.sortDescriptors = [NSSortDescriptor(key: NSMetadataItemFSContentChangeDateKey, ascending: false)]
        observer = NotificationCenter.default.addObserver(forName: .NSMetadataQueryDidFinishGathering,
                                                          object: q, queue: .main) { [weak self] _ in
            guard let self, gen == self.generation else { return }
            q.stop()   // canlı izleme yok
            q.disableUpdates()
            let libraryPrefix = FileSearch.home + "/Library/"
            for i in 0..<min(q.resultCount, FileSearch.maxResults * 2) {
                guard let item = q.result(at: i) as? NSMetadataItem,
                      let path = item.value(forAttribute: NSMetadataItemPathKey) as? String,
                      !path.hasPrefix(libraryPrefix),          // uygulama verileri / önbellekler değil
                      !path.contains("/."),                    // gizli klasörler değil
                      let name = item.value(forAttribute: NSMetadataItemFSNameKey) as? String,
                      FileSearch.matches(name, terms)          // Spotlight'ın bulduğunu bizim kuralla da doğrula
                else { continue }
                let type = item.value(forAttribute: NSMetadataItemContentTypeKey) as? String ?? ""
                let isFolder = type == "public.folder"
                merged[path] = SearchHit(path: path, name: name,
                                         size: (item.value(forAttribute: NSMetadataItemFSSizeKey) as? NSNumber)?.int64Value ?? 0,
                                         modified: item.value(forAttribute: NSMetadataItemFSContentChangeDateKey) as? Date ?? .distantPast,
                                         isFolder: isFolder)
            }
            self.endQuery()
            spotlightDone = true
            publish()
        }
        query = q
        if !q.start() {
            spotlightOK = false
            spotlightDone = true
            endQuery()
        }

        // 2) Kullanıcı klasörlerinde tarama (arka planda)
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let found = FileSearch.scanUserFolders(terms) { self?.generation != gen }
            DispatchQueue.main.async {
                guard let self, gen == self.generation else { return }
                for h in found where merged[h.path] == nil { merged[h.path] = h }
                scanDone = true
                publish()
            }
        }
    }

    func cancel() {
        generation += 1
        endQuery()
    }

    private func endQuery() {
        query?.stop()
        if let observer { NotificationCenter.default.removeObserver(observer) }
        observer = nil
        query = nil
    }

    /// Spotlight sorgusu: her kelime adda geçmeli ([cd] = büyük-küçük harf ve aksan duyarsız).
    /// "ı" aksanlı bir harf sayılmadığı için i/ı içeren kelimelerin ı'lı hali de aranır.
    private static func predicate(for raw: String) -> NSPredicate {
        let words = raw.split(separator: " ").map(String.init)
        let parts: [NSPredicate] = words.map { w in
            var variants = Set([w])
            variants.insert(w.replacingOccurrences(of: "i", with: "ı").replacingOccurrences(of: "I", with: "ı"))
            variants.insert(w.replacingOccurrences(of: "ı", with: "i").replacingOccurrences(of: "İ", with: "i"))
            let ors = variants.map { NSPredicate(format: "%K LIKE[cd] %@", NSMetadataItemFSNameKey, "*\($0)*") }
            return ors.count == 1 ? ors[0] : NSCompoundPredicate(orPredicateWithSubpredicates: ors)
        }
        // Spotlight tek parçalı VE ifadesini kabul etmez (çöker) → tek kelimede doğrudan ver.
        return parts.count == 1 ? parts[0] : NSCompoundPredicate(andPredicateWithSubpredicates: parts)
    }

    // ───────────── Kullanıcı klasörlerinde tarama ─────────────

    /// Masaüstü / Belgeler / İndirilenler'i gezer. Erişilemeyen yerler sessizce atlanır;
    /// sembolik bağlantılara ve uygulama paketlerinin içine girilmez.
    private static func scanUserFolders(_ terms: [String], cancelled: () -> Bool) -> [SearchHit] {
        let keys: [URLResourceKey] = [.isDirectoryKey, .fileSizeKey, .contentModificationDateKey]
        var hits: [SearchHit] = []
        for root in userRoots {
            guard let en = FileManager.default.enumerator(
                at: URL(fileURLWithPath: root), includingPropertiesForKeys: keys,
                options: [.skipsHiddenFiles, .skipsPackageDescendants],
                errorHandler: { _, _ in true })
            else { continue }

            for case let url as URL in en {
                if cancelled() { return [] }
                let v = try? url.resourceValues(forKeys: Set(keys))
                let isDir = v?.isDirectory ?? false
                let name = url.lastPathComponent
                if isDir && (en.level >= maxScanDepth || skipDirs.contains(name)) {
                    en.skipDescendants()
                }
                if matches(name, terms) {
                    hits.append(SearchHit(path: url.path, name: name, size: Int64(v?.fileSize ?? 0),
                                          modified: v?.contentModificationDate ?? .distantPast, isFolder: isDir))
                    if hits.count >= maxResults { return hits }
                }
            }
        }
        return hits
    }
}
