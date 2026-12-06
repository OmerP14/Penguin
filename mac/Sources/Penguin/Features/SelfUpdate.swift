import AppKit
import Security

/// Penguin'in kendi güncellemesi (Mac). PLAN.md bölüm 4'teki ikinci internet istisnası:
///  • Açılıştan 15 sn sonra, günde EN FAZLA 1 kez, GitHub'a TEK istek (Ayarlar'dan kapatılabilir).
///  • Yeni sürüm varsa kurmadan önce SORAR. İndirme sadece "Güncelle" denince yapılır.
///  • Mac sürümleri "mac-v1.2.3" etiketli Release'lerdir ve içinde Penguin-mac.zip bulunur
///    (Windows sürümleri "v1.2.3" etiketli ve Penguin.exe'lidir; birbirine karışmaz).
///  • İndirilen paket doğrulanır: kimlik (io.github.omerp14.penguin), beklenen sürüm, geçerli imza ve
///    şu an çalışan Penguin'le AYNI geliştirici ekibi. Biri tutmazsa hiçbir şey değişmez.
///  • İş bitince hiçbir bağlantı / zamanlayıcı açık kalmaz.
enum SelfUpdate {
    struct Release {
        let version: OperatingSystemVersion
        let versionText: String
        let tag: String
        let url: URL
        let size: Int64
        let notes: String
    }

    private static let api = URL(string: "https://api.github.com/repos/OmerP14/Penguin/releases?per_page=20")!
    private static let allowedHosts: Set<String> = ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"]
    private static let assetName = "Penguin-mac.zip"
    private static let bundleId = "io.github.omerp14.penguin"

    static var currentText: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0.0.0"
    }

    static func parse(_ s: String) -> OperatingSystemVersion? {
        let parts = s.split(separator: ".").map { Int($0) }
        guard (2...3).contains(parts.count), parts.allSatisfy({ $0 != nil && $0! >= 0 }) else { return nil }
        return OperatingSystemVersion(majorVersion: parts[0]!, minorVersion: parts[1]!, patchVersion: parts.count > 2 ? parts[2]! : 0)
    }

    static func newer(_ a: OperatingSystemVersion, than b: OperatingSystemVersion) -> Bool {
        (a.majorVersion, a.minorVersion, a.patchVersion) > (b.majorVersion, b.minorVersion, b.patchVersion)
    }

    private static func session() -> URLSession {
        let c = URLSessionConfiguration.ephemeral        // çerez / önbellek yok
        c.timeoutIntervalForRequest = 20
        c.httpAdditionalHeaders = ["User-Agent": "Penguin-mac", "Accept": "application/vnd.github+json"]
        return URLSession(configuration: c)
    }

    // ───────────── Denetim (tek istek) ─────────────

    /// En yeni Mac sürümü (şu ankinden yeniyse). Hata / yok → nil.
    static func check(completion: @escaping (Release?) -> Void) {
        let s = session()
        s.dataTask(with: api) { data, response, _ in
            defer { s.finishTasksAndInvalidate() }
            guard (response as? HTTPURLResponse)?.statusCode == 200, let data,
                  let list = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]],
                  let current = parse(currentText) else { completion(nil); return }
            var best: Release?
            for r in list {
                guard r["draft"] as? Bool != true, r["prerelease"] as? Bool != true,
                      let tag = r["tag_name"] as? String, tag.hasPrefix("mac-v"),
                      let v = parse(String(tag.dropFirst(5))), newer(v, than: current),
                      best == nil || newer(v, than: best!.version) else { continue }
                for a in r["assets"] as? [[String: Any]] ?? [] where a["name"] as? String == assetName {
                    guard let u = (a["browser_download_url"] as? String).flatMap(URL.init(string:)),
                          u.scheme == "https", let host = u.host, allowedHosts.contains(host) else { continue }
                    best = Release(version: v, versionText: String(tag.dropFirst(5)), tag: tag, url: u,
                                   size: (a["size"] as? NSNumber)?.int64Value ?? 0, notes: r["body"] as? String ?? "")
                }
            }
            completion(best)
        }.resume()
    }

    // ───────────── İndir, doğrula, değiştir ─────────────

    /// nil → başarılı (Penguin yeniden açılmak üzere kapanır). Aksi hâlde hata metni.
    static func install(_ r: Release, completion: @escaping (String?) -> Void) {
        let appPath = Bundle.main.bundlePath
        guard appPath.hasSuffix(".app"), let myTeam = teamId(appPath) else {
            completion(L.t("Bu bir geliştirme sürümü (imzasız); güncellemeyi elle indir.", "This is a development build (unsigned); download the update manually."))
            return
        }
        guard FileManager.default.isWritableFile(atPath: (appPath as NSString).deletingLastPathComponent) else {
            completion(L.t("Penguin'in klasörüne yazılamıyor.", "Can't write to Penguin's folder."))
            return
        }
        let s = session()
        s.downloadTask(with: r.url) { tmp, response, error in
            defer { s.finishTasksAndInvalidate() }
            guard let tmp, (response as? HTTPURLResponse)?.statusCode == 200 else {
                completion(L.t("İndirilemedi: \(error?.localizedDescription ?? "?")", "Download failed: \(error?.localizedDescription ?? "?")"))
                return
            }
            completion(installDownloaded(tmp, r, appPath: appPath, team: myTeam))
        }.resume()
    }

    private static func installDownloaded(_ zip: URL, _ r: Release, appPath: String, team: String) -> String? {
        let fm = FileManager.default
        let work = fm.temporaryDirectory.appendingPathComponent("penguin-update-\(UUID().uuidString)")
        defer { try? fm.removeItem(at: work) }
        do { try fm.createDirectory(at: work, withIntermediateDirectories: true) } catch { return error.localizedDescription }

        let size = (try? fm.attributesOfItem(atPath: zip.path)[.size] as? NSNumber)?.int64Value ?? 0
        if r.size > 0 && size != r.size { return L.t("İndirilen dosyanın boyutu tutmuyor.", "The downloaded file has the wrong size.") }
        guard size < 100_000_000 else { return L.t("Dosya beklenenden büyük.", "The file is larger than expected.") }

        let unzip = Run.capture("/usr/bin/ditto", ["-x", "-k", zip.path, work.path], timeout: 120)
        guard unzip.status == 0 else { return L.t("Paket açılamadı.", "Couldn't unpack the update.") }
        let newApp = work.appendingPathComponent("Penguin.app").path

        // Doğrulama: kimlik, sürüm, imza, aynı geliştirici ekibi.
        guard !SafetyGuard.hasSymlink(newApp), let b = Bundle(path: newApp), b.bundleIdentifier == bundleId else {
            return L.t("İndirilen paket Penguin değil.", "The download isn't Penguin.")
        }
        guard (b.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String) == r.versionText else {
            return L.t("İndirilen sürüm beklenen sürüm değil.", "The downloaded version isn't the expected one.")
        }
        let verify = Run.capture("/usr/bin/codesign", ["--verify", "--deep", "--strict", newApp], timeout: 60)
        guard verify.status == 0, teamId(newApp) == team else {
            return L.t("İndirilen paketin imzası doğrulanamadı.", "The download's signature couldn't be verified.")
        }

        // Değiştir: eskisi kenara, yenisi yerine; olmazsa eskisi geri.
        let old = appPath + ".old-\(UUID().uuidString)"
        do { try fm.moveItem(atPath: appPath, toPath: old) } catch { return error.localizedDescription }
        do {
            try fm.moveItem(atPath: newApp, toPath: appPath)
        } catch {
            try? fm.moveItem(atPath: old, toPath: appPath)
            return error.localizedDescription
        }
        try? fm.trashItem(at: URL(fileURLWithPath: old), resultingItemURL: nil)
        Log.write("Penguin \(currentText) → \(r.versionText) güncellendi")
        relaunch(appPath)
        return nil
    }

    /// Penguin kapandıktan sonra yenisini açar (kısa ömürlü yardımcı; iş bitince kendisi de kapanır).
    private static func relaunch(_ path: String) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        p.arguments = ["-c", "sleep 1; /usr/bin/open \"$0\"", path]
        try? p.run()
    }

    /// İmzalayan geliştirici ekibi (imza okunur, burada doğrulanmaz; doğrulama codesign ile).
    static func teamId(_ path: String) -> String? {
        var code: SecStaticCode?
        guard SecStaticCodeCreateWithPath(URL(fileURLWithPath: path) as CFURL, [], &code) == errSecSuccess, let code else { return nil }
        var info: CFDictionary?
        guard SecCodeCopySigningInformation(code, SecCSFlags(rawValue: kSecCSSigningInformation), &info) == errSecSuccess,
              let dict = info as? [String: Any] else { return nil }
        return dict[kSecCodeInfoTeamIdentifier as String] as? String
    }
}
