import Foundation

/// Temizlik güvenlik kuralları (PLAN.md bölüm 5 ve 10.3). Tarama da silme de buradan geçer.
enum SafetyGuard {
    static let home = FileManager.default.homeDirectoryForCurrentUser.path
    static let library = home + "/Library"

    /// Penguin'in kendi kimliği ve klasörü — asla aday olmaz.
    static let ownIds: Set<String> = ["io.github.omerp14.penguin", "penguin"]

    /// `~/Library` altında asla aday olmayan adlar (macOS'un kendi verileri, iCloud, iPhone yedekleri,
    /// tarayıcı profilleri…). Normalleştirilmiş (küçük harf, sadece harf/rakam).
    private static let protectedNames: Set<String> = Set([
        // Apple / sistem
        "MobileSync", "Mobile Documents", "CloudStorage", "Keychains", "Mail", "Messages", "Safari", "SafariSafeBrowsing",
        "Photos", "AddressBook", "CallHistoryDB", "CallHistoryTransactions", "Knowledge", "FileProvider", "CloudDocs",
        "DifferentialPrivacy", "Animoji", "ControlCenter", "IntelligenceFlow", "CrashReporter", "SyncServices",
        "DiskImages", "iCloud", "Accounts", "Calendars", "Cookies", "Developer", "Dock", "Spotlight", "Fonts",
        "Sharing", "Biome", "DuetExpertCenter", "homed", "AppleMediaServices", "CoreParsec", "PersonalizationPortrait",
        "Trial", "VoiceTrigger", "Assistant", "Baseband", "CoreSimulator", "PrivacyPreservingMeasurement",
        "SiriTTSService", "SiriEntityCache", "FamilyCircle", "familycircled", "GeoServices", "PassKit", "GameKit",
        "CloudKit", "App Store", "Music", "FaceTime", "Categories", "appplaceholdersyncd", "Group Containers",
        "Containers", "Preferences", "Application Support", "Caches", "Logs", "Autosave Information", "Metadata",
        "Shortcuts", "Weather", "Stocks", "News", "Podcasts", "Books", "Translation", "Passes", "Reminders",
        "Notes", "Contacts", "Calendar", "ColorSync", "Audio", "Compositions", "Favorites", "Input Methods",
        "Keyboard Layouts", "Screen Savers", "Sounds", "Services", "Spelling", "StatusKit", "Suggestions",
        "IdentityServices", "LanguageModeling", "HomeKit", "PhotosSearch", "com.apple", "Apple", "DiagnosticReports",
        "ByHost", "no_backup", "Application Scripts", "Daemon Containers", "Intelligence Platform",
        // Tarayıcı profilleri (tarayıcı verilerine dokunulmaz)
        "Firefox", "Mozilla", "BraveSoftware", "Microsoft Edge", "Arc", "Vivaldi", "Chromium", "Opera",
        "com.operasoftware.Opera", "Orion", "zen", "Thorium",
    ].map(InstalledApps.normalize))

    /// Ad korunuyor mu? (Apple'a ait kimlikler, UUID'ler, korunan adlar, Penguin)
    static func isProtectedName(_ rawName: String) -> Bool {
        let lower = rawName.lowercased()
        if lower.hasPrefix("com.apple.") || lower.hasPrefix("group.com.apple.") || lower.contains(".com.apple.")
            || lower.hasPrefix("apple") || lower.contains(".apple.") { return true }
        // Apple'ın Kestirmeler uygulaması eski "Workflow" kimliğini kullanır (group.is.workflow.*).
        if lower.hasPrefix("is.workflow") || lower.contains(".is.workflow") { return true }
        if ownIds.contains(lower) || lower.hasPrefix("io.github.omerp14.penguin") { return true }
        if isUUID(rawName) { return true }
        if rawName.hasPrefix(".") { return true }
        let base = (rawName as NSString).deletingPathExtension
        return protectedNames.contains(InstalledApps.normalize(rawName))
            || protectedNames.contains(InstalledApps.normalize(base))
    }

    static func isUUID(_ s: String) -> Bool {
        UUID(uuidString: s) != nil
    }

    /// Kullanıcının kendi dosyaları — bunların altı asla taranmaz/silinmez.
    static let userFolders: [String] = ["Desktop", "Documents", "Downloads", "Pictures", "Movies", "Music", "Public",
                                        "Library/Mobile Documents", "Library/CloudStorage", "Library/Mail",
                                        "Library/Messages", "Library/Photos", "Library/Keychains",
                                        "Library/Application Support/MobileSync"].map { home + "/" + $0 }

    /// Proje işaretleri: bu adlardan biri bir klasörün içinde bulunursa o klasör silinmez.
    static let projectMarkers: Set<String> = [
        ".git", ".svn", ".hg", "Package.swift", "package.json", "Cargo.toml", "go.mod", "pyproject.toml",
        "Podfile", "build.gradle", "build.gradle.kts", "pom.xml", "CMakeLists.txt", "Makefile", "Gemfile",
        "ProjectSettings",   // Unity (Assets ile birlikte)
    ]
    static let projectExtensions: Set<String> = ["xcodeproj", "xcworkspace", "sln", "csproj", "uproject", "pbxproj"]

    static func isProjectMarker(_ name: String) -> Bool {
        projectMarkers.contains(name) || projectExtensions.contains((name as NSString).pathExtension.lowercased())
    }

    /// Yolun herhangi bir parçası sembolik bağlantı mı? (Bağlantılar takip edilmez: başka bir yere
    /// yönlenip kullanıcı dosyalarını sildirmesinler.)
    static func hasSymlink(_ path: String) -> Bool {
        var current = ""
        for part in path.split(separator: "/") {
            current += "/" + part
            if let type = try? FileManager.default.attributesOfItem(atPath: current)[.type] as? FileAttributeType,
               type == .typeSymbolicLink { return true }
        }
        return false
    }

    /// Asla silinemeyecek temel yollar (boş, kök, ev, Library, tarama kökleri, kullanıcı klasörleri…).
    static func isForbiddenPath(_ path: String, scanRoots: [String]) -> Bool {
        let p = (path as NSString).standardizingPath
        if p.isEmpty || p == "/" || !p.hasPrefix("/") { return true }
        if p == home || p == library || p == home + "/" { return true }
        if scanRoots.contains(p) { return true }
        if !p.hasPrefix(home + "/") { return true }      // şimdilik sadece kullanıcının kendi klasörü
        for u in userFolders where p == u || p.hasPrefix(u + "/") { return true }
        return false
    }
}
