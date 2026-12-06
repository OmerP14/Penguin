import AppKit
import ServiceManagement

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
    private var settingsWindow: SettingsWindow?
    private var bubble: SpeechBubble?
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
        L.apply(settings.language)
        window = PenguinWindow(sprites: sprites, size: settings.penguinPoints)
        window.setAlwaysOnTop(settings.alwaysOnTop)
        window.setHideInFullscreen(settings.hideInFullscreen)
        if settings.rememberPosition, let x = settings.positionX, let y = settings.positionY {
            window.place(at: NSPoint(x: x, y: y))
        }
        brain = PenguinBrain(window: window)
        menu = PenguinMenu(window: window)

        window.onClick = { [unowned self] in
            brain.onClick()      // zıplar
            menu.popUp()
        }
        window.onDragStart = { [unowned self] in brain.interrupt() }
        window.onDragEnd = { [unowned self] in
            brain.onDragEnd()
            savePosition()
        }
        menu.onSetHidden = { [unowned self] _ in updateVisibility() }
        menu.onOpenSearch = { [unowned self] in openSearch() }
        menu.onOpenCleaner = { [unowned self] in openCleaner() }
        menu.onOpenDevices = { [unowned self] in openDevices() }
        menu.onOpenUpdates = { [unowned self] in openUpdates() }
        menu.onOpenUninstall = { [unowned self] in openUninstall() }
        menu.onOpenSettings = { [unowned self] in openSettings() }
        menu.onResetPosition = { [unowned self] in
            settings.positionX = nil
            settings.positionY = nil
            settings.save()
        }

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

    // ───────────── Ayarlar ─────────────

    private func openSettings() {
        if settingsWindow == nil {
            let w = SettingsWindow(settings: settings)
            w.onChange = { [unowned self] new in apply(new) }
            w.onUninstallPenguin = { [unowned self] in uninstallPenguin() }
            w.onClose = { [unowned self] in DispatchQueue.main.async { self.settingsWindow = nil } }
            settingsWindow = w
        }
        settingsWindow?.show()
    }

    /// Ayarlar penceresinden gelen değişikliği uygula ve kaydet.
    private func apply(_ new: Settings) {
        var s = new
        // Konum ve karşılama burada tutulur (pencere açıkken sürüklenmiş olabilir).
        s.welcomeShown = settings.welcomeShown
        if s.rememberPosition { s.positionX = settings.positionX; s.positionY = settings.positionY }
        else { s.positionX = nil; s.positionY = nil }
        let languageChanged = s.language != settings.language
        settings = s
        settings.save()

        L.apply(s.language)
        if languageChanged { menu.rebuildStatusMenu() }
        window.setPenguinSize(s.penguinPoints)
        window.setAlwaysOnTop(s.alwaysOnTop)
        window.setHideInFullscreen(s.hideInFullscreen)
        if !s.speechBubbles { bubble?.dismiss() }
        if s.rememberPosition { savePosition() }
        updateVisibility()
    }

    /// Penguin'in kendi izleri Çöp'e: uygulama, ayar/log klasörü ve macOS'un onun adına tuttukları.
    /// Sadece Penguin'in kimliğiyle adlandırılmış, sembolik bağlantı olmayan yollar.
    private func uninstallPenguin() {
        try? SMAppService.mainApp.unregister()
        let fm = FileManager.default
        let id = "io.github.omerp14.penguin"
        let lib = SafetyGuard.library
        var paths = [Log.directory, lib + "/Caches/" + id, lib + "/HTTPStorages/" + id,
                     lib + "/Preferences/" + id + ".plist", lib + "/Saved Application State/" + id + ".savedState"]
        let app = Bundle.main.bundlePath
        if app.hasSuffix(".app"), Bundle.main.bundleIdentifier == id { paths.append(app) }
        for p in paths where SafetyGuard.cleanPath(p) == p && fm.fileExists(atPath: p) && !SafetyGuard.hasSymlink(p) {
            try? fm.trashItem(at: URL(fileURLWithPath: p), resultingItemURL: nil)
        }
        NSApp.terminate(nil)
    }

    private func savePosition() {
        guard settings.rememberPosition else { return }
        settings.positionX = window.frame.origin.x
        settings.positionY = window.frame.origin.y
        settings.save()
    }

    /// Penguen bir şey söyler (ayar açıksa ve penguen görünürse).
    func say(_ text: String) {
        guard settings.speechBubbles, window.isVisible else { return }
        bubble?.dismiss()
        let b = SpeechBubble()
        b.onDismiss = { [weak self, weak b] in
            DispatchQueue.main.async { if let self, self.bubble === b { self.bubble = nil } }
        }
        bubble = b
        b.say(text, above: window)
    }

    private func openWelcome() {
        let w = WelcomeWindow(sprites: window.sprites)
        w.onClose = { [unowned self] in
            settings.welcomeShown = true
            settings.save()
            say(L.t("Merhaba! Bir şey lazım olursa bana tıkla.", "Hi! Click me whenever you need something."))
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
            w.onSay = { [unowned self] text in say(text) }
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

    /// Tek program kaldır penceresi (uygulamayı ve artıklarını birlikte Çöp'e taşır).
    private func openUninstall() {
        if uninstallWindow == nil {
            let w = UninstallWindow(sprites: window.sprites)
            w.onSay = { [unowned self] text in say(text) }
            w.onWorking = { [unowned self] busy in brain.setWorking(busy) }
            w.onClose = { [unowned self] in DispatchQueue.main.async { self.uninstallWindow = nil } }
            uninstallWindow = w
        }
        uninstallWindow?.show()
    }

    /// Tek güncellemeler penceresi; kapanınca bırakılır.
    private func openUpdates() {
        if updatesWindow == nil {
            let w = UpdatesWindow(sprites: window.sprites)
            w.onSay = { [unowned self] text in say(text) }
            w.onWorking = { [unowned self] busy in brain.setWorking(busy) }
            w.onClose = { [unowned self] in DispatchQueue.main.async { self.updatesWindow = nil } }
            updatesWindow = w
        }
        updatesWindow?.show()
    }

    /// Gizle/Göster ve tam ekran durumuna göre pencereyi göster/sakla.
    private func updateVisibility() {
        let visible = !menu.userHidden && !(settings.hideInFullscreen && fullScreen.isFullScreen)
        if !visible { bubble?.dismiss() }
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
