import AppKit

/// "Güncellemeler" penceresi. Açılınca sadece çevrimdışı sistem raporu gösterilir;
/// internete yalnızca "Güncellemeleri kontrol et" ve onaylanan "Güncelle" ile çıkılır.
final class UpdatesWindow: NSWindowController, NSWindowDelegate {
    var onWorking: ((Bool) -> Void)?
    /// Penguen konuşma balonu.
    var onSay: ((String) -> Void)?
    var onClose: (() -> Void)?

    private let sprites: Sprites
    private let stack = NSStackView()
    private let scroll = NSScrollView()
    private let status = NSTextField(labelWithString: "")
    private let checkButton = NSButton()
    private let upgradeButton = NSButton()

    private let reportBox = NSStackView()
    private let macBox = NSStackView()
    private let brewBox = NSStackView()
    private let depsToggle = NSButton()
    private var depRows: [PackageRow] = []
    private var mineRows: [PackageRow] = []
    private let mineAll = NSButton(checkboxWithTitle: "", target: nil, action: nil)
    private let depsAll = NSButton(checkboxWithTitle: "", target: nil, action: nil)
    private var rows: [PackageRow] = []

    private var busy = false
    private var generation = 0
    private var running: Process?

    init(sprites: Sprites) {
        self.sprites = sprites
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 560, height: 600),
                              styleMask: [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView],
                              backing: .buffered, defer: false)
        window.title = L.t("Güncellemeler", "Updates")
        window.titlebarAppearsTransparent = true
        window.minSize = NSSize(width: 460, height: 400)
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
        if reportBox.arrangedSubviews.isEmpty { loadReport() }
    }

    // ───────────── Arayüz ─────────────

    private func build() {
        guard let content = window?.contentView else { return }

        let header = NSStackView()
        header.orientation = .horizontal
        header.spacing = 10
        let title = NSTextField(labelWithString: L.t("Güncellemeler", "Updates"))
        title.font = .systemFont(ofSize: 20, weight: .semibold)
        header.addArrangedSubview(SpriteView(image: sprites.frame(.idle, 0), size: 40))
        header.addArrangedSubview(title)

        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 8
        stack.edgeInsets = NSEdgeInsets(top: 4, left: 0, bottom: 12, right: 0)
        let doc = UpdatesFlippedView()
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

        for box in [reportBox, macBox, brewBox] {
            box.orientation = .vertical
            box.alignment = .leading
            box.spacing = 6
        }
        reportBox.wantsLayer = true
        reportBox.layer?.cornerRadius = 10
        reportBox.layer?.backgroundColor = NSColor.quaternaryLabelColor.withAlphaComponent(0.08).cgColor
        reportBox.edgeInsets = NSEdgeInsets(top: 12, left: 14, bottom: 12, right: 14)

        let storeRow = NSStackView()
        storeRow.orientation = .horizontal
        storeRow.spacing = 8
        let storeText = NSTextField(wrappingLabelWithString: L.t(
            "App Store'dan kurduğun uygulamalar App Store'da güncellenir. Chrome, VS Code, Spotify gibi uygulamalar kendilerini günceller.",
            "Apps from the App Store update in the App Store. Apps like Chrome, VS Code and Spotify update themselves."))
        storeText.font = .systemFont(ofSize: 12)
        storeText.textColor = .secondaryLabelColor
        let storeButton = NSButton(title: L.t("App Store'u aç", "Open App Store"), target: self, action: #selector(openAppStore))
        storeButton.bezelStyle = .rounded
        storeRow.addArrangedSubview(storeText)
        storeRow.addArrangedSubview(storeButton)
        storeText.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)

        add(sectionTitle(L.t("Bu Mac", "This Mac")))
        add(reportBox, fullWidth: true)
        add(sectionTitle("macOS"), spacingBefore: 12)
        add(macBox, fullWidth: true)
        add(sectionTitle(L.t("Homebrew programları", "Homebrew packages")), spacingBefore: 12)
        add(brewBox, fullWidth: true)
        add(sectionTitle("App Store"), spacingBefore: 12)
        add(storeRow, fullWidth: true)

        setHint(macBox, L.t("Kontrol etmek için aşağıdaki düğmeye bas.", "Press the button below to check."))
        if Updates.brewPath == nil {
            setHint(brewBox, L.t("Homebrew kurulu değil; bu bölüm boş kalır.", "Homebrew isn't installed; nothing to show here."))
        } else {
            setHint(brewBox, L.t("Kontrol etmek için aşağıdaki düğmeye bas.", "Press the button below to check."))
        }

        status.font = .systemFont(ofSize: 11)
        status.textColor = .secondaryLabelColor
        status.lineBreakMode = .byTruncatingTail
        checkButton.title = L.t("Güncellemeleri kontrol et", "Check for updates")
        checkButton.bezelStyle = .rounded
        checkButton.keyEquivalent = "\r"
        checkButton.target = self
        checkButton.action = #selector(check)
        upgradeButton.bezelStyle = .rounded
        upgradeButton.target = self
        upgradeButton.action = #selector(confirmUpgrade)
        upgradeButton.isHidden = true

        for v in [header, scroll, status, checkButton, upgradeButton] as [NSView] {
            v.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(v)
        }
        let m: CGFloat = 20
        NSLayoutConstraint.activate([
            header.topAnchor.constraint(equalTo: content.topAnchor, constant: 34),
            header.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            scroll.topAnchor.constraint(equalTo: header.bottomAnchor, constant: 10),
            scroll.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            scroll.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            scroll.bottomAnchor.constraint(equalTo: checkButton.topAnchor, constant: -12),
            checkButton.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -m),
            checkButton.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -16),
            upgradeButton.trailingAnchor.constraint(equalTo: checkButton.leadingAnchor, constant: -8),
            upgradeButton.centerYAnchor.constraint(equalTo: checkButton.centerYAnchor),
            status.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: m),
            status.centerYAnchor.constraint(equalTo: checkButton.centerYAnchor),
            status.trailingAnchor.constraint(lessThanOrEqualTo: upgradeButton.leadingAnchor, constant: -10),
        ])
    }

    private func add(_ v: NSView, fullWidth: Bool = false, spacingBefore: CGFloat = 0) {
        if spacingBefore > 0, let last = stack.arrangedSubviews.last { stack.setCustomSpacing(spacingBefore, after: last) }
        stack.addArrangedSubview(v)
        if fullWidth { v.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
    }

    private func sectionTitle(_ s: String) -> NSTextField {
        let t = NSTextField(labelWithString: s)
        t.font = .systemFont(ofSize: 13, weight: .semibold)
        return t
    }

    private func setHint(_ box: NSStackView, _ text: String, color: NSColor = .secondaryLabelColor) {
        box.arrangedSubviews.forEach { $0.removeFromSuperview() }
        let t = NSTextField(wrappingLabelWithString: text)
        t.font = .systemFont(ofSize: 12)
        t.textColor = color
        box.addArrangedSubview(t)
    }

    // ───────────── Sistem raporu (çevrimdışı) ─────────────

    private func loadReport() {
        setHint(reportBox, L.t("Okuyorum…", "Reading…"))
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let r = Updates.systemReport()
            DispatchQueue.main.async { self?.showReport(r) }
        }
    }

    private func showReport(_ r: Updates.SystemReport) {
        reportBox.arrangedSubviews.forEach { $0.removeFromSuperview() }
        var lines: [(String, String)] = []
        if !r.model.isEmpty { lines.append((L.t("Model", "Model"), r.model)) }
        if !r.chip.isEmpty { lines.append((L.t("İşlemci", "Chip"), r.chip)) }
        if !r.memory.isEmpty { lines.append((L.t("Bellek", "Memory"), r.memory)) }
        lines.append(("macOS", r.macOS))
        if r.diskTotal > 0 {
            let pct = Int(Double(r.diskFree) / Double(r.diskTotal) * 100)
            lines.append((L.t("Disk", "Disk"), L.t("\(Fmt.size(r.diskFree)) boş / \(Fmt.size(r.diskTotal)) (%\(pct))",
                                                  "\(Fmt.size(r.diskFree)) free of \(Fmt.size(r.diskTotal)) (\(pct)%)")))
        }
        if let health = r.batteryHealth {
            var s = health == "Good" ? L.t("İyi", "Good") : health
            if let c = r.batteryCapacity { s += L.t(" · azami kapasite \(c)", " · max capacity \(c.replacingOccurrences(of: "%", with: ""))%") }
            if let n = r.batteryCycles { s += L.t(" · \(n) şarj döngüsü", " · \(n) cycles") }
            lines.append((L.t("Pil sağlığı", "Battery health"), s))
        }
        for (k, v) in lines {
            let key = NSTextField(labelWithString: k)
            key.font = .systemFont(ofSize: 12)
            key.textColor = .secondaryLabelColor
            key.widthAnchor.constraint(equalToConstant: 90).isActive = true
            let value = NSTextField(labelWithString: v)
            value.font = .systemFont(ofSize: 12, weight: .medium)
            value.lineBreakMode = .byTruncatingTail
            value.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            let row = NSStackView(views: [key, value])
            row.spacing = 8
            reportBox.addArrangedSubview(row)
        }
    }

    // ───────────── Kontrol (internet: sadece bu düğmeyle) ─────────────

    @objc private func check() {
        guard !busy else { return }
        setBusy(true, L.t("Apple ve Homebrew'a soruyorum… (bir dakika sürebilir)", "Asking Apple and Homebrew… (may take a minute)"))
        setHint(macBox, L.t("Kontrol ediyorum…", "Checking…"))
        let hasBrew = Updates.brewPath != nil
        if hasBrew { setHint(brewBox, L.t("Kontrol ediyorum…", "Checking…")) }
        upgradeButton.isHidden = true
        generation += 1
        let gen = generation

        var mac: [Updates.MacUpdate]?
        var brew: [Updates.BrewPackage]?
        let group = DispatchGroup()
        DispatchQueue.global(qos: .userInitiated).async(group: group) { mac = Updates.checkMacOS() }
        if hasBrew { DispatchQueue.global(qos: .userInitiated).async(group: group) { brew = Updates.checkBrew() } }
        group.notify(queue: .main) { [weak self] in
            guard let self, gen == self.generation else { return }
            setBusy(false, "")
            showMac(mac)
            if hasBrew { showBrew(brew) }
            let count = (mac?.count ?? 0) + (brew?.filter(\.requested).count ?? 0)
            if mac != nil && (!hasBrew || brew != nil) {
                onSay?(count == 0 ? L.t("✅ Her şey güncel!", "✅ Everything's up to date!")
                                  : L.t("🔄 \(count) güncelleme buldum.", "🔄 Found \(count) updates."))
            }
            let time = DateFormatter()
            time.locale = L.locale
            time.dateFormat = "HH:mm"
            status.stringValue = L.t("Son kontrol: \(time.string(from: Date()))", "Last checked: \(time.string(from: Date()))")
        }
    }

    private func showMac(_ list: [Updates.MacUpdate]?) {
        guard let list else {
            setHint(macBox, L.t("Kontrol edilemedi. İnternet bağlantını kontrol et.", "Couldn't check. Check your internet connection."), color: .systemOrange)
            return
        }
        guard !list.isEmpty else {
            setHint(macBox, L.t("✅ macOS güncel.", "✅ macOS is up to date."), color: .systemGreen)
            return
        }
        macBox.arrangedSubviews.forEach { $0.removeFromSuperview() }
        for u in list {
            let name = NSTextField(labelWithString: u.title + (u.version.isEmpty || u.title.contains(u.version) ? "" : " \(u.version)"))
            name.font = .systemFont(ofSize: 13, weight: .medium)
            var detail: [String] = []
            if u.sizeKB > 0 { detail.append(Fmt.size(u.sizeKB * 1024)) }
            if u.restart { detail.append(L.t("yeniden başlatma gerekir", "restart required")) }
            if !u.recommended { detail.append(L.t("isteğe bağlı", "optional")) }
            let sub = NSTextField(labelWithString: detail.joined(separator: " · "))
            sub.font = .systemFont(ofSize: 11)
            sub.textColor = .secondaryLabelColor
            let v = NSStackView(views: [name, sub])
            v.orientation = .vertical
            v.alignment = .leading
            v.spacing = 1
            macBox.addArrangedSubview(v)
        }
        let note = NSTextField(wrappingLabelWithString: L.t(
            "macOS güncellemesini Sistem Ayarları kurar (şifreni o sorar, yeniden başlatmayı sen seçersin).",
            "System Settings installs macOS updates (it asks for your password; you choose when to restart)."))
        note.font = .systemFont(ofSize: 11)
        note.textColor = .secondaryLabelColor
        let open = NSButton(title: L.t("Sistem Ayarları'nda kur", "Install in System Settings"), target: self, action: #selector(openSoftwareUpdate))
        open.bezelStyle = .rounded
        macBox.addArrangedSubview(note)
        macBox.addArrangedSubview(open)
        note.widthAnchor.constraint(equalTo: macBox.widthAnchor).isActive = true
    }

    private func showBrew(_ list: [Updates.BrewPackage]?) {
        rows = []
        depRows = []
        mineRows = []
        guard let list else {
            setHint(brewBox, L.t("Homebrew kontrol edilemedi. İnternet bağlantını kontrol et.", "Couldn't check Homebrew. Check your internet connection."), color: .systemOrange)
            return
        }
        guard !list.isEmpty else {
            setHint(brewBox, L.t("✅ Homebrew paketlerinin hepsi güncel.", "✅ All Homebrew packages are up to date."), color: .systemGreen)
            return
        }
        brewBox.arrangedSubviews.forEach { $0.removeFromSuperview() }
        let mine = list.filter(\.requested), deps = list.filter { !$0.requested }
        for b in [mineAll, depsAll] {
            b.title = L.t("Tümünü seç", "Select all")
            b.allowsMixedState = true
            b.target = self
            b.action = #selector(toggleGroup(_:))
            b.font = .systemFont(ofSize: 12)
        }
        if mine.count > 1 { brewBox.addArrangedSubview(mineAll) }
        for p in mine {
            let r = PackageRow(p, checked: true) { [weak self] in self?.updateUpgradeButton() }
            rows.append(r)
            mineRows.append(r)
            brewBox.addArrangedSubview(r)
            r.widthAnchor.constraint(equalTo: brewBox.widthAnchor).isActive = true
        }
        if mine.isEmpty {
            setHint(brewBox, L.t("Senin kurduğun paketler güncel.", "Packages you installed are up to date."))
        }
        if !deps.isEmpty {
            depsToggle.setButtonType(.pushOnPushOff)
            depsToggle.bezelStyle = .inline
            depsToggle.target = self
            depsToggle.action = #selector(toggleDeps)
            depsToggle.state = .off
            depsToggle.title = L.t("▸ Yardımcı paketler (\(deps.count))", "▸ Dependencies (\(deps.count))")
            let hint = NSTextField(wrappingLabelWithString: L.t(
                "Başka paketlerin ihtiyaç duyduğu parçalar. Yukarıdakiler güncellenirken gerekenler zaten güncellenir; varsayılan olarak seçili değiller.",
                "Parts other packages need. The ones required are updated along with the packages above; unchecked by default."))
            hint.font = .systemFont(ofSize: 11)
            hint.textColor = .tertiaryLabelColor
            let spacer = NSView()
            spacer.setContentHuggingPriority(.init(1), for: .horizontal)
            let depsHeader = NSStackView(views: [depsToggle, spacer, depsAll])
            depsHeader.orientation = .horizontal
            brewBox.addArrangedSubview(depsHeader)
            depsHeader.widthAnchor.constraint(equalTo: brewBox.widthAnchor).isActive = true
            brewBox.addArrangedSubview(hint)
            hint.widthAnchor.constraint(equalTo: brewBox.widthAnchor).isActive = true
            for p in deps {
                let r = PackageRow(p, checked: false) { [weak self] in self?.updateUpgradeButton() }
                r.isHidden = true
                depRows.append(r)
                rows.append(r)
                brewBox.addArrangedSubview(r)
                r.widthAnchor.constraint(equalTo: brewBox.widthAnchor).isActive = true
            }
        }
        updateUpgradeButton()
    }

    @objc private func toggleDeps() {
        let open = depsToggle.state == .on
        let n = depRows.count
        depsToggle.title = open ? L.t("▾ Yardımcı paketler (\(n))", "▾ Dependencies (\(n))")
                                : L.t("▸ Yardımcı paketler (\(n))", "▸ Dependencies (\(n))")
        depRows.forEach { $0.isHidden = !open }
    }

    /// "Tümünü seç": karışıkken tıklanınca hepsini seçer; seçiliyken tıklanınca hepsini kaldırır.
    @objc private func toggleGroup(_ sender: NSButton) {
        if sender.state == .mixed { sender.state = .on }
        let group = sender === mineAll ? mineRows : depRows
        group.forEach { $0.setChecked(sender.state == .on) }
        if sender === depsAll, sender.state == .on, depsToggle.state == .off {
            depsToggle.state = .on   // seçilenleri görsün diye listeyi aç
            toggleDeps()
        }
        updateUpgradeButton()
    }

    private func syncGroupBox(_ box: NSButton, _ group: [PackageRow]) {
        let open = group.filter(\.isEditableRow)
        let on = open.filter(\.isChecked).count
        box.state = on == 0 ? .off : on == open.count ? .on : .mixed
        box.isEnabled = !busy && !open.isEmpty
    }

    private func updateUpgradeButton() {
        syncGroupBox(mineAll, mineRows)
        syncGroupBox(depsAll, depRows)
        let n = rows.filter(\.isChecked).count
        upgradeButton.isHidden = rows.isEmpty
        upgradeButton.isEnabled = n > 0 && !busy
        upgradeButton.title = L.t("Seçilenleri güncelle (\(n))", "Update selected (\(n))")
    }

    // ───────────── Güncelle (onaydan sonra) ─────────────

    @objc private func confirmUpgrade() {
        let chosen = rows.filter(\.isChecked)
        guard !chosen.isEmpty, !busy, let window else { return }
        let alert = NSAlert()
        alert.messageText = L.t("\(chosen.count) Homebrew paketi güncellensin mi?", "Update \(chosen.count) Homebrew packages?")
        let names = chosen.prefix(8).map(\.package.name).joined(separator: ", ") + (chosen.count > 8 ? "…" : "")
        alert.informativeText = names + "\n\n" + L.t(
            "İnternetten indirilir; büyük paketler birkaç dakika sürebilir. Bitene kadar bu pencere açık kalır.",
            "Downloads from the internet; large packages may take a few minutes. This window stays open until it's done.")
        alert.addButton(withTitle: L.t("Güncelle", "Update"))
        alert.addButton(withTitle: L.t("Vazgeç", "Cancel"))
        alert.beginSheetModal(for: window) { [weak self] resp in
            if resp == .alertFirstButtonReturn { self?.runUpgrade(chosen) }
        }
    }

    private func runUpgrade(_ chosen: [PackageRow]) {
        setBusy(true, "")
        chosen.forEach { $0.setState(.waiting) }
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            var ok = 0, failed = 0
            for (i, row) in chosen.enumerated() {
                DispatchQueue.main.async {
                    row.setState(.running)
                    self?.status.stringValue = L.t("Güncelliyorum \(i + 1)/\(chosen.count): \(row.package.name)…",
                                                   "Updating \(i + 1)/\(chosen.count): \(row.package.name)…")
                }
                let r = Updates.upgrade(row.package) { p in DispatchQueue.main.async { self?.running = p } }
                if r.ok { ok += 1 } else { failed += 1 }
                DispatchQueue.main.async { row.setState(r.ok ? .done : .failed(r.message)) }
            }
            DispatchQueue.main.async {
                guard let self else { return }
                self.running = nil
                self.setBusy(false, failed == 0
                        ? L.t("✅ \(ok) paket güncellendi.", "✅ \(ok) packages updated.")
                        : L.t("\(ok) paket güncellendi, \(failed) paket güncellenemedi (satırın üstüne gel).",
                              "\(ok) updated, \(failed) failed (hover the row for details)."))
                self.updateUpgradeButton()
                if ok > 0 { self.onSay?(L.t("🔄 \(ok) paketi güncelledim!", "🔄 Updated \(ok) packages!")) }
            }
        }
    }

    private func setBusy(_ b: Bool, _ text: String) {
        busy = b
        onWorking?(b)
        checkButton.isEnabled = !b
        status.stringValue = text
        updateUpgradeButton()
        rows.forEach { $0.setEditable(!b) }
    }

    @objc private func openSoftwareUpdate() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.Software-Update-Settings.extension") {
            NSWorkspace.shared.open(url)
        }
    }

    @objc private func openAppStore() {
        if let url = URL(string: "macappstore://showUpdatesPage") { NSWorkspace.shared.open(url) }
    }

    // Güncelleme yarıda kesilmesin: sürerken pencere kapanmaz.
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        guard busy, running != nil else { return true }
        let alert = NSAlert()
        alert.messageText = L.t("Güncelleme sürüyor", "An update is in progress")
        alert.informativeText = L.t("Yarıda kesmek paketi bozabilir. Bitince pencereyi kapatabilirsin.",
                                    "Stopping halfway could break the package. You can close the window when it's done.")
        alert.beginSheetModal(for: sender)
        return false
    }

    func windowWillClose(_ notification: Notification) {
        generation += 1     // süren bir kontrolün sonucu artık gösterilmez (süreçler süre sınırıyla kendiliğinden biter)
        onWorking?(false)
        onClose?()
    }
}

private final class UpdatesFlippedView: NSView {
    override var isFlipped: Bool { true }
}

/// Bir Homebrew paketi satırı: [✓] ad  ·  1.0 → 1.1  ·  durum.
private final class PackageRow: NSView {
    enum State { case idle, waiting, running, done, failed(String) }

    let package: Updates.BrewPackage
    private let box: NSButton
    private let state = NSTextField(labelWithString: "")
    private let spinner = NSProgressIndicator()
    private var finished = false

    var isChecked: Bool { box.state == .on && !finished }

    init(_ p: Updates.BrewPackage, checked: Bool, onChange: @escaping () -> Void) {
        package = p
        box = NSButton(checkboxWithTitle: p.name + (p.isCask ? L.t("  (uygulama)", "  (app)") : ""), target: nil, action: nil)
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
        box.state = checked ? .on : .off
        box.font = .systemFont(ofSize: 13)
        let handler = ClosureTarget(onChange)
        box.target = handler
        box.action = #selector(ClosureTarget.fire)
        objc_setAssociatedObject(box, "h", handler, .OBJC_ASSOCIATION_RETAIN)

        let versions = NSTextField(labelWithString: "\(p.installed) → \(p.latest)")
        versions.font = .monospacedDigitSystemFont(ofSize: 11, weight: .regular)
        versions.textColor = .secondaryLabelColor
        versions.lineBreakMode = .byTruncatingMiddle
        state.font = .systemFont(ofSize: 12)
        spinner.style = .spinning
        spinner.controlSize = .small
        spinner.isDisplayedWhenStopped = false

        for v in [box, versions, spinner, state] as [NSView] { v.translatesAutoresizingMaskIntoConstraints = false; addSubview(v) }
        NSLayoutConstraint.activate([
            heightAnchor.constraint(equalToConstant: 24),
            box.leadingAnchor.constraint(equalTo: leadingAnchor),
            box.centerYAnchor.constraint(equalTo: centerYAnchor),
            versions.leadingAnchor.constraint(greaterThanOrEqualTo: box.trailingAnchor, constant: 10),
            versions.centerYAnchor.constraint(equalTo: centerYAnchor),
            versions.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -28),
            spinner.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -4),
            spinner.centerYAnchor.constraint(equalTo: centerYAnchor),
            state.trailingAnchor.constraint(equalTo: trailingAnchor),
            state.centerYAnchor.constraint(equalTo: centerYAnchor),
        ])
        box.setContentCompressionResistancePriority(.defaultHigh, for: .horizontal)
        versions.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
    }

    required init?(coder: NSCoder) { fatalError() }

    func setEditable(_ e: Bool) { box.isEnabled = e && !finished }

    /// Henüz güncellenmemiş (seçimi değiştirilebilir) satır.
    var isEditableRow: Bool { !finished }

    func setChecked(_ on: Bool) { if !finished { box.state = on ? .on : .off } }

    func setState(_ s: State) {
        spinner.stopAnimation(nil)
        state.stringValue = ""
        toolTip = nil
        switch s {
        case .idle: break
        case .waiting: state.stringValue = "⏳"
        case .running: spinner.startAnimation(nil)
        case .done:
            state.stringValue = "✅"
            finished = true
            box.isEnabled = false
        case .failed(let msg):
            state.stringValue = "❌"
            toolTip = msg.isEmpty ? L.t("Güncellenemedi.", "Update failed.") : msg
        }
    }
}

/// NSButton için kapanış (closure) hedefi.
private final class ClosureTarget: NSObject {
    private let action: () -> Void
    init(_ action: @escaping () -> Void) { self.action = action }
    @objc func fire() { action() }
}
