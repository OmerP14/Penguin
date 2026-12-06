import AppKit

/// "Cihaz şarjları" penceresi. Pencere açılınca ve Yenile'ye basınca okur.
/// Şarj süresi tahmini açıksa okumalar geçmişe yazılır ve kartlarda tahmin gösterilir; şarj olan bir
/// cihaz varken pencere açık kaldıkça 20 sn'de bir yenilenir (pencere kapanınca durur).
final class DevicesWindow: NSWindowController, NSWindowDelegate {
    private let sprites: Sprites
    var onWorking: ((Bool) -> Void)?
    var onClose: (() -> Void)?

    private let stack = NSStackView()
    private let scroll = NSScrollView()
    private let status = NSTextField(labelWithString: "")
    private let refreshButton = NSButton()
    private let emptyView = NSStackView()
    private let emptyPenguin: SpriteView
    private let emptyTitle = NSTextField(labelWithString: "")
    private let emptyDetail = NSTextField(wrappingLabelWithString: "")
    private var generation = 0
    private let estimates: Bool
    private var autoRefresh: Timer?

    init(sprites: Sprites, estimates: Bool) {
        self.sprites = sprites
        self.estimates = estimates
        emptyPenguin = SpriteView(image: sprites.frame(.walk, 0), size: 88)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 480, height: 460),
                              styleMask: [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        window.title = L.t("Cihaz şarjları", "Device batteries")
        window.titlebarAppearsTransparent = true
        window.minSize = NSSize(width: 400, height: 300)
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
        refresh()
    }

    // ───────────── Arayüz ─────────────

    private func build() {
        guard let content = window?.contentView else { return }

        let header = NSStackView()
        header.orientation = .horizontal
        header.spacing = 10
        let logo = SpriteView(image: sprites.frame(.idle, 0), size: 40)
        let title = NSTextField(labelWithString: L.t("Cihaz şarjları", "Device batteries"))
        title.font = .systemFont(ofSize: 20, weight: .semibold)
        header.addArrangedSubview(logo)
        header.addArrangedSubview(title)

        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        stack.edgeInsets = NSEdgeInsets(top: 4, left: 0, bottom: 4, right: 0)
        let doc = FlippedView()
        doc.translatesAutoresizingMaskIntoConstraints = false
        stack.translatesAutoresizingMaskIntoConstraints = false
        doc.addSubview(stack)
        scroll.documentView = doc
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false
        NSLayoutConstraint.activate([
            stack.topAnchor.constraint(equalTo: doc.topAnchor),
            stack.leadingAnchor.constraint(equalTo: doc.leadingAnchor),
            stack.trailingAnchor.constraint(equalTo: doc.trailingAnchor),
            stack.bottomAnchor.constraint(equalTo: doc.bottomAnchor),
            doc.widthAnchor.constraint(equalTo: scroll.contentView.widthAnchor),
        ])

        emptyView.orientation = .vertical
        emptyView.alignment = .centerX
        emptyView.spacing = 8
        emptyTitle.font = .systemFont(ofSize: 15, weight: .semibold)
        emptyTitle.alignment = .center
        emptyDetail.alignment = .center
        emptyDetail.textColor = .secondaryLabelColor
        emptyDetail.preferredMaxLayoutWidth = 340
        emptyView.addArrangedSubview(emptyPenguin)
        emptyView.addArrangedSubview(emptyTitle)
        emptyView.addArrangedSubview(emptyDetail)

        status.font = .systemFont(ofSize: 11)
        status.textColor = .secondaryLabelColor
        refreshButton.title = L.t("Yenile", "Refresh")
        refreshButton.bezelStyle = .rounded
        refreshButton.target = self
        refreshButton.action = #selector(refresh)

        for v in [header, scroll, emptyView, status, refreshButton] as [NSView] {
            v.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(v)
        }
        let m: CGFloat = 20
        NSLayoutConstraint.activate([
            header.topAnchor.constraint(equalTo: content.topAnchor, constant: 34),
            header.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            scroll.topAnchor.constraint(equalTo: header.bottomAnchor, constant: 14),
            scroll.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            scroll.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            scroll.bottomAnchor.constraint(equalTo: refreshButton.topAnchor, constant: -12),
            emptyView.centerXAnchor.constraint(equalTo: scroll.centerXAnchor),
            emptyView.centerYAnchor.constraint(equalTo: scroll.centerYAnchor),
            refreshButton.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            refreshButton.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -16),
            status.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            status.centerYAnchor.constraint(equalTo: refreshButton.centerYAnchor),
            status.trailingAnchor.constraint(lessThanOrEqualTo: refreshButton.leadingAnchor, constant: -10),
        ])
    }

    // ───────────── Okuma ─────────────

    @objc private func refresh() {
        generation += 1
        let gen = generation
        refreshButton.isEnabled = false
        status.stringValue = L.t("Okuyorum…", "Reading…")
        if stack.arrangedSubviews.isEmpty {
            showEmpty(title: L.t("Cihazlara bakıyorum…", "Checking devices…"), detail: "", image: sprites.frame(.walk, 0))
        }
        onWorking?(true)
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let (devices, btOff) = DeviceBattery.readAll()
            let history = self?.estimates == true ? BatteryHistory.record(devices.filter { !$0.parts.isEmpty }) : [:]
            DispatchQueue.main.async { [weak self] in
                guard let self, gen == self.generation else { return }
                onWorking?(false)
                refreshButton.isEnabled = true
                show(devices, bluetoothOff: btOff, history: history)
                autoRefresh?.invalidate()
                autoRefresh = nil
                if estimates, devices.contains(where: { $0.charging && !$0.parts.isEmpty }) {
                    autoRefresh = Timer.scheduledTimer(withTimeInterval: 20, repeats: false) { [weak self] _ in self?.refresh() }
                    autoRefresh?.tolerance = 2
                }
            }
        }
    }

    private func show(_ devices: [DeviceBatteryInfo], bluetoothOff: Bool, history: [String: [BatteryHistory.Reading]]) {
        stack.arrangedSubviews.forEach { $0.removeFromSuperview() }
        let time = DateFormatter()
        time.locale = L.locale
        time.dateFormat = "HH:mm"
        status.stringValue = L.t("Son okuma: \(time.string(from: Date()))", "Last read: \(time.string(from: Date()))")
            + (bluetoothOff ? L.t(" · Bluetooth kapalı", " · Bluetooth is off") : "")

        guard !devices.isEmpty else {
            showEmpty(title: L.t("Bağlı kablosuz cihaz bulamadım.", "No connected wireless devices found."),
                      detail: bluetoothOff
                        ? L.t("Bluetooth kapalı. Açınca AirPods, fare, klavye gibi cihazların pilini burada görürsün.",
                              "Bluetooth is off. Turn it on to see the battery of AirPods, mice, keyboards and more.")
                        : L.t("Cihazın açık ve bağlı olduğundan emin ol, sonra Yenile'ye bas.",
                              "Make sure the device is on and connected, then press Refresh."),
                      image: sprites.frame(.idle, 3))
            return
        }
        emptyView.isHidden = true
        scroll.isHidden = false
        for d in devices {
            let card = DeviceCard(d, estimate: estimates ? BatteryHistory.estimate(d, history) : nil)
            stack.addArrangedSubview(card)
            card.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        }
    }

    private func showEmpty(title: String, detail: String, image: CGImage) {
        scroll.isHidden = true
        emptyView.isHidden = false
        emptyPenguin.image = image
        emptyTitle.stringValue = title
        emptyDetail.stringValue = detail
        emptyDetail.isHidden = detail.isEmpty
    }

    func windowWillClose(_ notification: Notification) {
        generation += 1
        autoRefresh?.invalidate()
        autoRefresh = nil
        onWorking?(false)
        onClose?()
    }
}

private final class FlippedView: NSView {
    override var isFlipped: Bool { true }
}

/// Bir cihaz kartı: ikon · ad / bağlantı · pil çubuk(lar)ı.
private final class DeviceCard: NSView {
    init(_ d: DeviceBatteryInfo, estimate: String?) {
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
        wantsLayer = true
        layer?.cornerRadius = 10
        layer?.backgroundColor = NSColor.quaternaryLabelColor.withAlphaComponent(0.08).cgColor

        let icon = NSImageView(image: NSImage(systemSymbolName: DeviceCard.symbol(d), accessibilityDescription: nil) ?? NSImage())
        icon.symbolConfiguration = .init(pointSize: 24, weight: .regular)
        icon.contentTintColor = .secondaryLabelColor

        let name = NSTextField(labelWithString: d.name)
        name.font = .systemFont(ofSize: 14, weight: .semibold)
        name.lineBreakMode = .byTruncatingTail
        let connection = NSTextField(labelWithString: d.connection + (d.charging ? L.t(" · ⚡︎ şarj oluyor", " · ⚡︎ charging") : ""))
        connection.font = .systemFont(ofSize: 11)
        connection.textColor = .secondaryLabelColor

        let texts = NSStackView(views: [name, connection])
        if let estimate, !d.parts.isEmpty {
            let e = NSTextField(wrappingLabelWithString: "⏱ " + estimate)
            e.font = .systemFont(ofSize: 11)
            e.textColor = .secondaryLabelColor
            e.preferredMaxLayoutWidth = 220
            texts.addArrangedSubview(e)
        }
        texts.orientation = .vertical
        texts.alignment = .leading
        texts.spacing = 2

        let bars = NSStackView()
        bars.orientation = .vertical
        bars.alignment = .trailing
        bars.spacing = 4
        if d.parts.isEmpty {
            let none = NSTextField(wrappingLabelWithString: d.note ?? L.t("Pil bilgisi yok", "No battery info"))
            none.font = .systemFont(ofSize: 11)
            none.textColor = .tertiaryLabelColor
            none.alignment = .right
            none.preferredMaxLayoutWidth = 180
            bars.addArrangedSubview(none)
        } else {
            for p in d.parts { bars.addArrangedSubview(BatteryBar(label: p.label, percent: p.percent, charging: d.charging)) }
        }

        for v in [icon, texts, bars] as [NSView] { v.translatesAutoresizingMaskIntoConstraints = false; addSubview(v) }
        NSLayoutConstraint.activate([
            heightAnchor.constraint(greaterThanOrEqualToConstant: 60),
            icon.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 14),
            icon.centerYAnchor.constraint(equalTo: centerYAnchor),
            icon.widthAnchor.constraint(equalToConstant: 32),
            texts.leadingAnchor.constraint(equalTo: icon.trailingAnchor, constant: 12),
            texts.centerYAnchor.constraint(equalTo: centerYAnchor),
            texts.trailingAnchor.constraint(lessThanOrEqualTo: bars.leadingAnchor, constant: -12),
            bars.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -14),
            bars.topAnchor.constraint(greaterThanOrEqualTo: topAnchor, constant: 10),
            bars.centerYAnchor.constraint(equalTo: centerYAnchor),
            bottomAnchor.constraint(greaterThanOrEqualTo: bars.bottomAnchor, constant: 10),
        ])
        name.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
    }

    required init?(coder: NSCoder) { fatalError() }

    static func symbol(_ d: DeviceBatteryInfo) -> String {
        let n = d.name.lowercased()
        if n.contains("airpods max") { return "airpodsmax" }
        if n.contains("airpods pro") { return "airpodspro" }
        if n.contains("airpods") { return "airpods" }
        switch d.kind {
        case .headphones: return "headphones"
        case .mouse: return "computermouse"
        case .keyboard: return "keyboard"
        case .trackpad: return "rectangle.and.hand.point.up.left"
        case .gamepad: return "gamecontroller"
        case .other: return "dot.radiowaves.left.and.right"
        }
    }
}

/// "Sol ▮▮▮▮▯ 80%" — düşükse turuncu/kırmızı, şarjdaysa yeşil.
private final class BatteryBar: NSView {
    init(label: String, percent: Int, charging: Bool) {
        super.init(frame: .zero)
        let caption = NSTextField(labelWithString: label)
        caption.font = .systemFont(ofSize: 11)
        caption.textColor = .secondaryLabelColor
        let value = NSTextField(labelWithString: "%\(percent)")
        if !L.turkish { value.stringValue = "\(percent)%" }
        value.font = .monospacedDigitSystemFont(ofSize: 13, weight: .semibold)
        value.alignment = .right

        let track = NSView()
        track.wantsLayer = true
        track.layer?.cornerRadius = 3
        track.layer?.backgroundColor = NSColor.quaternaryLabelColor.cgColor
        let fill = NSView()
        fill.wantsLayer = true
        fill.layer?.cornerRadius = 3
        let color: NSColor = charging ? .systemGreen : percent <= 15 ? .systemRed : percent <= 30 ? .systemOrange : .systemGreen
        fill.layer?.backgroundColor = color.cgColor

        for v in [caption, track, fill, value] { v.translatesAutoresizingMaskIntoConstraints = false; addSubview(v) }
        track.addSubview(fill)
        NSLayoutConstraint.activate([
            caption.leadingAnchor.constraint(equalTo: leadingAnchor),
            caption.centerYAnchor.constraint(equalTo: centerYAnchor),
            caption.widthAnchor.constraint(equalToConstant: label.isEmpty ? 0 : 34),
            track.leadingAnchor.constraint(equalTo: caption.trailingAnchor, constant: label.isEmpty ? 0 : 4),
            track.centerYAnchor.constraint(equalTo: centerYAnchor),
            track.widthAnchor.constraint(equalToConstant: 90),
            track.heightAnchor.constraint(equalToConstant: 8),
            fill.leadingAnchor.constraint(equalTo: track.leadingAnchor),
            fill.topAnchor.constraint(equalTo: track.topAnchor),
            fill.bottomAnchor.constraint(equalTo: track.bottomAnchor),
            fill.widthAnchor.constraint(equalTo: track.widthAnchor, multiplier: max(0.03, CGFloat(percent) / 100)),
            value.leadingAnchor.constraint(equalTo: track.trailingAnchor, constant: 8),
            value.trailingAnchor.constraint(equalTo: trailingAnchor),
            value.widthAnchor.constraint(equalToConstant: 44),
            value.centerYAnchor.constraint(equalTo: centerYAnchor),
            heightAnchor.constraint(equalToConstant: 18),
        ])
    }

    required init?(coder: NSCoder) { fatalError() }
}
