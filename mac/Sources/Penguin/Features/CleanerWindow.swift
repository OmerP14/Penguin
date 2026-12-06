import AppKit

/// "Temizlik" penceresi: kaldırılmış uygulamaların artıklarını ve gereksiz önbellekleri gösterir.
/// Sen onaylamadan hiçbir şey silinmez; onaydan sonra her yol Cleaner'da baştan doğrulanır.
/// Liste: grup → kalem → kalemin yolları. Grup ve kalemlerde onay kutusu; çift tık → Finder'da göster.
final class CleanerWindow: NSWindowController, NSWindowDelegate, NSOutlineViewDataSource, NSOutlineViewDelegate {
    private let sprites: Sprites
    var onWorking: ((Bool) -> Void)?
    var onClose: (() -> Void)?

    private final class GroupNode {
        let group: CleanItem.Group
        var items: [CleanItem]
        init(_ g: CleanItem.Group, _ items: [CleanItem]) { group = g; self.items = items }
    }
    private final class PathNode {
        let path: String
        init(_ p: String) { path = p }
    }

    private var groups: [GroupNode] = []
    private var pathNodes: [ObjectIdentifier: [PathNode]] = [:]
    private var scanning = false
    private var generation = 0

    private let outline = NSOutlineView()
    private let scroll = NSScrollView()
    private let summary = NSTextField(labelWithString: "")
    private let note = NSTextField(labelWithString: "")
    private let rescanButton = NSButton()
    private let cleanButton = NSButton()
    private let busyView = NSStackView()
    private let busyPenguin: SpriteView
    private let busyTitle = NSTextField(labelWithString: "")
    private var busyTimer: Timer?
    private let banner = NSStackView()
    private var scrollTopToHeader: NSLayoutConstraint!
    private var scrollTopToBanner: NSLayoutConstraint!

    static let fullDiskSettingsURL = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_AllFiles")!

    init(sprites: Sprites) {
        self.sprites = sprites
        busyPenguin = SpriteView(image: sprites.frame(.walk, 0), size: 96)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 760, height: 580),
                              styleMask: [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        window.title = L.t("Temizlik", "Cleanup")
        window.titlebarAppearsTransparent = true
        window.minSize = NSSize(width: 560, height: 400)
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
        if groups.isEmpty && !scanning { startScan() }
    }

    // ───────────── Arayüz ─────────────

    private func build() {
        guard let content = window?.contentView else { return }

        let header = NSStackView()
        header.orientation = .horizontal
        header.spacing = 10
        header.alignment = .centerY
        let logo = SpriteView(image: sprites.frame(.idle, 0), size: 40)
        let titles = NSStackView()
        titles.orientation = .vertical
        titles.alignment = .leading
        titles.spacing = 2
        let title = NSTextField(labelWithString: L.t("Temizlik", "Cleanup"))
        title.font = .systemFont(ofSize: 20, weight: .semibold)
        let sub = NSTextField(labelWithString: L.t("Kaldırılmış uygulamaların artıkları ve gereksiz önbellekler. Sen onaylamadan hiçbir şey silinmez.",
                                                   "Leftovers of removed apps and unneeded caches. Nothing is deleted without your approval."))
        sub.textColor = .secondaryLabelColor
        sub.font = .systemFont(ofSize: 12)
        sub.lineBreakMode = .byTruncatingTail
        sub.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        titles.addArrangedSubview(title)
        titles.addArrangedSubview(sub)
        header.addArrangedSubview(logo)
        header.addArrangedSubview(titles)

        let column = NSTableColumn(identifier: .init("item"))
        outline.addTableColumn(column)
        outline.outlineTableColumn = column
        outline.headerView = nil
        outline.style = .inset
        outline.usesAutomaticRowHeights = true
        outline.dataSource = self
        outline.delegate = self
        outline.target = self
        outline.doubleAction = #selector(revealClicked)
        outline.menu = rowMenu()
        outline.indentationPerLevel = 14
        scroll.documentView = outline
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false

        busyView.orientation = .vertical
        busyView.alignment = .centerX
        busyView.spacing = 8
        busyTitle.font = .systemFont(ofSize: 15, weight: .semibold)
        let busyDetail = NSTextField(labelWithString: L.t("Yüklü uygulamalara ve ~/Library klasörüne bakıyorum…",
                                                          "Checking installed apps and your ~/Library folder…"))
        busyDetail.textColor = .secondaryLabelColor
        busyView.addArrangedSubview(busyPenguin)
        busyView.addArrangedSubview(busyTitle)
        busyView.addArrangedSubview(busyDetail)

        summary.font = .systemFont(ofSize: 13, weight: .semibold)
        note.font = .systemFont(ofSize: 11)
        note.textColor = .secondaryLabelColor

        rescanButton.title = L.t("Yeniden tara", "Scan again")
        rescanButton.bezelStyle = .rounded
        rescanButton.target = self
        rescanButton.action = #selector(rescan)
        cleanButton.title = L.t("Temizle", "Clean")
        cleanButton.bezelStyle = .rounded
        cleanButton.keyEquivalent = ""
        cleanButton.isEnabled = false
        cleanButton.target = self
        cleanButton.action = #selector(cleanSelected)

        // Tam Disk Erişimi uyarısı (sadece gerektiğinde görünür)
        banner.orientation = .horizontal
        banner.spacing = 10
        banner.alignment = .centerY
        banner.edgeInsets = NSEdgeInsets(top: 8, left: 12, bottom: 8, right: 12)
        banner.wantsLayer = true
        banner.layer?.cornerRadius = 8
        banner.layer?.backgroundColor = NSColor.systemOrange.withAlphaComponent(0.15).cgColor
        let lock = NSImageView(image: NSImage(systemSymbolName: "lock.fill", accessibilityDescription: nil)!)
        lock.contentTintColor = .systemOrange
        let bannerText = NSTextField(wrappingLabelWithString: L.t(
            "🔒 işaretli kalemleri macOS korur. Silebilmem için Sistem Ayarları › Gizlilik ve Güvenlik › Tam Disk Erişimi'nde Penguin'i aç, sonra Yeniden tara'ya bas.",
            "macOS protects the 🔒 items. To remove them, turn on Penguin in System Settings › Privacy & Security › Full Disk Access, then press Scan again."))
        bannerText.font = .systemFont(ofSize: 12)
        bannerText.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        let bannerButton = NSButton(title: L.t("Ayarları aç", "Open Settings"), target: self, action: #selector(openFullDiskSettings))
        bannerButton.bezelStyle = .rounded
        banner.addArrangedSubview(lock)
        banner.addArrangedSubview(bannerText)
        banner.addArrangedSubview(bannerButton)
        banner.isHidden = true

        for v in [header, banner, scroll, busyView, summary, note, rescanButton, cleanButton] as [NSView] {
            v.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(v)
        }
        let m: CGFloat = 20
        NSLayoutConstraint.activate([
            header.topAnchor.constraint(equalTo: content.topAnchor, constant: 34),
            header.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            header.trailingAnchor.constraint(lessThanOrEqualTo: content.trailingAnchor, constant: -m),

            banner.topAnchor.constraint(equalTo: header.bottomAnchor, constant: 10),
            banner.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            banner.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            scroll.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 8),
            scroll.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -8),
            scroll.bottomAnchor.constraint(equalTo: cleanButton.topAnchor, constant: -12),

            busyView.centerXAnchor.constraint(equalTo: scroll.centerXAnchor),
            busyView.centerYAnchor.constraint(equalTo: scroll.centerYAnchor),

            cleanButton.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            cleanButton.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -16),
            rescanButton.trailingAnchor.constraint(equalTo: cleanButton.leadingAnchor, constant: -8),
            rescanButton.centerYAnchor.constraint(equalTo: cleanButton.centerYAnchor),

            summary.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            summary.bottomAnchor.constraint(equalTo: cleanButton.centerYAnchor, constant: -1),
            note.leadingAnchor.constraint(equalTo: summary.leadingAnchor),
            note.topAnchor.constraint(equalTo: summary.bottomAnchor, constant: 1),
            note.trailingAnchor.constraint(lessThanOrEqualTo: rescanButton.leadingAnchor, constant: -12),
            summary.trailingAnchor.constraint(lessThanOrEqualTo: rescanButton.leadingAnchor, constant: -12),
        ])
        scrollTopToHeader = scroll.topAnchor.constraint(equalTo: header.bottomAnchor, constant: 12)
        scrollTopToBanner = scroll.topAnchor.constraint(equalTo: banner.bottomAnchor, constant: 8)
        scrollTopToHeader.isActive = true
    }

    private func setBanner(_ visible: Bool) {
        banner.isHidden = !visible
        scrollTopToHeader.isActive = !visible
        scrollTopToBanner.isActive = visible
    }

    @objc private func openFullDiskSettings() {
        NSWorkspace.shared.open(CleanerWindow.fullDiskSettingsURL)
    }

    private func rowMenu() -> NSMenu {
        let menu = NSMenu()
        menu.addItem(withTitle: L.t("Finder'da göster", "Show in Finder"), action: #selector(revealClicked), keyEquivalent: "").target = self
        menu.addItem(withTitle: L.t("Yolu kopyala", "Copy path"), action: #selector(copyClickedPath), keyEquivalent: "").target = self
        return menu
    }

    // ───────────── Tarama ─────────────

    @objc private func rescan() { startScan() }

    /// Program kaldırdıktan sonra: o uygulamanın artıklarını öne çıkararak yeniden tara.
    func showAfterUninstall(_ removed: LeftoverScanner.RemovedApp) {
        justRemoved = removed
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
        startScan()   // süren tarama varsa nesil numarası onu geçersiz kılar
    }

    private var justRemoved: LeftoverScanner.RemovedApp?

    private func startScan() {
        generation += 1
        let gen = generation
        let removed = justRemoved
        scanning = true
        groups = []
        outline.reloadData()
        scroll.isHidden = true
        busyView.isHidden = false
        busyTitle.stringValue = L.t("Tarıyorum…", "Scanning…")
        summary.stringValue = ""
        rescanButton.isEnabled = false
        cleanButton.isEnabled = false
        onWorking?(true)

        // Penguen paytaklasın (sadece tarama sürerken).
        var frame = 0
        busyTimer = Timer.scheduledTimer(withTimeInterval: 0.125, repeats: true) { [weak self] _ in
            guard let self else { return }
            frame = (frame + 1) % Sprites.frameCount(.walk)
            busyPenguin.image = sprites.frame(.walk, frame)
        }

        let started = Date()
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let items = LeftoverScanner.scan(justRemoved: removed) { self == nil || self?.generation != gen }
            DispatchQueue.main.async {
                guard let self, gen == self.generation else { return }
                self.finishScan(items, ms: Int(Date().timeIntervalSince(started) * 1000))
            }
        }
    }

    private func finishScan(_ items: [CleanItem], ms: Int) {
        scanning = false
        busyTimer?.invalidate()
        busyTimer = nil
        onWorking?(false)
        rescanButton.isEnabled = true

        groups = CleanItem.Group.allCases.compactMap { g in
            let list = items.filter { $0.group == g }
            return list.isEmpty ? nil : GroupNode(g, list)
        }
        pathNodes = [:]
        for g in groups { for item in g.items { pathNodes[ObjectIdentifier(item)] = item.paths.map(PathNode.init) } }

        busyView.isHidden = !groups.isEmpty
        scroll.isHidden = groups.isEmpty
        if groups.isEmpty {
            busyPenguin.image = sprites.frame(.happy, 0)
            busyTitle.stringValue = L.t("Tertemiz! Temizlenecek bir şey bulamadım.", "Spotless! Nothing to clean.")
        }
        setBanner(items.contains { $0.locked })
        outline.reloadData()
        // Gruplar kapalı gelir; isteyen açar (başlıkta toplam boyut ve onay kutusu görünür).
        updateSummary()
        if note.stringValue.isEmpty || !lastResultShown {
            note.stringValue = L.t("Tarama \(ms) ms sürdü. Program artıkları Çöp'e gider, geri alabilirsin.",
                                   "Scan took \(ms) ms. App leftovers go to the Trash, you can undo.")
        }
        lastResultShown = false
    }

    private func updateSummary() {
        let selected = groups.flatMap { $0.items }.filter { $0.checked }
        let total = selected.reduce(Int64(0)) { $0 + $1.size }
        summary.stringValue = selected.isEmpty
            ? L.t("Hiçbir şey seçilmedi.", "Nothing selected.")
            : L.t("\(selected.count) kalem seçili — \(Fmt.size(total)) yer açılacak",
                  "\(selected.count) items selected — \(Fmt.size(total)) will be freed")
        cleanButton.isEnabled = !selected.isEmpty && !scanning
    }

    // ───────────── Temizlik ─────────────

    private var lastResultShown = false

    @objc private func cleanSelected() {
        let selected = groups.flatMap { $0.items }.filter { $0.checked }
        guard !selected.isEmpty, let window else { return }
        let toTrash = selected.filter { $0.kind == .trash }
        let toDelete = selected.filter { $0.kind == .contents }
        let trashSize = toTrash.reduce(Int64(0)) { $0 + $1.size }
        let deleteSize = toDelete.reduce(Int64(0)) { $0 + $1.size }

        var lines: [String] = []
        if !toTrash.isEmpty {
            lines.append(L.t("🗑  Çöp Kutusu'na gidecek (geri alınabilir): \(toTrash.count) kalem, \(Fmt.size(trashSize))",
                             "🗑  To the Trash (can be undone): \(toTrash.count) items, \(Fmt.size(trashSize))"))
            lines += toTrash.prefix(8).map { "      • " + $0.title }
            if toTrash.count > 8 { lines.append(L.t("      … ve \(toTrash.count - 8) tane daha", "      … and \(toTrash.count - 8) more")) }
        }
        if !toDelete.isEmpty {
            if !lines.isEmpty { lines.append("") }
            lines.append(L.t("⚠️  İçi KALICI silinecek (geri alınamaz, uygulamalar yeniden oluşturur): \(toDelete.count) kalem, \(Fmt.size(deleteSize))",
                             "⚠️  Contents deleted PERMANENTLY (cannot undo, apps recreate them): \(toDelete.count) items, \(Fmt.size(deleteSize))"))
            lines += toDelete.prefix(8).map { "      • " + $0.title }
            if toDelete.count > 8 { lines.append(L.t("      … ve \(toDelete.count - 8) tane daha", "      … and \(toDelete.count - 8) more")) }
        }

        let alert = NSAlert()
        alert.messageText = L.t("Temizleyeyim mi?", "Shall I clean up?")
        alert.informativeText = lines.joined(separator: "\n")
        alert.alertStyle = toDelete.isEmpty ? .informational : .warning
        // Varsayılan düğme Vazgeç (Enter'a basınca hiçbir şey silinmez).
        let cancel = alert.addButton(withTitle: L.t("Vazgeç", "Cancel"))
        let ok = alert.addButton(withTitle: L.t("Temizle", "Clean"))
        cancel.keyEquivalent = "\r"
        ok.keyEquivalent = ""
        ok.hasDestructiveAction = true
        alert.beginSheetModal(for: window) { [weak self] response in
            guard response == .alertSecondButtonReturn else { return }
            self?.runClean(selected)
        }
    }

    private func runClean(_ items: [CleanItem]) {
        scanning = true
        cleanButton.isEnabled = false
        rescanButton.isEnabled = false
        summary.stringValue = L.t("Temizliyorum…", "Cleaning…")
        onWorking?(true)
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let result = Cleaner.clean(items)
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                onWorking?(false)
                var text = L.t("✅ \(Fmt.size(result.freed)) yer açıldı: \(result.trashed) öğe Çöp'e gitti, \(result.deleted) öğe silindi.",
                               "✅ Freed \(Fmt.size(result.freed)): \(result.trashed) items to Trash, \(result.deleted) deleted.")
                if !result.skipped.isEmpty {
                    text += L.t(" \(result.skipped.count) öğe atlandı (log.txt'de).", " \(result.skipped.count) skipped (see log.txt).")
                }
                note.stringValue = text
                lastResultShown = true
                if !result.skipped.isEmpty { showSkipped(result) }
                startScan()
            }
        }
    }

    /// Atlananları sebebe göre toplu gösterir; izin sorunu varsa ayarlara götürür.
    private func showSkipped(_ result: Cleaner.Result) {
        guard let window else { return }
        let denied = result.permissionDenied
        let others = result.skipped.filter { $0.reason != L.t("macOS izin vermedi", "macOS denied permission") }
        var lines: [String] = []
        if denied > 0 {
            lines.append(L.t("🔒 \(denied) öğeye macOS izin vermedi. Bunlar başka uygulamaların korunan verileri; silebilmem için Penguin'e Tam Disk Erişimi vermen gerekiyor.",
                             "🔒 macOS denied access to \(denied) items. They are other apps' protected data; I need Full Disk Access to remove them."))
        }
        if !others.isEmpty {
            if !lines.isEmpty { lines.append("") }
            lines.append(L.t("Güvenlik için atladıklarım:", "Skipped for safety:"))
            lines += others.prefix(6).map { "• " + ($0.path as NSString).lastPathComponent + " — " + $0.reason }
            if others.count > 6 { lines.append(L.t("… ve \(others.count - 6) tane daha (log.txt'de)", "… and \(others.count - 6) more (in log.txt)")) }
        }
        let alert = NSAlert()
        alert.messageText = L.t("Bazı öğeleri atladım", "I skipped some items")
        alert.informativeText = lines.joined(separator: "\n")
        alert.addButton(withTitle: L.t("Tamam", "OK"))
        if denied > 0 { alert.addButton(withTitle: L.t("Ayarları aç", "Open Settings")) }
        alert.beginSheetModal(for: window) { response in
            if response == .alertSecondButtonReturn { NSWorkspace.shared.open(CleanerWindow.fullDiskSettingsURL) }
        }
    }

    // ───────────── Onay kutuları ─────────────

    @objc private func toggleItem(_ sender: NSButton) {
        guard let item = outline.item(atRow: outline.row(for: sender)) as? CleanItem else { return }
        item.checked = sender.state == .on
        if let g = groups.first(where: { $0.items.contains { $0 === item } }) { outline.reloadItem(g) }
        updateSummary()
    }

    @objc private func toggleGroup(_ sender: NSButton) {
        guard let g = outline.item(atRow: outline.row(for: sender)) as? GroupNode else { return }
        let usable = g.items.filter { !$0.locked }       // kilitli kalemler seçilemez
        let on = !usable.allSatisfy { $0.checked }       // karışık/kapalı → hepsini aç; hepsi açık → kapat
        usable.forEach { $0.checked = on }
        outline.reloadItem(g, reloadChildren: true)
        updateSummary()
    }

    // ───────────── Eylemler ─────────────

    private func clickedPath() -> String? {
        let row = outline.clickedRow >= 0 ? outline.clickedRow : outline.selectedRow
        switch outline.item(atRow: row) {
        case let item as CleanItem: return item.paths.first
        case let node as PathNode: return node.path
        default: return nil
        }
    }

    @objc private func revealClicked() {
        let row = outline.clickedRow >= 0 ? outline.clickedRow : outline.selectedRow
        if let g = outline.item(atRow: row) as? GroupNode {
            outline.isItemExpanded(g) ? outline.collapseItem(g) : outline.expandItem(g)
            return
        }
        guard let path = clickedPath() else { return }
        NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: path)])
    }

    @objc private func copyClickedPath() {
        guard let path = clickedPath() else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(path, forType: .string)
    }

    // ───────────── Liste veri kaynağı ─────────────

    func outlineView(_ outlineView: NSOutlineView, numberOfChildrenOfItem item: Any?) -> Int {
        switch item {
        case nil: return groups.count
        case let g as GroupNode: return g.items.count
        case let i as CleanItem: return i.paths.count > 1 ? i.paths.count : 0
        default: return 0
        }
    }

    func outlineView(_ outlineView: NSOutlineView, child index: Int, ofItem item: Any?) -> Any {
        switch item {
        case nil: return groups[index]
        case let g as GroupNode: return g.items[index]
        case let i as CleanItem: return pathNodes[ObjectIdentifier(i)]![index]
        default: fatalError()
        }
    }

    func outlineView(_ outlineView: NSOutlineView, isItemExpandable item: Any) -> Bool {
        if item is GroupNode { return true }
        if let i = item as? CleanItem { return i.paths.count > 1 }
        return false
    }

    func outlineView(_ outlineView: NSOutlineView, viewFor tableColumn: NSTableColumn?, item: Any) -> NSView? {
        switch item {
        case let g as GroupNode:
            let cell = (outlineView.makeView(withIdentifier: GroupCell.id, owner: nil) as? GroupCell) ?? GroupCell()
            cell.show(g.group, items: g.items, target: self, action: #selector(toggleGroup(_:)))
            return cell
        case let i as CleanItem:
            let cell = (outlineView.makeView(withIdentifier: ItemCell.id, owner: nil) as? ItemCell) ?? ItemCell()
            cell.show(i, target: self, action: #selector(toggleItem(_:)))
            return cell
        case let p as PathNode:
            let cell = (outlineView.makeView(withIdentifier: PathCell.id, owner: nil) as? PathCell) ?? PathCell()
            cell.show(p.path)
            return cell
        default:
            return nil
        }
    }

    // ───────────── Kapanış ─────────────

    func windowWillClose(_ notification: Notification) {
        generation += 1          // süren tarama sonucu atılır
        busyTimer?.invalidate()
        onWorking?(false)
        onClose?()
    }
}

// ───────────── Biçimlendirme ─────────────

enum Fmt {
    static func size(_ bytes: Int64) -> String {
        bytes == 0 ? "—" : ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
    }

    /// "bugün", "3 gün önce", "5 ay önce"
    static func age(_ date: Date?) -> String {
        guard let date else { return "" }
        let days = Int(Date().timeIntervalSince(date) / 86400)
        switch days {
        case ..<1: return L.t("bugün", "today")
        case 1: return L.t("dün", "yesterday")
        case ..<31: return L.t("\(days) gün önce", "\(days) days ago")
        case ..<365: return L.t("\(days / 30) ay önce", "\(days / 30) months ago")
        default: return L.t("\(days / 365) yıl önce", "\(days / 365) years ago")
        }
    }
}

// ───────────── Satırlar ─────────────

private final class GroupCell: NSTableCellView {
    static let id = NSUserInterfaceItemIdentifier("GroupCell")
    private let check = NSButton(checkboxWithTitle: "", target: nil, action: nil)
    private let title = NSTextField(labelWithString: "")
    private let info = NSTextField(labelWithString: "")
    private let size = NSTextField(labelWithString: "")

    init() {
        super.init(frame: .zero)
        identifier = GroupCell.id
        check.allowsMixedState = true
        title.font = .systemFont(ofSize: 13, weight: .semibold)
        info.font = .systemFont(ofSize: 11)
        info.textColor = .secondaryLabelColor
        info.lineBreakMode = .byTruncatingTail
        info.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        size.font = .monospacedDigitSystemFont(ofSize: 12, weight: .semibold)
        for v in [check, title, info, size] as [NSView] { v.translatesAutoresizingMaskIntoConstraints = false; addSubview(v) }
        NSLayoutConstraint.activate([
            heightAnchor.constraint(equalToConstant: 34),
            check.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 2),
            check.centerYAnchor.constraint(equalTo: centerYAnchor),
            title.leadingAnchor.constraint(equalTo: check.trailingAnchor, constant: 6),
            title.centerYAnchor.constraint(equalTo: centerYAnchor),
            info.leadingAnchor.constraint(equalTo: title.trailingAnchor, constant: 8),
            info.firstBaselineAnchor.constraint(equalTo: title.firstBaselineAnchor),
            info.trailingAnchor.constraint(lessThanOrEqualTo: size.leadingAnchor, constant: -8),
            size.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -8),
            size.centerYAnchor.constraint(equalTo: centerYAnchor),
        ])
    }
    required init?(coder: NSCoder) { fatalError() }

    func show(_ group: CleanItem.Group, items: [CleanItem], target: AnyObject, action: Selector) {
        let checked = items.filter { $0.checked }.count
        check.state = checked == 0 ? .off : (checked == items.count ? .on : .mixed)
        check.target = target
        check.action = action
        switch group {
        case .sure:
            title.stringValue = L.t("🟢 Kesin artıklar", "🟢 Sure leftovers")
            info.stringValue = L.t("Kaldırılmış uygulamalardan kalanlar · Çöp'e gider", "From removed apps · goes to Trash")
        case .maybe:
            title.stringValue = L.t("🟡 Belki artık", "🟡 Maybe leftovers")
            info.stringValue = L.t("Sahibini bulamadım; bakıp kendin seç · Çöp'e gider", "No owner found; check and pick yourself · goes to Trash")
        case .caches:
            title.stringValue = L.t("Önbellekler ve raporlar", "Caches and reports")
            info.stringValue = L.t("Uygulamalar yeniden oluşturur · içi kalıcı silinir", "Apps recreate them · contents deleted permanently")
        case .dev:
            title.stringValue = L.t("Geliştirici önbellekleri", "Developer caches")
            info.stringValue = L.t("Xcode, npm, Homebrew… yeniden indirilir · içi kalıcı silinir", "Xcode, npm, Homebrew… re-downloaded · contents deleted permanently")
        }
        size.stringValue = Fmt.size(items.reduce(0) { $0 + $1.size })
    }
}

private final class ItemCell: NSTableCellView {
    static let id = NSUserInterfaceItemIdentifier("ItemCell")
    private let check = NSButton(checkboxWithTitle: "", target: nil, action: nil)
    private let icon = NSImageView()
    private let title = NSTextField(labelWithString: "")
    private let detail = NSTextField(labelWithString: "")
    private let size = NSTextField(labelWithString: "")
    private let age = NSTextField(labelWithString: "")

    init() {
        super.init(frame: .zero)
        identifier = ItemCell.id
        title.font = .systemFont(ofSize: 13, weight: .medium)
        title.lineBreakMode = .byTruncatingTail
        detail.font = .systemFont(ofSize: 11)
        detail.textColor = .secondaryLabelColor
        detail.lineBreakMode = .byTruncatingTail
        size.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        size.alignment = .right
        age.font = .systemFont(ofSize: 11)
        age.textColor = .tertiaryLabelColor
        age.alignment = .right
        for f in [title, detail] { f.setContentCompressionResistancePriority(.defaultLow, for: .horizontal) }
        for v in [check, icon, title, detail, size, age] as [NSView] { v.translatesAutoresizingMaskIntoConstraints = false; addSubview(v) }
        NSLayoutConstraint.activate([
            heightAnchor.constraint(equalToConstant: 42),
            check.leadingAnchor.constraint(equalTo: leadingAnchor),
            check.centerYAnchor.constraint(equalTo: centerYAnchor),
            icon.leadingAnchor.constraint(equalTo: check.trailingAnchor, constant: 6),
            icon.centerYAnchor.constraint(equalTo: centerYAnchor),
            icon.widthAnchor.constraint(equalToConstant: 26),
            icon.heightAnchor.constraint(equalToConstant: 26),
            title.leadingAnchor.constraint(equalTo: icon.trailingAnchor, constant: 8),
            title.bottomAnchor.constraint(equalTo: centerYAnchor, constant: 1),
            detail.leadingAnchor.constraint(equalTo: title.leadingAnchor),
            detail.topAnchor.constraint(equalTo: centerYAnchor, constant: 2),
            size.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -8),
            size.bottomAnchor.constraint(equalTo: centerYAnchor, constant: 1),
            age.trailingAnchor.constraint(equalTo: size.trailingAnchor),
            age.topAnchor.constraint(equalTo: centerYAnchor, constant: 2),
            size.widthAnchor.constraint(greaterThanOrEqualToConstant: 70),
            title.trailingAnchor.constraint(lessThanOrEqualTo: size.leadingAnchor, constant: -10),
            detail.trailingAnchor.constraint(lessThanOrEqualTo: age.leadingAnchor, constant: -10),
        ])
    }
    required init?(coder: NSCoder) { fatalError() }

    func show(_ item: CleanItem, target: AnyObject, action: Selector) {
        check.state = item.checked ? .on : .off
        check.isEnabled = !item.locked
        check.target = target
        check.action = action
        title.textColor = item.locked ? .secondaryLabelColor : .labelColor
        icon.image = NSWorkspace.shared.icon(forFile: item.paths.first ?? "/")
        title.stringValue = item.title
        let count = item.paths.count > 1 ? L.t(" · \(item.paths.count) öğe", " · \(item.paths.count) items") : ""
        detail.stringValue = (item.locked ? "🔒 " : "") + item.detail + count
        size.stringValue = Fmt.size(item.size)
        age.stringValue = item.newest.map { L.t("değişti: ", "changed: ") + Fmt.age($0) } ?? ""
        toolTip = item.paths.joined(separator: "\n")
    }
}

private final class PathCell: NSTableCellView {
    static let id = NSUserInterfaceItemIdentifier("PathCell")
    private let label = NSTextField(labelWithString: "")

    init() {
        super.init(frame: .zero)
        identifier = PathCell.id
        label.font = .systemFont(ofSize: 11)
        label.textColor = .secondaryLabelColor
        label.lineBreakMode = .byTruncatingMiddle
        label.translatesAutoresizingMaskIntoConstraints = false
        addSubview(label)
        NSLayoutConstraint.activate([
            heightAnchor.constraint(equalToConstant: 20),
            label.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 4),
            label.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -8),
            label.centerYAnchor.constraint(equalTo: centerYAnchor),
        ])
    }
    required init?(coder: NSCoder) { fatalError() }

    func show(_ path: String) {
        label.stringValue = path.replacingOccurrences(of: SafetyGuard.home, with: "~")
        toolTip = path
    }
}
