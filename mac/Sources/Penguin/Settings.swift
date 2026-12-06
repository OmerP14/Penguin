import Foundation

/// ~/Library/Application Support/Penguin/settings.json — kullanıcı ayarları.
/// Okunamazsa / bozuksa varsayılanlarla devam edilir; eksik alanlar varsayılanını alır
/// (eski sürümün dosyası yeni sürümde de okunur). Yazarken sembolik bağlantıya yazılmaz.
struct Settings: Codable {
    /// İlk açılış karşılaması (izinler) gösterildi mi?
    var welcomeShown = false
    /// Arayüz dili: "auto" (macOS diline göre), "tr", "en".
    var language = "auto"
    /// Bir iş bitince küçük konuşma balonu.
    var speechBubbles = true
    /// 1 küçük, 2 orta, 3 büyük.
    var penguinSize = 2
    /// Sürüklendiği yeri hatırla (pencerenin sol alt köşesi, ekran koordinatı).
    var rememberPosition = true
    var positionX: Double?
    var positionY: Double?
    /// Pencerelerin üstünde dursun (kapalıysa pencerelerin arkasında kalır).
    var alwaysOnTop = true
    /// Tam ekran video / oyunlarda gizlen ve tamamen dur.
    var hideInFullscreen = true
    /// Şarj süresi / kalan kullanım tahmini (30 dakikada bir hafif pil okuması).
    var batteryEstimates = true
    /// Fareyle seçilen metni otomatik panoya al.
    var copyOnSelect = false
    /// Yeni ekran görüntülerini otomatik panoya al.
    var copyScreenshots = false
    /// Açılışta (günde en fazla 1 kez) Penguin'in yeni sürümüne bak; varsa sor.
    var autoUpdate = true
    var lastUpdateCheck: Date?

    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = Settings()
        welcomeShown = (try? c.decodeIfPresent(Bool.self, forKey: .welcomeShown)) ?? nil ?? d.welcomeShown
        language = (try? c.decodeIfPresent(String.self, forKey: .language)) ?? nil ?? d.language
        speechBubbles = (try? c.decodeIfPresent(Bool.self, forKey: .speechBubbles)) ?? nil ?? d.speechBubbles
        penguinSize = (try? c.decodeIfPresent(Int.self, forKey: .penguinSize)) ?? nil ?? d.penguinSize
        rememberPosition = (try? c.decodeIfPresent(Bool.self, forKey: .rememberPosition)) ?? nil ?? d.rememberPosition
        positionX = (try? c.decodeIfPresent(Double.self, forKey: .positionX)) ?? nil
        positionY = (try? c.decodeIfPresent(Double.self, forKey: .positionY)) ?? nil
        alwaysOnTop = (try? c.decodeIfPresent(Bool.self, forKey: .alwaysOnTop)) ?? nil ?? d.alwaysOnTop
        hideInFullscreen = (try? c.decodeIfPresent(Bool.self, forKey: .hideInFullscreen)) ?? nil ?? d.hideInFullscreen
        batteryEstimates = (try? c.decodeIfPresent(Bool.self, forKey: .batteryEstimates)) ?? nil ?? d.batteryEstimates
        copyOnSelect = (try? c.decodeIfPresent(Bool.self, forKey: .copyOnSelect)) ?? nil ?? d.copyOnSelect
        copyScreenshots = (try? c.decodeIfPresent(Bool.self, forKey: .copyScreenshots)) ?? nil ?? d.copyScreenshots
        autoUpdate = (try? c.decodeIfPresent(Bool.self, forKey: .autoUpdate)) ?? nil ?? d.autoUpdate
        lastUpdateCheck = (try? c.decodeIfPresent(Date.self, forKey: .lastUpdateCheck)) ?? nil
        if !["auto", "tr", "en"].contains(language) { language = "auto" }
        penguinSize = min(3, max(1, penguinSize))
    }

    /// Penguenin ekrandaki boyu (nokta).
    var penguinPoints: CGFloat { [60, 80, 112][penguinSize - 1] }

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
