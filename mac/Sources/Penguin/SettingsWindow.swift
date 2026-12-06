import AppKit
import ServiceManagement

/// Ayarlar penceresi — Windows sürümüyle aynı düzen ve görünüm (src/Penguin/SettingsForm.cs):
/// her satır başlık + kısa açıklama + sağda anahtar / seçenek grubu / düğme. Değişiklik anında
/// uygulanır ve kaydedilir (Kaydet düğmesi yok). Uzunsa kaydırılır.
final class SettingsWindow: NSWindowController, NSWindowDelegate {
    var onClose: (() -> Void)?
    /// Bir ayar değişti: uygula + kaydet.
    var onChange: ((Settings) -> Void)?
    /// "Penguin'i kaldır" onaylandı.
    var onUninstallPenguin: (() -> Void)?

    private var settings: Settings
    private var loginToggle: ToggleView?
    private var loginNote: NSTextField?
    private let scroll = NSScrollView()

    init(settings: Settings) {
        self.settings = settings
        let height = min(760, (NSScreen.main?.visibleFrame.height ?? 800) - 80)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 640, height: height),
                              styleMask: [.titled, .closable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        Theme.apply(window)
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
        let keepScroll = scroll.contentView.bounds.origin
        content.subviews.forEach { $0.removeFromSuperview() }
        window.title = L.t("Ayarlar", "Settings")
        content.wantsLayer = true
        content.layer?.backgroundColor = Theme.night.cgColor

        let stack = NSStackView()
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 16
        stack.edgeInsets = NSEdgeInsets(top: 16, left: 24, bottom: 20, right: 24)

        func section(_ s: String) {
            let t = NSTextField(labelWithString: s)
            t.font = .systemFont(ofSize: 17, weight: .semibold)
            t.textColor = Theme.snow
            if let last = stack.arrangedSubviews.last { stack.setCustomSpacing(26, after: last) }
            stack.addArrangedSubview(t)
            stack.setCustomSpacing(12, after: t)
        }
        @discardableResult
        func row(_ title: String, _ detail: String, _ control: NSView) -> NSTextField {
            let t = NSTextField(labelWithString: title)
            t.font = .systemFont(ofSize: 13.5, weight: .semibold)
            t.textColor = Theme.snow
            let d = NSTextField(wrappingLabelWithString: detail)
            d.font = .systemFont(ofSize: 12)
            d.textColor = Theme.mist
            d.preferredMaxLayoutWidth = 300
            let texts = NSStackView(views: [t, d])
            texts.orientation = .vertical
            texts.alignment = .leading
            texts.spacing = 4
            let spacer = NSView()
            spacer.setContentHuggingPriority(.init(1), for: .horizontal)
            let r = NSStackView(views: [texts, spacer, control])
            r.orientation = .horizontal
            r.alignment = .top
            r.spacing = 16
            d.widthAnchor.constraint(lessThanOrEqualToConstant: 300).isActive = true
            stack.addArrangedSubview(r)
            r.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -48).isActive = true
            return d
        }
        func toggle(_ on: Bool, _ change: @escaping (Bool) -> Void) -> ToggleView {
            let t = ToggleView(isOn: on)
            t.onChange = change
            return t
        }

        // ── Genel
        section(L.t("Genel", "General"))
        let lang = SegmentedView(options: [L.t("Otomatik", "Automatic"), "Türkçe", "English"],
                                 selected: ["auto", "tr", "en"].firstIndex(of: settings.language) ?? 0)
        lang.onChange = { [weak self] i in
            guard let self else { return }
            settings.language = ["auto", "tr", "en"][i]
            changed()
            DispatchQueue.main.async { self.build(); self.refreshLogin() }   // yazılar yeni dilde
        }
        row(L.t("Dil", "Language"),
            L.t("Değişiklik menüde hemen, açık pencerelerde yeniden açınca görünür.",
                "Applies to the menu right away, and to open windows when you reopen them."), lang)

        let login = toggle(false) { [weak self] on in self?.setLogin(on) }
        loginToggle = login
        loginNote = row(L.t("Mac ile birlikte başlasın", "Start with your Mac"),
                        L.t("Mac'i açınca Penguin kendiliğinden gelir.", "Penguin appears on its own when you turn on your Mac."), login)

        // ── Penguin
        section("Penguin")
        let size = SegmentedView(options: [L.t("Küçük", "Small"), L.t("Orta", "Medium"), L.t("Büyük", "Large")],
                                 selected: settings.penguinSize - 1)
        size.onChange = { [weak self] i in self?.settings.penguinSize = i + 1; self?.changed() }
        row(L.t("Boyut", "Size"), L.t("Penguin'in ekrandaki büyüklüğü.", "How big Penguin is on screen."), size)

        row(L.t("Yerini hatırlasın", "Remember its place"),
            L.t("Sürüklediğin yerde açılır. Kapalıysa hep sağ altta başlar.",
                "Opens where you last dragged it. If off, it always starts at the bottom right."),
            toggle(settings.rememberPosition) { [weak self] on in
                guard let self else { return }
                settings.rememberPosition = on
                if !on { settings.positionX = nil; settings.positionY = nil }
                changed()
            })
        row(L.t("Konuşma balonları", "Speech bubbles"),
            L.t("Bir iş bitince Penguin küçük bir balonla haber verir (\"1,2 GB temizledim!\"…).",
                "When a job is done, Penguin tells you in a little bubble (\"Freed 1.2 GB!\"…)."),
            toggle(settings.speechBubbles) { [weak self] on in self?.settings.speechBubbles = on; self?.changed() })
        row(L.t("Pencerelerin üstünde dursun", "Stay on top of windows"),
            L.t("Kapatırsan Penguin pencerelerin arkasında kalır; masaüstüne dönünce görünür. Menüye her zaman menü çubuğundaki simgeden ulaşabilirsin.",
                "If off, Penguin stays behind windows and shows when you go to the desktop. The menu bar icon always reaches the menu."),
            toggle(settings.alwaysOnTop) { [weak self] on in self?.settings.alwaysOnTop = on; self?.changed() })
        row(L.t("Tam ekran video ve oyunlarda gizlen", "Hide during full-screen video and games"),
            L.t("YouTube'u tam ekran yaptığında ya da bir oyun açtığında Penguin kaybolur ve tamamen durur.",
                "When you put YouTube in full screen or open a game, Penguin disappears and stops completely."),
            toggle(settings.hideInFullscreen) { [weak self] on in self?.settings.hideInFullscreen = on; self?.changed() })

        // ── Kurulum
        section(L.t("Kurulum", "Installation"))
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
        let folder = PillButton(L.t("Klasörü aç", "Open folder"))
        folder.onClick = { NSWorkspace.shared.activateFileViewerSelecting([Bundle.main.bundleURL]) }
        row(L.t("Kurulu · sürüm \(version)", "Installed · version \(version)"),
            Bundle.main.bundlePath.replacingOccurrences(of: NSHomeDirectory(), with: "~"), folder)
        let logs = PillButton(L.t("Kayıtları aç", "Open log"))
        logs.onClick = {
            try? FileManager.default.createDirectory(atPath: Log.directory, withIntermediateDirectories: true)
            NSWorkspace.shared.open(URL(fileURLWithPath: Log.directory))
        }
        row(L.t("Kayıtlar", "Log"),
            L.t("Penguin'in sildiği ve kaldırdığı her şeyin listesi bu Mac'te durur.",
                "A list of everything Penguin removed stays on this Mac."), logs)
        let remove = PillButton(L.t("Kaldır", "Uninstall"))
        remove.onClick = { [weak self] in self?.confirmUninstallPenguin() }
        row(L.t("Penguin'i kaldır", "Uninstall Penguin"),
            L.t("Uygulamayı, ayarlarını, kayıtlarını ve \"Mac ile başlat\"ı kaldırır. Temizlikte Çöp Sepeti'ne taşıdıkların orada kalır.",
                "Removes the app, its settings, its log and \"Start with your Mac\". What you moved to the Trash stays there."), remove)

        // Kaydırma
        let doc = SettingsFlippedView()
        doc.translatesAutoresizingMaskIntoConstraints = false
        stack.translatesAutoresizingMaskIntoConstraints = false
        doc.addSubview(stack)
        scroll.documentView = doc
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false
        scroll.scrollerStyle = .overlay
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

    private func changed() {
        onChange?(settings)
    }

    // ───────────── Mac ile başlat (macOS'un kendi giriş öğesi) ─────────────

    private func refreshLogin() {
        let status = SMAppService.mainApp.status
        loginToggle?.isOn = status == .enabled || status == .requiresApproval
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
        Log.write("Mac ile başlat: \(on ? "açık" : "kapalı") (durum \(SMAppService.mainApp.status.rawValue))")
        refreshLogin()
    }

    // ───────────── Penguin'i kaldır ─────────────

    private func confirmUninstallPenguin() {
        guard let window else { return }
        let alert = NSAlert()
        alert.messageText = L.t("Penguin kaldırılsın mı?", "Uninstall Penguin?")
        alert.informativeText = L.t("Penguin, ayarları ve kayıtları Çöp Sepeti'ne taşınacak ve Penguin kapanacak.",
                                    "Penguin, its settings and its log will be moved to the Trash, and Penguin will quit.")
        alert.addButton(withTitle: L.t("Kaldır", "Uninstall"))
        let cancel = alert.addButton(withTitle: L.t("Vazgeç", "Cancel"))
        cancel.keyEquivalent = "\u{1b}"
        alert.beginSheetModal(for: window) { [weak self] resp in
            if resp == .alertFirstButtonReturn { self?.onUninstallPenguin?() }
        }
    }

    func windowDidBecomeKey(_ notification: Notification) { refreshLogin() }

    func windowWillClose(_ notification: Notification) { onClose?() }
}

private final class SettingsFlippedView: NSView {
    override var isFlipped: Bool { true }
}
