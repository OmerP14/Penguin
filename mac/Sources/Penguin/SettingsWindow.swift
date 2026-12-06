import AppKit
import ServiceManagement

/// Ayarlar penceresi — Windows sürümüyle aynı ayarlar, Mac'in kendi görünümüyle (Sistem Ayarları
/// gibi gruplanmış kutular, macOS anahtarları ve açılır menüleri). Her değişiklik anında uygulanır
/// ve kaydedilir (Kaydet düğmesi yok). Uzunsa kaydırılır.
final class SettingsWindow: NSWindowController, NSWindowDelegate {
    var onClose: (() -> Void)?
    /// Bir ayar değişti: uygula + kaydet.
    var onChange: ((Settings) -> Void)?
    /// "Penguin'i kaldır" onaylandı.
    var onUninstallPenguin: (() -> Void)?
    /// "Şimdi denetle": Penguin'in yeni sürümüne bak.
    var onCheckForUpdate: (() -> Void)?

    private var settings: Settings
    private let sprites: Sprites
    private let scroll = NSScrollView()
    private var loginSwitch: NSSwitch?
    private var loginNote: NSTextField?
    private var copyNote: NSTextField?

    init(sprites: Sprites, settings: Settings) {
        self.sprites = sprites
        self.settings = settings
        let height = min(720, (NSScreen.main?.visibleFrame.height ?? 800) - 80)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 580, height: height),
                              styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        window.titlebarAppearsTransparent = true
        window.minSize = NSSize(width: 520, height: 360)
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
        refreshStatus()
    }

    // ───────────── Arayüz ─────────────

    private func build() {
        guard let window, let content = window.contentView else { return }
        let keepScroll = scroll.contentView.bounds.origin
        content.subviews.forEach { $0.removeFromSuperview() }
        window.title = L.t("Ayarlar", "Settings")

        let stack = NSStackView()
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 8
        stack.edgeInsets = NSEdgeInsets(top: 4, left: 20, bottom: 20, right: 20)

        let header = NSStackView()
        header.orientation = .horizontal
        header.spacing = 10
        let title = NSTextField(labelWithString: L.t("Ayarlar", "Settings"))
        title.font = .systemFont(ofSize: 20, weight: .semibold)
        header.addArrangedSubview(SpriteView(image: sprites.frame(.happy, 0), size: 40))
        header.addArrangedSubview(title)
        stack.addArrangedSubview(header)
        stack.setCustomSpacing(16, after: header)

        // Bölüm: başlık + yuvarlak köşeli kutu, satırlar arasında ince çizgi (Sistem Ayarları gibi).
        var group: GroupBox?
        func section(_ s: String) {
            let t = NSTextField(labelWithString: s)
            t.font = .systemFont(ofSize: 13, weight: .semibold)
            if let last = stack.arrangedSubviews.last { stack.setCustomSpacing(20, after: last) }
            stack.addArrangedSubview(t)
            let g = GroupBox()
            stack.addArrangedSubview(g)
            g.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -40).isActive = true
            group = g
        }
        @discardableResult
        func row(_ title: String, _ detail: String, _ control: NSView) -> NSTextField {
            let t = NSTextField(labelWithString: title)
            t.font = .systemFont(ofSize: 13)
            let d = NSTextField(wrappingLabelWithString: detail)
            d.font = .systemFont(ofSize: 11)
            d.textColor = .secondaryLabelColor
            d.preferredMaxLayoutWidth = 340
            let texts = NSStackView(views: [t, d])
            texts.orientation = .vertical
            texts.alignment = .leading
            texts.spacing = 2
            group?.addRow(texts, control)
            return d
        }
        func toggle(_ on: Bool, _ change: @escaping (Bool) -> Void) -> NSSwitch {
            let s = NSSwitch()
            s.controlSize = .small
            s.state = on ? .on : .off
            attach(s) { change(s.state == .on) }
            return s
        }
        func popup(_ items: [String], _ selected: Int, _ change: @escaping (Int) -> Void) -> NSPopUpButton {
            let p = NSPopUpButton()
            p.addItems(withTitles: items)
            p.selectItem(at: selected)
            p.controlSize = .regular
            attach(p) { change(p.indexOfSelectedItem) }
            return p
        }

        // ── Genel
        section(L.t("Genel", "General"))
        row(L.t("Dil", "Language"),
            L.t("Menüde hemen, açık pencerelerde yeniden açınca değişir.", "Applies to the menu right away, and to open windows when you reopen them."),
            popup([L.t("Otomatik", "Automatic"), "Türkçe", "English"], ["auto", "tr", "en"].firstIndex(of: settings.language) ?? 0) { [weak self] i in
                guard let self else { return }
                settings.language = ["auto", "tr", "en"][i]
                changed()
                DispatchQueue.main.async { self.build(); self.refreshStatus() }   // yazılar yeni dilde
            })
        let login = toggle(false) { [weak self] on in self?.setLogin(on) }
        loginSwitch = login
        loginNote = row(L.t("Mac ile birlikte başlasın", "Start with your Mac"),
                        L.t("Oturum açınca Penguin kendiliğinden gelir.", "Penguin appears on its own when you log in."), login)

        // ── Penguin
        section("Penguin")
        row(L.t("Boyut", "Size"), L.t("Penguin'in ekrandaki büyüklüğü.", "How big Penguin is on screen."),
            popup([L.t("Küçük", "Small"), L.t("Orta", "Medium"), L.t("Büyük", "Large")], settings.penguinSize - 1) { [weak self] i in
                self?.settings.penguinSize = i + 1
                self?.changed()
            })
        row(L.t("Yerini hatırlasın", "Remember its place"),
            L.t("Sürüklediğin yerde açılır. Kapalıysa hep sağ altta başlar.", "Opens where you last dragged it. If off, it always starts at the bottom right."),
            toggle(settings.rememberPosition) { [weak self] on in
                guard let self else { return }
                settings.rememberPosition = on
                if !on { settings.positionX = nil; settings.positionY = nil }
                changed()
            })
        row(L.t("Konuşma balonları", "Speech bubbles"),
            L.t("Bir iş bitince küçük bir balonla haber verir (\"1,2 GB temizledim!\", düşük pil…).",
                "Tells you in a little bubble when a job is done (\"Freed 1.2 GB!\", low battery…)."),
            toggle(settings.speechBubbles) { [weak self] on in self?.settings.speechBubbles = on; self?.changed() })
        row(L.t("Pencerelerin üstünde dursun", "Stay on top of windows"),
            L.t("Kapatırsan pencerelerin arkasında kalır. Menüye her zaman menü çubuğundaki simgeden ulaşırsın.",
                "If off, it stays behind windows. The menu bar icon always reaches the menu."),
            toggle(settings.alwaysOnTop) { [weak self] on in self?.settings.alwaysOnTop = on; self?.changed() })
        row(L.t("Tam ekran video ve oyunlarda gizlen", "Hide during full-screen video and games"),
            L.t("Bir şeyi tam ekran yaptığında Penguin kaybolur ve tamamen durur.",
                "When something goes full screen, Penguin disappears and stops completely."),
            toggle(settings.hideInFullscreen) { [weak self] on in self?.settings.hideInFullscreen = on; self?.changed() })

        // ── Cihaz şarjları
        section(L.t("Cihaz şarjları", "Device batteries"))
        row(L.t("Şarj süresi tahmini", "Charge time estimate"),
            L.t("Şarj olurken ne zaman dolacağını, pildeyken ne kadar yeteceğini tahmin eder; pil azalınca haber verir. Bunun için Penguin 30 dakikada bir cihazlarına sessizce bakar.",
                "Estimates when a device will be full and how long its battery will last, and tells you when it runs low. Penguin quietly checks your devices every 30 minutes for this."),
            toggle(settings.batteryEstimates) { [weak self] on in self?.settings.batteryEstimates = on; self?.changed() })

        // ── Kopyalama
        section(L.t("Kopyalama", "Copying"))
        copyNote = row(L.t("Seçtiğim metni otomatik kopyala", "Copy selected text automatically"),
            L.t("Fareyle bir metni seçtiğinde panoya kendiliğinden kopyalanır. Şifre alanlarında çalışmaz.",
                "When you select text with the mouse, it's copied to the clipboard on its own. Never in password fields."),
            toggle(settings.copyOnSelect) { [weak self] on in
                guard let self else { return }
                settings.copyOnSelect = on
                changed()
                if on && !SelectionCopier.trusted { SelectionCopier.requestTrust() }
                refreshStatus()
            })
        row(L.t("Ekran görüntülerini panoya al", "Put screenshots on the clipboard"),
            L.t("Cmd+Shift+3, 4 ya da 5 ile aldığın görüntü hemen panoya gelir; Cmd+V ile yapıştırabilirsin.",
                "A screenshot you take with Cmd+Shift+3, 4 or 5 lands on the clipboard right away; paste it with Cmd+V."),
            toggle(settings.copyScreenshots) { [weak self] on in self?.settings.copyScreenshots = on; self?.changed() })

        // ── Kurulum
        section(L.t("Kurulum", "Installation"))
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
        let checked = settings.lastUpdateCheck.map { d -> String in
            let f = DateFormatter(); f.locale = L.locale; f.dateStyle = .medium; f.timeStyle = .short
            return L.t("Son denetim: \(f.string(from: d)).", "Last checked: \(f.string(from: d)).")
        } ?? L.t("Henüz yeni sürüm denetlenmedi.", "Not checked for a new version yet.")
        row(L.t("Penguin \(version)", "Penguin \(version)"), checked,
            button(L.t("Şimdi denetle", "Check now")) { [weak self] in self?.onCheckForUpdate?() })
        row(L.t("Yeni sürümleri kendiliğinden denetle", "Check for new versions automatically"),
            L.t("Açılışta, günde en fazla bir kez GitHub'da Penguin'in yeni sürümüne bakar; varsa kurmadan önce sorar.",
                "On startup, at most once a day, looks for a new Penguin on GitHub; asks before installing."),
            toggle(settings.autoUpdate) { [weak self] on in self?.settings.autoUpdate = on; self?.changed() })
        row(L.t("Kurulu", "Installed"),
            Bundle.main.bundlePath.replacingOccurrences(of: NSHomeDirectory(), with: "~"),
            button(L.t("Finder'da göster", "Show in Finder")) {
                NSWorkspace.shared.activateFileViewerSelecting([Bundle.main.bundleURL])
            })
        row(L.t("Penguin'i kaldır", "Uninstall Penguin"),
            L.t("Uygulamayı, ayarlarını ve \"Mac ile başlat\"ı kaldırır. Temizlikte Çöp Sepeti'ne taşıdıkların orada kalır.",
                "Removes the app, its settings and \"Start with your Mac\". What you moved to the Trash stays there."),
            button(L.t("Kaldır…", "Uninstall…")) { [weak self] in self?.confirmUninstallPenguin() })

        // Kaydırma
        let doc = SettingsFlippedView()
        doc.translatesAutoresizingMaskIntoConstraints = false
        stack.translatesAutoresizingMaskIntoConstraints = false
        doc.addSubview(stack)
        scroll.documentView = doc
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false
        scroll.translatesAutoresizingMaskIntoConstraints = false
        content.addSubview(scroll)
        NSLayoutConstraint.activate([
            scroll.topAnchor.constraint(equalTo: content.safeAreaLayoutGuide.topAnchor),
            scroll.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            scroll.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            scroll.bottomAnchor.constraint(equalTo: content.bottomAnchor),
            stack.topAnchor.constraint(equalTo: doc.topAnchor),
            stack.leadingAnchor.constraint(equalTo: doc.leadingAnchor),
            stack.trailingAnchor.constraint(equalTo: doc.trailingAnchor),
            stack.bottomAnchor.constraint(equalTo: doc.bottomAnchor),
            doc.widthAnchor.constraint(equalTo: scroll.contentView.widthAnchor),
        ])
        content.layoutSubtreeIfNeeded()
        scroll.contentView.scroll(to: keepScroll)
    }

    private func button(_ title: String, _ action: @escaping () -> Void) -> NSButton {
        let b = NSButton(title: title, target: nil, action: nil)
        b.bezelStyle = .rounded
        attach(b, action)
        return b
    }

    private func changed() {
        onChange?(settings)
    }

    /// Giriş öğesi ve Erişilebilirlik izni durumunu yazılara yansıtır (pencereye dönünce de).
    private func refreshStatus() {
        let status = SMAppService.mainApp.status
        loginSwitch?.state = status == .enabled || status == .requiresApproval ? .on : .off
        if status == .requiresApproval {
            loginNote?.stringValue = L.t("macOS onay bekliyor: Sistem Ayarları → Genel → Giriş Öğeleri'nde Penguin'i aç.",
                                         "macOS needs approval: System Settings → General → Login Items, turn on Penguin.")
            loginNote?.textColor = .systemOrange
        }
        if settings.copyOnSelect && !SelectionCopier.trusted {
            copyNote?.stringValue = L.t("İzin gerekiyor: Sistem Ayarları → Gizlilik ve Güvenlik → Erişilebilirlik'te Penguin'i aç. Bu izin sadece seçili metni okumak (gerekirse Cmd+C) için.",
                                        "Needs permission: System Settings → Privacy & Security → Accessibility, turn on Penguin. It's only used to read the selection (or press Cmd+C).")
            copyNote?.textColor = .systemOrange
        } else {
            copyNote?.stringValue = L.t("Fareyle bir metni seçtiğinde panoya kendiliğinden kopyalanır. Şifre alanlarında çalışmaz.",
                                        "When you select text with the mouse, it's copied to the clipboard on its own. Never in password fields.")
            copyNote?.textColor = .secondaryLabelColor
        }
    }

    private func setLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch {
            if on { SMAppService.openSystemSettingsLoginItems() }
        }
        refreshStatus()
    }

    private func confirmUninstallPenguin() {
        guard let window else { return }
        let alert = NSAlert()
        alert.messageText = L.t("Penguin kaldırılsın mı?", "Uninstall Penguin?")
        alert.informativeText = L.t("Penguin ve ayarları Çöp Sepeti'ne taşınacak ve Penguin kapanacak.",
                                    "Penguin and its settings will be moved to the Trash, and Penguin will quit.")
        alert.addButton(withTitle: L.t("Kaldır", "Uninstall"))
        let cancel = alert.addButton(withTitle: L.t("Vazgeç", "Cancel"))
        cancel.keyEquivalent = "\u{1b}"
        alert.beginSheetModal(for: window) { [weak self] resp in
            if resp == .alertFirstButtonReturn { self?.onUninstallPenguin?() }
        }
    }

    func windowDidBecomeKey(_ notification: Notification) { refreshStatus() }

    func windowWillClose(_ notification: Notification) { onClose?() }
}

/// Bir kontrole kapanış (closure) bağlar.
private func attach(_ control: NSControl, _ action: @escaping () -> Void) {
    let target = SettingsTarget(action)
    control.target = target
    control.action = #selector(SettingsTarget.fire)
    objc_setAssociatedObject(control, "settingsTarget", target, .OBJC_ASSOCIATION_RETAIN)
}

private final class SettingsTarget: NSObject {
    private let action: () -> Void
    init(_ action: @escaping () -> Void) { self.action = action }
    @objc func fire() { action() }
}

private final class SettingsFlippedView: NSView {
    override var isFlipped: Bool { true }
}

/// Sistem Ayarları'ndaki gibi yuvarlak köşeli grup kutusu; satırlar arasında ince çizgi.
private final class GroupBox: NSView {
    private let rows = NSStackView()

    init() {
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
        wantsLayer = true
        layer?.cornerRadius = 10
        layer?.borderWidth = 1
        rows.orientation = .vertical
        rows.alignment = .leading
        rows.spacing = 0
        rows.translatesAutoresizingMaskIntoConstraints = false
        addSubview(rows)
        NSLayoutConstraint.activate([
            rows.topAnchor.constraint(equalTo: topAnchor),
            rows.leadingAnchor.constraint(equalTo: leadingAnchor),
            rows.trailingAnchor.constraint(equalTo: trailingAnchor),
            rows.bottomAnchor.constraint(equalTo: bottomAnchor),
        ])
    }

    required init?(coder: NSCoder) { fatalError() }

    override func updateLayer() {
        layer?.backgroundColor = NSColor.labelColor.withAlphaComponent(0.04).cgColor
        layer?.borderColor = NSColor.separatorColor.cgColor
    }
    override var wantsUpdateLayer: Bool { true }

    func addRow(_ texts: NSView, _ control: NSView) {
        if !rows.arrangedSubviews.isEmpty {
            let line = NSBox()
            line.boxType = .separator
            rows.addArrangedSubview(line)
            line.leadingAnchor.constraint(equalTo: rows.leadingAnchor, constant: 12).isActive = true
            line.trailingAnchor.constraint(equalTo: rows.trailingAnchor, constant: -12).isActive = true
        }
        let row = NSView()
        row.translatesAutoresizingMaskIntoConstraints = false
        texts.translatesAutoresizingMaskIntoConstraints = false
        control.translatesAutoresizingMaskIntoConstraints = false
        row.addSubview(texts)
        row.addSubview(control)
        control.setContentHuggingPriority(.required, for: .horizontal)
        control.setContentCompressionResistancePriority(.required, for: .horizontal)
        texts.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        NSLayoutConstraint.activate([
            texts.topAnchor.constraint(equalTo: row.topAnchor, constant: 10),
            texts.bottomAnchor.constraint(equalTo: row.bottomAnchor, constant: -10),
            texts.leadingAnchor.constraint(equalTo: row.leadingAnchor, constant: 12),
            texts.trailingAnchor.constraint(lessThanOrEqualTo: control.leadingAnchor, constant: -16),
            texts.widthAnchor.constraint(lessThanOrEqualToConstant: 360),
            control.trailingAnchor.constraint(equalTo: row.trailingAnchor, constant: -12),
            control.centerYAnchor.constraint(equalTo: row.centerYAnchor),
        ])
        rows.addArrangedSubview(row)
        row.widthAnchor.constraint(equalTo: rows.widthAnchor).isActive = true
    }
}
