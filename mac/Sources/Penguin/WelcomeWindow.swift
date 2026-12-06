import AppKit

/// İlk açılış karşılaması: Penguin'i tanıtır ve Tam Disk Erişimi ister.
/// macOS bu izni uygulamaların kendiliğinden almasına izin vermez; sadece doğru ayar sayfası açılır.
/// İzin verilip verilmediğine pencereye geri dönülünce bakılır (sürekli kontrol yok).
final class WelcomeWindow: NSWindowController, NSWindowDelegate {
    var onClose: (() -> Void)?

    private let status = NSTextField(labelWithString: "")
    private let openButton = NSButton()
    private let doneButton = NSButton()
    private let penguin: SpriteView
    private let sprites: Sprites

    init(sprites: Sprites) {
        self.sprites = sprites
        penguin = SpriteView(image: sprites.frame(.happy, 0), size: 88)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 500, height: 400),
                              styleMask: [.titled, .closable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        window.title = "Penguin"
        window.titlebarAppearsTransparent = true
        window.isReleasedWhenClosed = false
        window.center()
        super.init(window: window)
        window.delegate = self
        build()
        refresh()
    }

    required init?(coder: NSCoder) { fatalError() }

    func show() {
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    private func build() {
        guard let content = window?.contentView else { return }

        let title = NSTextField(labelWithString: L.t("Merhaba, ben Penguin!", "Hi, I'm Penguin!"))
        title.font = .systemFont(ofSize: 22, weight: .bold)

        let intro = NSTextField(wrappingLabelWithString: L.t(
            "Ekranının köşesinde yaşıyorum. Bana tıklayınca dosya bulurum, kaldırdığın uygulamaların geride bıraktığı çöpleri temizlerim.",
            "I live in the corner of your screen. Click me to find files and clean up what removed apps left behind."))
        intro.font = .systemFont(ofSize: 13)

        let why = NSTextField(wrappingLabelWithString: L.t(
            "Bazı artıklar (Containers, Group Containers) macOS tarafından korunur. Onları da temizleyebilmem için Tam Disk Erişimi'ne ihtiyacım var:\n\n1. Aşağıdaki düğmeye bas.\n2. Açılan listede Penguin'in anahtarını aç.\n3. Buraya geri dön.\n\nİnternete bağlanmam; bu izni sadece senin onayladığın temizlik için kullanırım. Vermesen de diğer her şey çalışır.",
            "Some leftovers (Containers, Group Containers) are protected by macOS. To clean those too, I need Full Disk Access:\n\n1. Press the button below.\n2. Turn on Penguin in the list.\n3. Come back here.\n\nI don't go online; I only use this for cleanups you approve. Everything else works without it."))
        why.font = .systemFont(ofSize: 12)
        why.textColor = .secondaryLabelColor

        status.font = .systemFont(ofSize: 13, weight: .semibold)

        openButton.title = L.t("Ayarları aç", "Open Settings")
        openButton.bezelStyle = .rounded
        openButton.keyEquivalent = "\r"
        openButton.target = self
        openButton.action = #selector(openSettings)
        doneButton.bezelStyle = .rounded
        doneButton.target = self
        doneButton.action = #selector(done)

        let text = NSStackView(views: [title, intro, why])
        text.orientation = .vertical
        text.alignment = .leading
        text.spacing = 10

        for v in [penguin, text, status, openButton, doneButton] as [NSView] {
            v.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(v)
        }
        NSLayoutConstraint.activate([
            penguin.topAnchor.constraint(equalTo: content.topAnchor, constant: 40),
            penguin.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 24),
            text.topAnchor.constraint(equalTo: content.topAnchor, constant: 44),
            text.leadingAnchor.constraint(equalTo: penguin.trailingAnchor, constant: 18),
            text.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -24),
            intro.widthAnchor.constraint(equalTo: text.widthAnchor),
            why.widthAnchor.constraint(equalTo: text.widthAnchor),

            status.leadingAnchor.constraint(equalTo: text.leadingAnchor),
            status.centerYAnchor.constraint(equalTo: openButton.centerYAnchor),
            status.trailingAnchor.constraint(lessThanOrEqualTo: doneButton.leadingAnchor, constant: -10),
            text.bottomAnchor.constraint(lessThanOrEqualTo: openButton.topAnchor, constant: -16),

            openButton.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -20),
            openButton.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -18),
            doneButton.trailingAnchor.constraint(equalTo: openButton.leadingAnchor, constant: -8),
            doneButton.centerYAnchor.constraint(equalTo: openButton.centerYAnchor),
        ])
    }

    /// İzin durumuna göre yazıları günceller.
    private func refresh() {
        let granted = SafetyGuard.hasFullDiskAccess()
        status.stringValue = granted ? L.t("✅ İzin verildi, teşekkürler!", "✅ Access granted, thanks!") : ""
        status.textColor = .systemGreen
        openButton.isHidden = granted
        doneButton.title = granted ? L.t("Başlayalım", "Let's go") : L.t("Şimdilik değil", "Not now")
        doneButton.keyEquivalent = granted ? "\r" : ""
        penguin.image = sprites.frame(granted ? .happy : .idle, granted ? 2 : 0)
    }

    @objc private func openSettings() {
        NSWorkspace.shared.open(CleanerWindow.fullDiskSettingsURL)
    }

    @objc private func done() { close() }

    // Ayarlardan geri dönünce bak.
    func windowDidBecomeKey(_ notification: Notification) { refresh() }

    func windowWillClose(_ notification: Notification) { onClose?() }
}
