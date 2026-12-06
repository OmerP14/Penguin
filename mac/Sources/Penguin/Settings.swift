import Foundation

/// ~/Library/Application Support/Penguin/settings.json — ayarlar (Aşama M8'de genişler).
/// Okunamazsa / bozuksa varsayılanlarla devam edilir. Yazarken sembolik bağlantıya yazılmaz.
struct Settings: Codable {
    /// İlk açılış karşılaması (izinler) gösterildi mi?
    var welcomeShown = false

    static var path: String { Log.directory + "/settings.json" }

    static func load() -> Settings {
        guard !SafetyGuard.hasSymlink(path),
              let data = FileManager.default.contents(atPath: path),
              let s = try? JSONDecoder().decode(Settings.self, from: data)
        else { return Settings() }
        return s
    }

    func save() {
        let fm = FileManager.default
        try? fm.createDirectory(atPath: Log.directory, withIntermediateDirectories: true)
        guard !SafetyGuard.hasSymlink(Log.directory),
              let data = try? JSONEncoder().encode(self) else { return }
        // Yeni dosyaya yazılıp yerine taşınır (atomik); hedef bir bağlantıysa önce kaldırılır.
        if let type = try? fm.attributesOfItem(atPath: Settings.path)[.type] as? FileAttributeType,
           type == .typeSymbolicLink {
            try? fm.removeItem(atPath: Settings.path)
        }
        try? data.write(to: URL(fileURLWithPath: Settings.path), options: .atomic)
    }
}
