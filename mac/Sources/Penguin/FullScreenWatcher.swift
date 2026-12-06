import AppKit

/// Tam ekran uygulama (oyun, tam ekran video, yeşil düğmeyle tam ekran) var mı?
///
/// Olay tabanlı: sadece masaüstü (Space) ya da etkin uygulama değişince bakılır; sürekli kontrol YOK.
/// Bakış: Dock'un o ekrandaki penceresi yok (tam ekran masaüstlerinde bulunmaz) VE başka bir
/// uygulamanın ekran genişliğinde, alt kenara inen penceresi var mı?
/// (Çentikli ekranlarda tam ekran pencere çentiğin altından başlar; Chrome araç çubuğunu ayrı pencereye koyar.)
/// Pencere adları okunmaz → Ekran Kaydı izni gerekmez.
final class FullScreenWatcher {
    /// Durum değişince çağrılır (true = tam ekran uygulama var).
    var onChange: ((Bool) -> Void)?
    private(set) var isFullScreen = false

    /// Hangi ekrana bakılacak (penguenin ekranı).
    var screenProvider: () -> NSScreen? = { NSScreen.main }

    private var observers: [NSObjectProtocol] = []
    private var burst: Timer?

    init() {
        let nc = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.activeSpaceDidChangeNotification,
                     NSWorkspace.didActivateApplicationNotification] {
            observers.append(nc.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                self?.scheduleCheck()
            })
        }
        observers.append(NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
            self?.scheduleCheck()
        })
    }

    deinit {
        observers.forEach { NSWorkspace.shared.notificationCenter.removeObserver($0) }
        observers.forEach { NotificationCenter.default.removeObserver($0) }
    }

    /// Olay geldi: hemen bak, sonra pencere listesi oturana kadar kısa bir seri halinde tekrar bak
    /// (0,1 sn arayla, en fazla 1,5 sn; sonra durur). macOS listeyi geçiş sırasında güncellediği
    /// için tek bir geç kontrol gecikme yaratır. Her bakış ~1 ms; seri bitince hiçbir şey çalışmaz.
    private func scheduleCheck() {
        burst?.invalidate()
        check()
        var remaining = 15
        let t = Timer(timeInterval: 0.1, repeats: true) { [weak self] timer in
            self?.check()
            remaining -= 1
            if remaining <= 0 { timer.invalidate() }
        }
        RunLoop.main.add(t, forMode: .common)
        burst = t
    }

    func check() {
        let now = detect()
        guard now != isFullScreen else { return }
        isFullScreen = now
        onChange?(now)
    }

    private func detect() -> Bool {
        guard let screen = screenProvider() ?? NSScreen.main,
              let primary = NSScreen.screens.first,
              let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID)
                as? [[String: Any]]
        else { return false }

        // AppKit koordinatı (sol alt) → CoreGraphics koordinatı (sol üst, ana ekrana göre).
        let f = screen.frame
        let screenCG = CGRect(x: f.minX, y: primary.frame.maxY - f.maxY, width: f.width, height: f.height)
        let me = ProcessInfo.processInfo.processIdentifier

        var dockOnScreen = false
        var coveringWindow = false

        for info in list {
            guard let layer = info[kCGWindowLayer as String] as? Int,
                  let pid = info[kCGWindowOwnerPID as String] as? pid_t, pid != me,
                  let boundsDict = info[kCGWindowBounds as String] as? NSDictionary,
                  let b = CGRect(dictionaryRepresentation: boundsDict)
            else { continue }

            // Normal masaüstünde Dock'un ekranı kaplayan bir penceresi (katman 20) hep vardır;
            // tam ekran masaüstünde yoktur.
            if layer == 20, b.intersects(screenCG),
               NSRunningApplication(processIdentifier: pid)?.bundleIdentifier == "com.apple.dock" {
                dockOnScreen = true
            }

            // Ekran genişliğinde, alt kenara kadar inen normal pencere. Tek pencerenin tüm ekranı
            // kaplaması aranmaz: Chrome tam ekranda araç çubuğunu ayrı pencerelere koyar
            // (sayfa penceresi y=160'tan başlar).
            if layer == 0,
               b.minX <= screenCG.minX + 1, b.maxX >= screenCG.maxX - 1,
               b.maxY >= screenCG.maxY - 1 {
                coveringWindow = true
            }
        }
        // Asıl işaret: tam ekran masaüstünde Dock'un penceresi yoktur. Kaplayan pencere şartı,
        // Dock'un başka bir sebeple listede olmadığı anlarda yanlış alarmı önler.
        return coveringWindow && !dockOnScreen
    }
}
