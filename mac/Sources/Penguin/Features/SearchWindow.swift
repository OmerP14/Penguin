import AppKit

/// "Dosya bul" penceresi. Yazmayı bırakınca arar (0,3 sn), sonuçları en yeniden eskiye listeler.
///   Enter → aç · ⌘Enter → Finder'da göster · ⌘C → yolu kopyala · ↓ → listeye geç · Esc → kapat
/// Kapanınca tamamen bırakılır (bellek geri döner).
final class SearchWindow: NSWindowController, NSWindowDelegate, NSSearchFieldDelegate,
                          NSTableViewDataSource, NSTableViewDelegate {
    private let search = FileSearch()
    private var hits: [SearchHit] = []
    private var lastQuery = ""
    private var debounce: Timer?
    private var startedAt = Date()

    private let field = NSSearchField()
    private let table = KeyTableView()
    private let scroll = NSScrollView()
    private let status = NSTextField(labelWithString: "")
    private let emptyView = NSStackView()
    private let emptyPenguin: SpriteView
    private let emptyTitle = NSTextField(labelWithString: "")
    private let emptyDetail = NSTextField(wrappingLabelWithString: "")

    private let sprites: Sprites
    /// Arama sürerken penguen paytaklasın.
    var onWorking: ((Bool) -> Void)?
    var onClose: (() -> Void)?

    init(sprites: Sprites) {
        self.sprites = sprites
        emptyPenguin = SpriteView(image: sprites.frame(.idle, 0), size: 96)

        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 680, height: 500),
                              styleMask: [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        window.title = L.t("Dosya bul", "Find files")
        window.titlebarAppearsTransparent = true
        window.minSize = NSSize(width: 460, height: 320)
        window.isReleasedWhenClosed = false
        window.center()
        super.init(window: window)
        window.delegate = self
        build()
        showEmpty(.start)
    }

    required init?(coder: NSCoder) { fatalError() }

    func show() {
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
        window?.makeFirstResponder(field)
    }

    // ───────────── Arayüz ─────────────

    private func build() {
        guard let content = window?.contentView else { return }

        // Başlık: penguen + "Dosya bul"
        let header = NSStackView()
        header.orientation = .horizontal
        header.spacing = 10
        let logo = SpriteView(image: sprites.frame(.idle, 0), size: 40)
        let title = NSTextField(labelWithString: L.t("Dosya bul", "Find files"))
        title.font = .systemFont(ofSize: 20, weight: .semibold)
        header.addArrangedSubview(logo)
        header.addArrangedSubview(title)

        field.placeholderString = L.t("Ne arıyorsun?", "What are you looking for?")
        field.font = .systemFont(ofSize: 15)
        field.controlSize = .large
        field.delegate = self
        field.sendsSearchStringImmediately = true
        field.target = self
        field.action = #selector(fieldChanged)

        // Sonuç listesi
        let column = NSTableColumn(identifier: .init("hit"))
        table.addTableColumn(column)
        table.headerView = nil
        table.rowHeight = 46
        table.style = .inset
        table.dataSource = self
        table.delegate = self
        table.doubleAction = #selector(openSelected)
        table.target = self
        table.menu = itemMenu()
        table.onKey = { [weak self] event in self?.tableKey(event) ?? false }
        scroll.documentView = table
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false

        // Boş durum
        emptyView.orientation = .vertical
        emptyView.alignment = .centerX
        emptyView.spacing = 8
        emptyTitle.font = .systemFont(ofSize: 15, weight: .semibold)
        emptyTitle.alignment = .center
        emptyDetail.alignment = .center
        emptyDetail.textColor = .secondaryLabelColor
        emptyDetail.preferredMaxLayoutWidth = 380
        emptyView.addArrangedSubview(emptyPenguin)
        emptyView.addArrangedSubview(emptyTitle)
        emptyView.addArrangedSubview(emptyDetail)

        // Alt satır: durum + kısayollar
        status.textColor = .secondaryLabelColor
        status.font = .systemFont(ofSize: 11)
        status.lineBreakMode = .byTruncatingTail
        let hints = NSTextField(labelWithString: L.t("↩ aç   ⌘↩ Finder'da göster   ⌘C yolu kopyala   esc kapat",
                                                     "↩ open   ⌘↩ show in Finder   ⌘C copy path   esc close"))
        hints.textColor = .tertiaryLabelColor
        hints.font = .systemFont(ofSize: 11)
        hints.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)

        for v in [header, field, scroll, emptyView, status, hints] as [NSView] {
            v.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(v)
        }
        let m: CGFloat = 20
        NSLayoutConstraint.activate([
            header.topAnchor.constraint(equalTo: content.topAnchor, constant: 34),
            header.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),

            field.topAnchor.constraint(equalTo: header.bottomAnchor, constant: 12),
            field.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            field.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),

            scroll.topAnchor.constraint(equalTo: field.bottomAnchor, constant: 10),
            scroll.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m - 12),
            scroll.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -(m - 12)),
            scroll.bottomAnchor.constraint(equalTo: status.topAnchor, constant: -8),

            emptyView.centerXAnchor.constraint(equalTo: scroll.centerXAnchor),
            emptyView.centerYAnchor.constraint(equalTo: scroll.centerYAnchor),
            emptyView.widthAnchor.constraint(lessThanOrEqualTo: scroll.widthAnchor, constant: -40),

            status.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            status.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -12),
            hints.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            hints.firstBaselineAnchor.constraint(equalTo: status.firstBaselineAnchor),
            hints.leadingAnchor.constraint(greaterThanOrEqualTo: status.trailingAnchor, constant: 12),
        ])
    }

    private func itemMenu() -> NSMenu {
        let menu = NSMenu()
        menu.addItem(withTitle: L.t("Aç", "Open"), action: #selector(openSelected), keyEquivalent: "").target = self
        menu.addItem(withTitle: L.t("Finder'da göster", "Show in Finder"), action: #selector(revealSelected), keyEquivalent: "").target = self
        menu.addItem(withTitle: L.t("Yolu kopyala", "Copy path"), action: #selector(copyPath), keyEquivalent: "").target = self
        return menu
    }

    private enum EmptyMode { case start, searching, noResults }

    private func showEmpty(_ mode: EmptyMode?) {
        guard let mode else {
            emptyView.isHidden = true
            scroll.isHidden = false
            return
        }
        scroll.isHidden = true
        emptyView.isHidden = false
        switch mode {
        case .start:
            emptyPenguin.image = sprites.frame(.idle, 0)
            emptyTitle.stringValue = L.t("Dosya ya da klasör adının bir kısmını yaz.", "Type part of a file or folder name.")
            emptyDetail.stringValue = L.t("Yazmayı bıraktığında ararım. Birden çok kelime yazabilirsin: cv pdf",
                                          "I search when you stop typing. You can type several words: cv pdf")
        case .searching:
            emptyPenguin.image = sprites.frame(.walk, 0)
            emptyTitle.stringValue = L.t("Arıyorum…", "Searching…")
            emptyDetail.stringValue = L.t("Spotlight'a ve Masaüstü, Belgeler, İndirilenler klasörlerine bakıyorum.",
                                          "Looking in Spotlight and in your Desktop, Documents and Downloads folders.")
        case .noResults:
            emptyPenguin.image = sprites.frame(.idle, 3)
            emptyTitle.stringValue = L.t("“\(lastQuery)” adında bir şey bulamadım.", "Nothing named “\(lastQuery)” found.")
            emptyDetail.stringValue = L.t("Daha kısa ya da farklı bir kelime dene. Birden çok kelime yazdıysan hepsi adda geçmeli.",
                                          "Try a shorter or different word. If you typed several words, all of them must be in the name.")
        }
    }

    // ───────────── Arama ─────────────

    @objc private func fieldChanged() {
        debounce?.invalidate()
        debounce = Timer.scheduledTimer(withTimeInterval: 0.3, repeats: false) { [weak self] _ in
            self?.runSearch()
        }
    }

    private func runSearch() {
        debounce?.invalidate()
        debounce = nil
        let q = field.stringValue.trimmingCharacters(in: .whitespaces)
        guard q != lastQuery || hits.isEmpty else { return }
        lastQuery = q

        guard !q.isEmpty else {
            search.cancel()
            onWorking?(false)
            hits = []
            table.reloadData()
            status.stringValue = ""
            showEmpty(.start)
            return
        }

        startedAt = Date()
        hits = []
        table.reloadData()
        showEmpty(.searching)
        status.stringValue = L.t("Aranıyor…", "Searching…")
        onWorking?(true)

        search.start(q) { [weak self] found, done, spotlightOK in
            guard let self else { return }
            hits = found
            table.reloadData()
            if !found.isEmpty {
                showEmpty(nil)
                if table.selectedRow < 0 { table.selectRowIndexes([0], byExtendingSelection: false) }
            }
            guard done else {
                status.stringValue = L.t("Aranıyor… \(found.count) sonuç", "Searching… \(found.count) results")
                return
            }
            onWorking?(false)
            let ms = Int(Date().timeIntervalSince(startedAt) * 1000)
            let more = found.count >= FileSearch.maxResults ? "+" : ""
            let note = spotlightOK ? "" : L.t("  Spotlight kapalı, sadece kullanıcı klasörlerine baktım.",
                                              "  Spotlight is off; I only looked in your user folders.")
            if found.isEmpty {
                showEmpty(.noResults)
                status.stringValue = L.t("Sonuç yok, \(ms) ms içinde.", "No results, in \(ms) ms.") + note
            } else {
                status.stringValue = L.t("\(found.count)\(more) sonuç, \(ms) ms içinde.",
                                         "\(found.count)\(more) results, in \(ms) ms.") + note
            }
        }
    }

    // ───────────── Klavye ─────────────

    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        switch selector {
        case #selector(NSResponder.insertNewline(_:)):
            if debounce != nil || field.stringValue.trimmingCharacters(in: .whitespaces) != lastQuery {
                runSearch()
            } else if NSEvent.modifierFlags.contains(.command) {
                revealSelected()
            } else {
                openSelected()
            }
            return true
        case #selector(NSResponder.moveDown(_:)):
            guard !hits.isEmpty else { return false }
            window?.makeFirstResponder(table)
            if table.selectedRow < 0 { table.selectRowIndexes([0], byExtendingSelection: false) }
            return true
        case #selector(NSResponder.cancelOperation(_:)):
            if field.stringValue.isEmpty { close() } else { field.stringValue = ""; runSearch() }
            return true
        default:
            return false
        }
    }

    private func tableKey(_ e: NSEvent) -> Bool {
        let cmd = e.modifierFlags.contains(.command)
        switch e.keyCode {
        case 36, 76: cmd ? revealSelected() : openSelected(); return true      // Enter
        case 53: close(); return true                                           // Esc
        case 126 where table.selectedRow <= 0: window?.makeFirstResponder(field); return true  // ↑ en üstte
        default: break
        }
        if cmd, e.charactersIgnoringModifiers == "c" { copyPath(); return true }
        return false
    }

    // ───────────── Eylemler ─────────────

    private var selectedHit: SearchHit? {
        let row = table.clickedRow >= 0 ? table.clickedRow : table.selectedRow
        return hits.indices.contains(row) ? hits[row] : nil
    }

    @objc private func openSelected() {
        guard let hit = selectedHit else { return }
        if !NSWorkspace.shared.open(URL(fileURLWithPath: hit.path)) {
            let alert = NSAlert()
            alert.messageText = L.t("Açılamadı", "Couldn't open")
            alert.informativeText = hit.path
            alert.beginSheetModal(for: window!)
        }
    }

    @objc private func revealSelected() {
        guard let hit = selectedHit else { return }
        NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: hit.path)])
    }

    @objc private func copyPath() {
        guard let hit = selectedHit else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(hit.path, forType: .string)
        status.stringValue = L.t("Yol kopyalandı.", "Path copied.")
    }

    // ───────────── Liste ─────────────

    func numberOfRows(in tableView: NSTableView) -> Int { hits.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let cell = (tableView.makeView(withIdentifier: HitCell.id, owner: nil) as? HitCell) ?? HitCell()
        cell.show(hits[row])
        return cell
    }

    // ───────────── Kapanış ─────────────

    func windowWillClose(_ notification: Notification) {
        debounce?.invalidate()
        search.cancel()
        onWorking?(false)
        onClose?()
    }
}

/// Enter / Esc / ⌘C gibi tuşları pencereye ileten liste.
final class KeyTableView: NSTableView {
    var onKey: ((NSEvent) -> Bool)?
    override func keyDown(with event: NSEvent) {
        if onKey?(event) != true { super.keyDown(with: event) }
    }
}

/// Bir sonuç satırı: ikon · ad / okunur yol · tarih / boyut.
final class HitCell: NSTableCellView {
    static let id = NSUserInterfaceItemIdentifier("HitCell")

    private let icon = NSImageView()
    private let name = NSTextField(labelWithString: "")
    private let place = NSTextField(labelWithString: "")
    private let date = NSTextField(labelWithString: "")
    private let size = NSTextField(labelWithString: "")

    init() {
        super.init(frame: .zero)
        identifier = HitCell.id
        name.font = .systemFont(ofSize: 13, weight: .medium)
        place.font = .systemFont(ofSize: 11)
        place.textColor = .secondaryLabelColor
        date.font = .systemFont(ofSize: 11)
        size.font = .systemFont(ofSize: 11)
        date.textColor = .secondaryLabelColor
        size.textColor = .tertiaryLabelColor
        date.alignment = .right
        size.alignment = .right
        for f in [name, place] {
            f.lineBreakMode = .byTruncatingMiddle
            f.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        }
        for v in [icon, name, place, date, size] as [NSView] {
            v.translatesAutoresizingMaskIntoConstraints = false
            addSubview(v)
        }
        NSLayoutConstraint.activate([
            icon.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 6),
            icon.centerYAnchor.constraint(equalTo: centerYAnchor),
            icon.widthAnchor.constraint(equalToConstant: 32),
            icon.heightAnchor.constraint(equalToConstant: 32),

            name.leadingAnchor.constraint(equalTo: icon.trailingAnchor, constant: 10),
            name.bottomAnchor.constraint(equalTo: centerYAnchor, constant: 1),
            place.leadingAnchor.constraint(equalTo: name.leadingAnchor),
            place.topAnchor.constraint(equalTo: centerYAnchor, constant: 2),

            date.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -8),
            date.bottomAnchor.constraint(equalTo: centerYAnchor, constant: 1),
            size.trailingAnchor.constraint(equalTo: date.trailingAnchor),
            size.topAnchor.constraint(equalTo: centerYAnchor, constant: 2),

            name.trailingAnchor.constraint(lessThanOrEqualTo: date.leadingAnchor, constant: -12),
            place.trailingAnchor.constraint(lessThanOrEqualTo: size.leadingAnchor, constant: -12),
            date.widthAnchor.constraint(greaterThanOrEqualToConstant: 90),
        ])
    }

    required init?(coder: NSCoder) { fatalError() }

    func show(_ hit: SearchHit) {
        icon.image = NSWorkspace.shared.icon(forFile: hit.path)
        name.stringValue = hit.name
        place.stringValue = HitCell.readablePlace(hit.path)
        date.stringValue = HitCell.relativeDate(hit.modified)
        size.stringValue = hit.isFolder ? L.t("Klasör", "Folder")
            : ByteCountFormatter.string(fromByteCount: hit.size, countStyle: .file)
        toolTip = hit.path
    }

    /// "/Users/x/Desktop/Ömer/CV/a.pdf" → "Masaüstü › Ömer › CV"
    static func readablePlace(_ path: String) -> String {
        let dir = (path as NSString).deletingLastPathComponent
        let home = FileSearch.home
        let roots: [(String, String)] = [
            (home + "/Desktop", L.t("Masaüstü", "Desktop")),
            (home + "/Documents", L.t("Belgeler", "Documents")),
            (home + "/Downloads", L.t("İndirilenler", "Downloads")),
            (home, L.t("Ev klasörü", "Home")),
        ]
        for (root, label) in roots {
            if dir == root { return label }
            if dir.hasPrefix(root + "/") {
                return label + " › " + dir.dropFirst(root.count + 1).replacingOccurrences(of: "/", with: " › ")
            }
        }
        return dir.split(separator: "/").joined(separator: " › ")
    }

    static func relativeDate(_ d: Date) -> String {
        let cal = Calendar.current
        let time = DateFormatter()
        time.locale = L.locale
        time.dateFormat = "HH:mm"
        if cal.isDateInToday(d) { return L.t("Bugün ", "Today ") + time.string(from: d) }
        if cal.isDateInYesterday(d) { return L.t("Dün ", "Yesterday ") + time.string(from: d) }
        let f = DateFormatter()
        f.locale = L.locale
        f.setLocalizedDateFormatFromTemplate(cal.isDate(d, equalTo: Date(), toGranularity: .year) ? "d MMM" : "d MMM yyyy")
        return f.string(from: d)
    }
}
