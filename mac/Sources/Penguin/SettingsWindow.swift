import AppKit
import ServiceManagement

/// Ayarlar penceresi. Her değişiklik hemen uygulanır ve kaydedilir (Kaydet düğmesi yok).
final class SettingsWindow: NSWindowController, NSWindowDelegate {
    var onClose: (() -> Void)?
    /// Bir ayar değişti: uygula + kaydet.
    var onChange: ((Settings) -> Void)?

    private var settings: Settings
    private let sprites: Sprites
    private var loginSwitch: NSSwitch?
    private var loginNote: NSTextField?

    init(sprites: Sprites, settings: Settings) {
        self.sprites = sprites
        self.settings = settings
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 600),
                              styleMask: [.titled, .closable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        window.titlebarAppearsTransparent = true
        window.isReleasedWhenClosed = false
        window.center()
        super.init(window: window)
        window.delegate = self
        build()
    }

    required init?(coder: NSCoder) { fatalError() }

    func show() {
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
        refreshLogin()
    }

    // ───────────── Arayüz ─────────────

    private func build() {
        guard let window, let content = window.contentView else { return }
        content.subviews.forEach { $0.removeFromSuperview() }
        window.title = L.t("Ayarlar", "Settings")

        let header = NSStackView()
        header.orientation = .horizontal
        header.spacing = 10
        let title = NSTextField(labelWithString: L.t("Ayarlar", "Settings"))
        title.font = .systemFont(ofSize: 20, weight: .semibold)
        header.addArrangedSubview(SpriteView(image: sprites.frame(.happy, 0), size: 40))
        header.addArrangedSubview(title)

        let stack = NSStackView()
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 14

        func section(_ s: String) {
            let t = NSTextField(labelWithString: s.uppercased(with: L.locale))
            t.font = .systemFont(ofSize: 11, weight: .semibold)
            t.textColor = .secondaryLabelColor
            if let last = stack.arrangedSubviews.last { stack.setCustomSpacing(22, after: last) }
            stack.addArrangedSubview(t)
        }
        func row(_ title: String, _ detail: String, _ control: NSView) -> NSTextField {
            let t = NSTextField(labelWithString: title)
            t.font = .systemFont(ofSize: 13, weight: .medium)
            let d = NSTextField(wrappingLabelWithString: detail)
            d.font = .systemFont(ofSize: 11)
            d.textColor = .secondaryLabelColor
            let texts = NSStackView(views: [t, d])
            texts.orientation = .vertical
            texts.alignment = .leading
            texts.spacing = 2
            let r = NSStackView(views: [texts, control])
            r.orientation = .horizontal
            r.alignment = .centerY
            r.spacing = 16
            texts.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            control.setContentHuggingPriority(.required, for: .horizontal)
            stack.addArrangedSubview(r)
            r.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
            return d
        }
        func toggle(_ on: Bool, _ change: @escaping (Bool) -> Void) -> NSSwitch {
            let s = NSSwitch()
            s.state = on ? .on : .off
            let target = SettingsTarget { change(s.state == .on) }
            s.target = target
            s.action = #selector(SettingsTarget.fire)
            objc_setAssociatedObject(s, "t", target, .OBJC_ASSOCIATION_RETAIN)
            return s
        }

        // Genel
        section(L.t("Genel", "General"))
        let lang = NSPopUpButton()
        lang.addItems(withTitles: [L.t("Otomatik", "Automatic"), "Türkçe", "English"])
        lang.selectItem(at: ["auto", "tr", "en"].firstIndex(of: settings.language) ?? 0)
        let langTarget = SettingsTarget { [weak self, weak lang] in
            guard let self, let lang else { return }
            settings.language = ["auto", "tr", "en"][lang.indexOfSelectedItem]
            changed()
            // Yazılar yeni dilde: pencereyi yeniden kur.
            DispatchQueue.main.async { self.build(); self.refreshLogin() }
        }
        lang.target = langTarget
        lang.action = #selector(SettingsTarget.fire)
        objc_setAssociatedObject(lang, "t", langTarget, .OBJC_ASSOCIATION_RETAIN)
        _ = row(L.t("Dil", "Language"),
                L.t("Menü hemen değişir; açık pencereler yeniden açılınca.", "Menus change right away; open windows when reopened."), lang)

        let login = toggle(false) { [weak self] on in self?.setLogin(on) }
        loginSwitch = login
        loginNote = row(L.t("Mac açılınca başlasın", "Open at login"),
                        L.t("Oturum açınca Penguin kendiliğinden gelir.", "Penguin appears on its own when you log in."), login)

        // Penguin
        section("Penguin")
        let size = NSSegmentedControl(labels: [L.t("Küçük", "Small"), L.t("Orta", "Medium"), L.t("Büyük", "Large")],
                                      trackingMode: .selectOne, target: nil, action: nil)
        size.selectedSegment = settings.penguinSize - 1
        let sizeTarget = SettingsTarget { [weak self, weak size] in
            guard let self, let size else { return }
            settings.penguinSize = size.selectedSegment + 1
            changed()
        }
        size.target = sizeTarget
        size.action = #selector(SettingsTarget.fire)
        objc_setAssociatedObject(size, "t", sizeTarget, .OBJC_ASSOCIATION_RETAIN)
        _ = row(L.t("Boyut", "Size"), L.t("Penguin'in ekrandaki büyüklüğü.", "How big Penguin is on screen."), size)

        _ = row(L.t("Yerini hatırlasın", "Remember its place"),
                L.t("Sürüklediğin yerde açılır. Kapalıysa hep sağ altta başlar.",
                    "Opens where you last dragged it. If off, it always starts at the bottom right."),
                toggle(settings.rememberPosition) { [weak self] on in
                    guard let self else { return }
                    settings.rememberPosition = on
                    if !on { settings.positionX = nil; settings.positionY = nil }
                    changed()
                })
        _ = row(L.t("Konuşma balonları", "Speech bubbles"),
                L.t("Bir iş bitince küçük bir balonla haber verir (\"1,2 GB temizledim!\").",
                    "Tells you with a little bubble when a job is done (\"Freed 1.2 GB!\")."),
                toggle(settings.speechBubbles) { [weak self] on in self?.settings.speechBubbles = on; self?.changed() })
        _ = row(L.t("Pencerelerin üstünde dursun", "Stay on top of windows"),
                L.t("Kapatırsan pencerelerin arkasında kalır. Menüye her zaman menü çubuğundaki simgeden ulaşırsın.",
                    "If off, it stays behind windows. The menu bar icon always reaches the menu."),
                toggle(settings.alwaysOnTop) { [weak self] on in self?.settings.alwaysOnTop = on; self?.changed() })
        _ = row(L.t("Tam ekran video ve oyunlarda gizlen", "Hide during full-screen video and games"),
                L.t("Bir şeyi tam ekran yaptığında Penguin kaybolur ve tamamen durur.",
                    "When something goes full screen, Penguin disappears and stops completely."),
                toggle(settings.hideInFullscreen) { [weak self] on in self?.settings.hideInFullscreen = on; self?.changed() })

        // Hakkında
        section(L.t("Hakkında", "About"))
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
        let folder = NSButton(title: L.t("Kayıtları aç", "Open logs"), target: self, action: #selector(openFolder))
        folder.bezelStyle = .rounded
        _ = row(L.t("Penguin \(version)", "Penguin \(version)"),
                L.t("İnternete bağlanmaz; ayarlar ve silinenlerin kaydı bu Mac'te durur.",
                    "Works offline; settings and the log of what was removed stay on this Mac."), folder)

        for v in [header, stack] as [NSView] {
            v.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(v)
        }
        NSLayoutConstraint.activate([
            header.topAnchor.constraint(equalTo: content.topAnchor, constant: 34),
            header.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 24),
            stack.topAnchor.constraint(equalTo: header.bottomAnchor, constant: 18),
            stack.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 24),
            stack.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -24),
            stack.bottomAnchor.constraint(lessThanOrEqualTo: content.bottomAnchor, constant: -20),
        ])
        content.layoutSubtreeIfNeeded()
        let fitting = stack.fittingSize.height + 34 + 40 + 18 + 30
        window.setContentSize(NSSize(width: 520, height: fitting))
    }

    private func changed() {
        onChange?(settings)
    }

    // ───────────── Girişte başlat (macOS'un kendi oturum öğesi) ─────────────

    private func refreshLogin() {
        let status = SMAppService.mainApp.status
        loginSwitch?.state = status == .enabled || status == .requiresApproval ? .on : .off
        if status == .requiresApproval {
            loginNote?.stringValue = L.t("macOS onay bekliyor: Sistem Ayarları → Genel → Giriş Öğeleri'nde Penguin'i aç.",
                                         "macOS needs approval: System Settings → General → Login Items, turn on Penguin.")
        }
    }

    private func setLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch {
            if on { SMAppService.openSystemSettingsLoginItems() }
        }
        Log.write("Girişte başlat: \(on ? "açık" : "kapalı") (durum \(SMAppService.mainApp.status.rawValue))")
        refreshLogin()
    }

    @objc private func openFolder() {
        try? FileManager.default.createDirectory(atPath: Log.directory, withIntermediateDirectories: true)
        NSWorkspace.shared.open(URL(fileURLWithPath: Log.directory))
    }

    func windowDidBecomeKey(_ notification: Notification) { refreshLogin() }

    func windowWillClose(_ notification: Notification) { onClose?() }
}

/// Kontroller için kapanış (closure) hedefi.
private final class SettingsTarget: NSObject {
    private let action: () -> Void
    init(_ action: @escaping () -> Void) { self.action = action }
    @objc func fire() { action() }
}
