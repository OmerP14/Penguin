import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var window: PenguinWindow!
    private var brain: PenguinBrain!
    private var menu: PenguinMenu!
    private let fullScreen = FullScreenWatcher()
    private var searchWindow: SearchWindow?
    private var cleanerWindow: CleanerWindow?
    private var welcomeWindow: WelcomeWindow?
    private var devicesWindow: DevicesWindow?
    private var updatesWindow: UpdatesWindow?
    private var uninstallWindow: UninstallWindow?
    private var settings = Settings.load()

    /// Penguen şu an çalışıyor mu (görünür ve gizlenmemiş). Değilse tüm timer'lar durur.
    private var running = false

    func applicationDidFinishLaunching(_ notification: Notification) {
        guard let sprites = Sprites(scale: 2) else {
            let alert = NSAlert()
            alert.messageText = "Penguin"
            alert.informativeText = "Sprite sheet bulunamadı: penguin.png"
            alert.runModal()
            NSApp.terminate(nil)
            return
        }
        window = PenguinWindow(sprites: sprites)
        brain = PenguinBrain(window: window)
        menu = PenguinMenu(window: window)

        window.onClick = { [unowned self] in
            brain.onClick()      // zıplar
            menu.popUp()
        }
        window.onDragStart = { [unowned self] in brain.interrupt() }
        window.onDragEnd = { [unowned self] in brain.onDragEnd() }
        menu.onSetHidden = { [unowned self] _ in updateVisibility() }
        menu.onOpenSearch = { [unowned self] in openSearch() }
        menu.onOpenCleaner = { [unowned self] in openCleaner() }
        menu.onOpenDevices = { [unowned self] in openDevices() }
        menu.onOpenUpdates = { [unowned self] in openUpdates() }
        menu.onOpenUninstall = { [unowned self] in openUninstall() }

        // Tam ekran uygulama (oyun, video…) açılınca penguen tamamen durur (CPU %0).
        // Görünmez olmayı macOS anında yapar (.fullScreenNone); bu izleyici timer'ları durdurur.
        fullScreen.screenProvider = { [unowned self] in window.screen }
        fullScreen.onChange = { [unowned self] _ in updateVisibility() }

        // Ekran kilitlenince / uyuyunca pencere görünmez olur → timer'lar durur.
        NotificationCenter.default.addObserver(forName: NSWindow.didChangeOcclusionStateNotification,
                                               object: window, queue: .main) { [unowned self] _ in
            updateRunning()
        }

        fullScreen.check()
        updateVisibility()

        // İlk açılış: kendini tanıt ve Tam Disk Erişimi iste (bir kez).
        if !settings.welcomeShown { openWelcome() }
    }

    private func openWelcome() {
        let w = WelcomeWindow(sprites: window.sprites)
        w.onClose = { [unowned self] in
            settings.welcomeShown = true
            settings.save()
            DispatchQueue.main.async { self.welcomeWindow = nil }
        }
        welcomeWindow = w
        w.show()
    }

    // ───────────── Pencereler ─────────────

    /// Tek arama penceresi; kapanınca bırakılır.
    private func openSearch() {
        if searchWindow == nil {
            let w = SearchWindow(sprites: window.sprites)
            w.onWorking = { [unowned self] busy in brain.setWorking(busy) }
            w.onClose = { [unowned self] in
                // Pencere kapanma olayı bitince bırak.
                DispatchQueue.main.async { self.searchWindow = nil }
            }
            searchWindow = w
        }
        searchWindow?.show()
    }

    /// Tek temizlik penceresi; kapanınca bırakılır.
    private func openCleaner() {
        if cleanerWindow == nil {
            let w = CleanerWindow(sprites: window.sprites)
            w.onWorking = { [unowned self] busy in brain.setWorking(busy) }
            w.onClose = { [unowned self] in DispatchQueue.main.async { self.cleanerWindow = nil } }
            cleanerWindow = w
        }
        cleanerWindow?.show()
    }

    /// Tek cihaz şarjları penceresi; kapanınca bırakılır.
    private func openDevices() {
        if devicesWindow == nil {
            let w = DevicesWindow(sprites: window.sprites)
            w.onWorking = { [unowned self] busy in brain.setWorking(busy) }
            w.onClose = { [unowned self] in DispatchQueue.main.async { self.devicesWindow = nil } }
            devicesWindow = w
        }
        devicesWindow?.show()
    }

    /// Tek program kaldır penceresi; kaldırma bitince Temizlik o uygulamanın artıklarıyla açılır.
    private func openUninstall() {
        if uninstallWindow == nil {
            let w = UninstallWindow(sprites: window.sprites)
            w.onWorking = { [unowned self] busy in brain.setWorking(busy) }
            w.onClose = { [unowned self] in DispatchQueue.main.async { self.uninstallWindow = nil } }
            w.onUninstalled = { [unowned self] removed in
                openCleaner()
                cleanerWindow?.showAfterUninstall(removed)
            }
            uninstallWindow = w
        }
        uninstallWindow?.show()
    }

    /// Tek güncellemeler penceresi; kapanınca bırakılır.
    private func openUpdates() {
        if updatesWindow == nil {
            let w = UpdatesWindow(sprites: window.sprites)
            w.onWorking = { [unowned self] busy in brain.setWorking(busy) }
            w.onClose = { [unowned self] in DispatchQueue.main.async { self.updatesWindow = nil } }
            updatesWindow = w
        }
        updatesWindow?.show()
    }

    /// Gizle/Göster ve tam ekran durumuna göre pencereyi göster/sakla.
    private func updateVisibility() {
        let visible = !menu.userHidden && !fullScreen.isFullScreen
        if visible { window.show() } else { window.orderOut(nil) }
        updateRunning()
    }

    private func updateRunning() {
        let shouldRun = window.isVisible && window.occlusionState.contains(.visible)
        guard shouldRun != running else { return }
        running = shouldRun
        if shouldRun { brain.resume() } else { brain.pause() }
    }
}
