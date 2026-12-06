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
    private let selectionCopier = SelectionCopier()
    private let screenshotCopier = ScreenshotCopier()
    /// Şarj süresi tahmini: 30 dakikada bir hafif pil okuması (sadece ayar açık ve penguen çalışırken).
    private var batteryTimer: Timer?
    /// Düşük pil uyarısı bir kez verilen cihazlar (şarj edilene / %30'u geçene kadar tekrar yok).
    private var lowWarned = Set<String>()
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

        // Kendi güncellemesi: açılıştan 15 sn sonra, günde en fazla 1 kez (tek seferlik zamanlayıcı).
        if settings.autoUpdate, Date().timeIntervalSince(settings.lastUpdateCheck ?? .distantPast) > 20 * 3600 {
            Timer.scheduledTimer(withTimeInterval: 15, repeats: false) { [weak self] _ in self?.checkForUpdate(manual: false) }
        }
    }

    // ───────────── Ayarlar ─────────────

    private func openSettings() {
        if settingsWindow == nil {
            let w = SettingsWindow(sprites: window.sprites, settings: settings)
            w.onChange = { [unowned self] new in apply(new) }
            w.onUninstallPenguin = { [unowned self] in uninstallPenguin() }
            w.onCheckForUpdate = { [unowned self] in checkForUpdate(manual: true) }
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
        s.lastUpdateCheck = settings.lastUpdateCheck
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
        updateFeatures()
        if s.rememberPosition { savePosition() }
        updateVisibility()
    }

    // ───────────── Kendi güncellemesi ─────────────

    private var updating = false

    private func checkForUpdate(manual: Bool) {
        guard !updating else { return }
        updating = true
        SelfUpdate.check { [weak self] release in
            DispatchQueue.main.async {
                guard let self else { return }
                self.updating = false
                self.settings.lastUpdateCheck = Date()
                self.settings.save()
                if let release { self.askToUpdate(release) }
                else if manual {
                    let a = NSAlert()
                    a.messageText = L.t("Penguin güncel", "Penguin is up to date")
                    a.informativeText = L.t("Sürüm \(SelfUpdate.currentText) en yenisi.", "Version \(SelfUpdate.currentText) is the latest.")
                    NSApp.activate(ignoringOtherApps: true)
                    a.runModal()
                }
            }
        }
    }

    private func askToUpdate(_ r: SelfUpdate.Release) {
        let a = NSAlert()
        a.messageText = L.t("Penguin \(r.versionText) hazır", "Penguin \(r.versionText) is available")
        var info = L.t("Şu an \(SelfUpdate.currentText) kullanıyorsun. Güncelleyeyim mi? Penguin birkaç saniye kapanıp yeniden açılır.",
                       "You have \(SelfUpdate.currentText). Update now? Penguin closes and reopens in a few seconds.")
        let notes = r.notes.trimmingCharacters(in: .whitespacesAndNewlines)
        if !notes.isEmpty { info += "\n\n" + String(notes.prefix(600)) }
        a.informativeText = info
        a.addButton(withTitle: L.t("Güncelle", "Update"))
        a.addButton(withTitle: L.t("Sonra", "Later"))
        NSApp.activate(ignoringOtherApps: true)
        guard a.runModal() == .alertFirstButtonReturn else { return }
        brain.setWorking(true)
        say(L.t("İndiriyorum…", "Downloading…"))
        SelfUpdate.install(r) { [weak self] error in
            DispatchQueue.main.async {
                guard let self else { return }
                if let error {
                    self.brain.setWorking(false)
                    let e = NSAlert()
                    e.messageText = L.t("Güncellenemedi", "Update failed")
                    e.informativeText = error
                    e.runModal()
                } else {
                    NSApp.terminate(nil)   // yenisi birazdan açılır
                }
            }
        }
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
            let w = DevicesWindow(sprites: window.sprites, estimates: settings.batteryEstimates)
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
        if shouldRun != running {
            running = shouldRun
            if shouldRun { brain.resume() } else { brain.pause() }
        }
        updateFeatures()
    }

    /// Ayarlara ve duruma göre kopyalayıcıları ve pil zamanlayıcısını açar/kapatır.
    private func updateFeatures() {
        let fullScreenNow = fullScreen.isFullScreen
        // Metin kopyalama tam ekranda (oyun, video) tamamen kapanır.
        if settings.copyOnSelect && !fullScreenNow { selectionCopier.start() } else { selectionCopier.stop() }
        if settings.copyScreenshots { screenshotCopier.start() } else { screenshotCopier.stop() }

        let logBattery = settings.batteryEstimates && !menu.userHidden && !(settings.hideInFullscreen && fullScreenNow)
        if logBattery, batteryTimer == nil {
            let t = Timer.scheduledTimer(withTimeInterval: 30 * 60, repeats: true) { [weak self] _ in self?.logBattery() }
            t.tolerance = 5 * 60
            batteryTimer = t
        } else if !logBattery, let t = batteryTimer {
            t.invalidate()
            batteryTimer = nil
        }
    }

    /// Sessiz pil kaydı (şarj tahmini için) + düşük pil uyarısı.
    private func logBattery() {
        DispatchQueue.global(qos: .utility).async { [weak self] in
            guard let devices = DeviceBattery.readLight() else { return }   // pencere okuyorsa bu tur atlanır
            BatteryHistory.record(devices)
            DispatchQueue.main.async {
                guard let self else { return }
                for d in devices {
                    guard let p = d.parts.map(\.percent).min() else { continue }
                    if d.charging || p > 30 { self.lowWarned.remove(d.name); continue }
                    if p <= 15, self.lowWarned.insert(d.name).inserted {
                        self.say(L.t("🔋 \(d.name): şarj %\(p) kaldı.", "🔋 \(d.name): \(p)% battery left."))
                    }
                }
            }
        }
    }
}
