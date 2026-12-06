import AppKit

/// "Program kaldır" penceresi: uygulamalar (son açılma, boyut), arama, sıralama, onaylı kaldırma.
final class UninstallWindow: NSWindowController, NSWindowDelegate, NSTableViewDataSource, NSTableViewDelegate, NSSearchFieldDelegate {
    var onWorking: ((Bool) -> Void)?
    /// Penguen konuşma balonu.
    var onSay: ((String) -> Void)?
    var onClose: (() -> Void)?

    private let sprites: Sprites
    private let search = NSSearchField()
    private let sortPopup = NSPopUpButton()
    private let table = NSTableView()
    private let scroll = NSScrollView()
    private let status = NSTextField(labelWithString: "")
    private let removeButton = NSButton()
    private let revealButton = NSButton()
    private let waitBanner = NSStackView()
    private let waitText = NSTextField(wrappingLabelWithString: "")

    private var all: [Uninstaller.AppEntry] = []
    private var shown: [Uninstaller.AppEntry] = []
    private var generation = 0
    private var busy = false
    private var waitTimer: Timer?

    private static let staleDays: TimeInterval = 60 * 86400

    init(sprites: Sprites) {
        self.sprites = sprites
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 600, height: 560),
                              styleMask: [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        window.title = L.t("Program kaldır", "Uninstall apps")
        window.titlebarAppearsTransparent = true
        window.minSize = NSSize(width: 480, height: 380)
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
        if all.isEmpty { load() }
    }

    // ───────────── Arayüz ─────────────

    private func build() {
        guard let content = window?.contentView else { return }

        let header = NSStackView()
        header.orientation = .horizontal
        header.spacing = 10
        let title = NSTextField(labelWithString: L.t("Program kaldır", "Uninstall apps"))
        title.font = .systemFont(ofSize: 20, weight: .semibold)
        header.addArrangedSubview(SpriteView(image: sprites.frame(.idle, 0), size: 40))
        header.addArrangedSubview(title)

        search.placeholderString = L.t("Uygulama ara", "Search apps")
        search.delegate = self
        sortPopup.addItems(withTitles: [L.t("Uzun süredir açılmayanlar önce", "Least recently used first"),
                                        L.t("En büyükler önce", "Largest first"),
                                        L.t("Ada göre", "By name")])
        sortPopup.target = self
        sortPopup.action = #selector(applyFilter)

        let column = NSTableColumn(identifier: .init("app"))
        column.resizingMask = .autoresizingMask
        table.addTableColumn(column)
        table.headerView = nil
        table.rowHeight = 46
        table.style = .inset
        table.dataSource = self
        table.delegate = self
        table.target = self
        table.doubleAction = #selector(confirmRemove)
        scroll.documentView = table
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false

        waitBanner.orientation = .horizontal
        waitBanner.spacing = 10
        waitBanner.wantsLayer = true
        waitBanner.layer?.cornerRadius = 8
        waitBanner.layer?.backgroundColor = NSColor.systemBlue.withAlphaComponent(0.12).cgColor
        waitBanner.edgeInsets = NSEdgeInsets(top: 8, left: 12, bottom: 8, right: 12)
        waitText.font = .systemFont(ofSize: 12)
        let stopWait = NSButton(title: L.t("Beklemeyi bırak", "Stop waiting"), target: self, action: #selector(stopWaiting))
        stopWait.bezelStyle = .rounded
        waitBanner.addArrangedSubview(waitText)
        waitBanner.addArrangedSubview(stopWait)
        waitText.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        waitBanner.isHidden = true

        status.font = .systemFont(ofSize: 11)
        status.textColor = .secondaryLabelColor
        status.lineBreakMode = .byTruncatingTail
        removeButton.title = L.t("Kaldır…", "Uninstall…")
        removeButton.bezelStyle = .rounded
        removeButton.target = self
        removeButton.action = #selector(confirmRemove)
        revealButton.title = L.t("Finder'da göster", "Show in Finder")
        revealButton.bezelStyle = .rounded
        revealButton.target = self
        revealButton.action = #selector(reveal)

        for v in [header, search, sortPopup, scroll, waitBanner, status, removeButton, revealButton] as [NSView] {
            v.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(v)
        }
        let m: CGFloat = 20
        NSLayoutConstraint.activate([
            header.topAnchor.constraint(equalTo: content.topAnchor, constant: 34),
            header.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            search.topAnchor.constraint(equalTo: header.bottomAnchor, constant: 12),
            search.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            search.trailingAnchor.constraint(equalTo: sortPopup.leadingAnchor, constant: -8),
            sortPopup.centerYAnchor.constraint(equalTo: search.centerYAnchor),
            sortPopup.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            scroll.topAnchor.constraint(equalTo: search.bottomAnchor, constant: 10),
            scroll.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m - 8),
            scroll.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -(m - 8)),
            scroll.bottomAnchor.constraint(equalTo: waitBanner.topAnchor, constant: -8),
            waitBanner.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            waitBanner.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            waitBanner.bottomAnchor.constraint(equalTo: removeButton.topAnchor, constant: -10),
            removeButton.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            removeButton.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -16),
            revealButton.trailingAnchor.constraint(equalTo: removeButton.leadingAnchor, constant: -8),
            revealButton.centerYAnchor.constraint(equalTo: removeButton.centerYAnchor),
            status.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            status.centerYAnchor.constraint(equalTo: removeButton.centerYAnchor),
            status.trailingAnchor.constraint(lessThanOrEqualTo: revealButton.leadingAnchor, constant: -10),
        ])
        updateButtons()
    }

    // ───────────── Yükleme ─────────────

    private func load() {
        generation += 1
        let gen = generation
        status.stringValue = L.t("Uygulamalara bakıyorum…", "Looking at apps…")
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let list = Uninstaller.list()
            DispatchQueue.main.async {
                guard let self, gen == self.generation else { return }
                self.all = list
                self.applyFilter()
                self.status.stringValue = L.t("\(list.count) uygulama", "\(list.count) apps")
                self.measureSizes(gen)
            }
        }
    }

    /// Boyutlar arka planda tek tek hesaplanır (pencere açıkken; kapanınca durur).
    private func measureSizes(_ gen: Int) {
        let paths = all.map(\.path)
        DispatchQueue.global(qos: .utility).async { [weak self] in
            for p in paths {
                let stop = { self == nil || self?.generation != gen }
                if stop() { return }
                let size = Uninstaller.size(of: p, cancelled: stop)
                DispatchQueue.main.async {
                    guard let self, gen == self.generation, let i = self.all.firstIndex(where: { $0.path == p }) else { return }
                    self.all[i].size = size
                    if let j = self.shown.firstIndex(where: { $0.path == p }) {
                        self.shown[j].size = size
                        self.table.reloadData(forRowIndexes: [j], columnIndexes: [0])
                    }
                }
            }
        }
    }

    @objc private func applyFilter() {
        let selected = selectedEntry?.path
        let q = search.stringValue.trimmingCharacters(in: .whitespaces)
        var list = q.isEmpty ? all : all.filter {
            $0.name.localizedStandardContains(q) || $0.bundleId.localizedStandardContains(q)
        }
        switch sortPopup.indexOfSelectedItem {
        case 0: list.sort { ($0.lastUsed ?? .distantPast) < ($1.lastUsed ?? .distantPast) }
        case 1: list.sort { ($0.size ?? -1) > ($1.size ?? -1) }
        default: break   // ada göre (liste zaten öyle)
        }
        shown = list
        table.reloadData()
        if let selected, let i = shown.firstIndex(where: { $0.path == selected }) {
            table.selectRowIndexes([i], byExtendingSelection: false)
        }
        updateButtons()
    }

    func controlTextDidChange(_ obj: Notification) { applyFilter() }

    private var selectedEntry: Uninstaller.AppEntry? {
        let r = table.selectedRow
        return r >= 0 && r < shown.count ? shown[r] : nil
    }

    private func updateButtons() {
        let has = selectedEntry != nil
        removeButton.isEnabled = has && !busy && waitTimer == nil
        revealButton.isEnabled = has
    }

    // ───────────── Tablo ─────────────

    func numberOfRows(in tableView: NSTableView) -> Int { shown.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let cell = tableView.makeView(withIdentifier: AppCell.id, owner: nil) as? AppCell ?? AppCell()
        cell.set(shown[row])
        return cell
    }

    func tableViewSelectionDidChange(_ notification: Notification) { updateButtons() }

    // ───────────── Kaldırma ─────────────

    @objc private func reveal() {
        guard let e = selectedEntry else { return }
        NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: e.path)])
    }

    @objc private func confirmRemove() {
        guard let e = selectedEntry, !busy, waitTimer == nil, let window else { return }
        let alert = NSAlert()
        alert.messageText = L.t("\(e.name) kaldırılsın mı?", "Uninstall \(e.name)?")
        var lines = [L.t("Uygulama ve ona ait ayar, önbellek ve veri dosyaları Çöp Sepeti'ne taşınır (Çöp'ten geri alınabilir). Senin projelerine ve belgelerine dokunmam.",
                         "The app and its settings, caches and data go to the Trash (you can restore them from there). Your projects and documents aren't touched.")]
        if !Uninstaller.runningInstances(e.path).isEmpty {
            lines.append(L.t("⚠︎ Şu an açık: önce kapanmasını isteyeceğim.", "⚠︎ It's running: I'll ask it to quit first."))
        }
        if e.appStore || !SafetyGuard.isOwnedByUser(e.path) {
            lines.append(L.t("Bu uygulama için macOS şifreni isteyebilir.", "macOS may ask for your password for this app."))
        }
        if e.uninstaller != nil {
            lines.append(L.t("Bu uygulamanın kendi kaldırıcısı var; sürücü/arka plan parçaları kurduysa onu kullanmak daha temizdir.",
                             "This app has its own uninstaller; if it installed drivers or background parts, that's cleaner."))
        }
        alert.informativeText = lines.joined(separator: "\n\n")
        alert.icon = NSWorkspace.shared.icon(forFile: e.path)
        alert.addButton(withTitle: L.t("Kaldır", "Uninstall"))
        let cancel = alert.addButton(withTitle: L.t("Vazgeç", "Cancel"))
        cancel.keyEquivalent = "\u{1b}"
        if e.uninstaller != nil { alert.addButton(withTitle: L.t("Kendi kaldırıcısını aç", "Open its uninstaller")) }
        alert.beginSheetModal(for: window) { [weak self] resp in
            switch resp {
            case .alertFirstButtonReturn: self?.remove(e)
            case .alertThirdButtonReturn: self?.runOwnUninstaller(e)
            default: break
            }
        }
    }

    private func remove(_ e: Uninstaller.AppEntry) {
        setBusy(true, L.t("\(e.name) kaldırılıyor…", "Uninstalling \(e.name)…"))
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard Uninstaller.quit(e.path) else {
                DispatchQueue.main.async {
                    self?.setBusy(false, "")
                    self?.inform(L.t("\(e.name) kapanmadı", "\(e.name) didn't quit"),
                                 L.t("Kaydedilmemiş bir işi olabilir. Uygulamayı kendin kapatıp tekrar dene.",
                                     "It may have unsaved work. Quit it yourself and try again."))
                }
                return
            }
            let outcome = Uninstaller.moveToTrash(e)
            DispatchQueue.main.async {
                guard let self else { return }
                self.setBusy(false, "")
                switch outcome {
                case .trashed: self.finished(e)
                case .cancelled: self.status.stringValue = L.t("Vazgeçildi.", "Cancelled.")
                case .failed(let why):
                    self.inform(L.t("\(e.name) kaldırılamadı", "Couldn't uninstall \(e.name)"), why)
                }
            }
        }
    }

    /// Uygulama Çöp'te: şimdi ona ait artıklar da (aynı onayla) Çöp'e.
    private func finished(_ e: Uninstaller.AppEntry) {
        all.removeAll { $0.path == e.path }
        applyFilter()
        setBusy(true, L.t("\(e.name) Çöp Sepeti'nde. Geride bıraktıklarını topluyorum…",
                          "\(e.name) is in the Trash. Collecting what it left behind…"))
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let r = Uninstaller.cleanLeftovers(e.removed)
            DispatchQueue.main.async {
                guard let self else { return }
                var text = r.trashed > 0
                    ? L.t("✅ \(e.name) ve \(r.trashed) artığı (\(Fmt.size(r.freed))) Çöp Sepeti'ne taşındı.",
                          "✅ \(e.name) and \(r.trashed) leftovers (\(Fmt.size(r.freed))) moved to the Trash.")
                    : L.t("✅ \(e.name) Çöp Sepeti'ne taşındı; geride bir şey bırakmamış.",
                          "✅ \(e.name) moved to the Trash; it left nothing behind.")
                if r.locked > 0 {
                    text += L.t(" \(r.locked) öğe için Tam Disk Erişimi gerekiyor.", " \(r.locked) items need Full Disk Access.")
                }
                if r.skipped > 0 {
                    text += L.t(" \(r.skipped) öğe güvenlik için atlandı (log'da).", " \(r.skipped) items skipped for safety (see log).")
                }
                self.setBusy(false, text)
                self.onSay?(r.freed > 0
                    ? L.t("👋 \(e.name) gitti, artıkları da (\(Fmt.size(r.freed))).", "👋 \(e.name) is gone, leftovers too (\(Fmt.size(r.freed))).")
                    : L.t("👋 \(e.name) gitti.", "👋 \(e.name) is gone."))
            }
        }
    }

    /// Üreticinin kaldırıcısı açılır; uygulama paketi yerinden kalkana kadar 2 sn'de bir bakılır (en fazla 20 dk).
    private func runOwnUninstaller(_ e: Uninstaller.AppEntry) {
        guard let u = e.uninstaller, Uninstaller.validate(u) == nil else { return }
        NSWorkspace.shared.openApplication(at: URL(fileURLWithPath: u), configuration: .init())
        waitText.stringValue = L.t("\(e.name) kaldırıcısı açık. Bitince artıklarını tarayacağım.",
                                   "\(e.name)'s uninstaller is open. I'll scan its leftovers when it's done.")
        waitBanner.isHidden = false
        onWorking?(true)
        let started = Date()
        waitTimer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in
            guard let self else { return }
            if !FileManager.default.fileExists(atPath: e.path) {
                stopWaiting()
                finished(e)
            } else if Date().timeIntervalSince(started) > 20 * 60 {
                stopWaiting()
            }
        }
        updateButtons()
    }

    @objc private func stopWaiting() {
        waitTimer?.invalidate()
        waitTimer = nil
        waitBanner.isHidden = true
        onWorking?(false)
        updateButtons()
    }

    private func setBusy(_ b: Bool, _ text: String) {
        busy = b
        onWorking?(b)
        status.stringValue = text
        updateButtons()
    }

    private func inform(_ title: String, _ text: String) {
        guard let window else { return }
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        a.beginSheetModal(for: window)
    }

    func windowWillClose(_ notification: Notification) {
        generation += 1
        if waitTimer != nil { stopWaiting() }
        onWorking?(false)
        onClose?()
    }
}

/// Satır: simge · ad + sürüm / son açılma · boyut · App Store.
private final class AppCell: NSTableCellView {
    static let id = NSUserInterfaceItemIdentifier("AppCell")
    private let icon = NSImageView()
    private let name = NSTextField(labelWithString: "")
    private let detail = NSTextField(labelWithString: "")
    private let sizeLabel = NSTextField(labelWithString: "")

    init() {
        super.init(frame: .zero)
        identifier = AppCell.id
        name.font = .systemFont(ofSize: 13, weight: .semibold)
        name.lineBreakMode = .byTruncatingTail
        detail.font = .systemFont(ofSize: 11)
        detail.lineBreakMode = .byTruncatingTail
        sizeLabel.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        sizeLabel.textColor = .secondaryLabelColor
        sizeLabel.alignment = .right
        for v in [icon, name, detail, sizeLabel] as [NSView] { v.translatesAutoresizingMaskIntoConstraints = false; addSubview(v) }
        NSLayoutConstraint.activate([
            icon.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 4),
            icon.centerYAnchor.constraint(equalTo: centerYAnchor),
            icon.widthAnchor.constraint(equalToConstant: 32),
            icon.heightAnchor.constraint(equalToConstant: 32),
            name.leadingAnchor.constraint(equalTo: icon.trailingAnchor, constant: 10),
            name.bottomAnchor.constraint(equalTo: centerYAnchor, constant: 1),
            name.trailingAnchor.constraint(lessThanOrEqualTo: sizeLabel.leadingAnchor, constant: -8),
            detail.leadingAnchor.constraint(equalTo: name.leadingAnchor),
            detail.topAnchor.constraint(equalTo: centerYAnchor, constant: 2),
            detail.trailingAnchor.constraint(lessThanOrEqualTo: sizeLabel.leadingAnchor, constant: -8),
            sizeLabel.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -6),
            sizeLabel.centerYAnchor.constraint(equalTo: centerYAnchor),
            sizeLabel.widthAnchor.constraint(equalToConstant: 80),
        ])
    }

    required init?(coder: NSCoder) { fatalError() }

    func set(_ e: Uninstaller.AppEntry) {
        icon.image = NSWorkspace.shared.icon(forFile: e.path)
        name.stringValue = e.name + (e.version.isEmpty ? "" : "  \(e.version)")
        var parts: [String] = []
        let stale: Bool
        if let used = e.lastUsed {
            parts.append(L.t("Son açılış: \(Fmt.age(used))", "Last opened: \(Fmt.age(used))"))
            stale = Date().timeIntervalSince(used) > 60 * 86400
        } else {
            parts.append(L.t("Hiç açılmamış ya da bilinmiyor", "Never opened or unknown"))
            stale = true
        }
        if e.appStore { parts.append("App Store") }
        detail.stringValue = parts.joined(separator: " · ")
        detail.textColor = stale ? .systemOrange : .secondaryLabelColor
        sizeLabel.stringValue = e.size.map { Fmt.size($0) } ?? "…"
    }
}
