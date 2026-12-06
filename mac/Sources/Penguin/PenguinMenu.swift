import AppKit

/// Penguenin sol tık menüsü + menü çubuğu ikonu.
/// Henüz yapılmamış özellikler soluk görünür (sonraki aşamalarda açılır).
final class PenguinMenu: NSObject, NSMenuDelegate {
    private let window: PenguinWindow
    private let statusItem: NSStatusItem
    private let showHideItem = NSMenuItem()

    /// Menüden "Dosya bul" seçildi.
    var onOpenSearch: (() -> Void)?
    var onOpenCleaner: (() -> Void)?
    var onOpenDevices: (() -> Void)?
    var onOpenUpdates: (() -> Void)?
    var onOpenUninstall: (() -> Void)?
    var onOpenSettings: (() -> Void)?
    /// "Penguin'i yerine getir": kaydedilmiş yer silinsin.
    var onResetPosition: (() -> Void)?
    /// Kullanıcı "Gizle" dedi.
    var onSetHidden: ((Bool) -> Void)?
    private(set) var userHidden = false

    init(window: PenguinWindow) {
        self.window = window
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        super.init()

        // Menü çubuğu ikonu: penguenin oturan karesi.
        if let button = statusItem.button {
            let image = NSImage(cgImage: window.sprites.frame(.idle, 0), size: NSSize(width: 22, height: 22))
            button.image = image
            button.imageScaling = .scaleProportionallyDown
            button.toolTip = "Penguin"
        }
        statusItem.menu = makeStatusMenu()
    }

    // ───────────── Penguen menüsü (sol tık) ─────────────

    func popUp() {
        let menu = NSMenu()
        menu.autoenablesItems = false
        add(menu, L.t("Dosya bul", "Find files"), "magnifyingglass", #selector(openSearch))
        add(menu, L.t("Temizlik", "Cleanup"), "sparkles", #selector(openCleaner))
        add(menu, L.t("Program kaldır", "Uninstall apps"), "trash", #selector(openUninstall))
        add(menu, L.t("Cihaz şarjları", "Device batteries"), "battery.75percent", #selector(openDevices))
        add(menu, L.t("Güncellemeler", "Updates"), "arrow.triangle.2.circlepath", #selector(openUpdates))
        add(menu, L.t("Ayarlar", "Settings"), "gearshape", #selector(openSettings))
        menu.addItem(.separator())
        add(menu, L.t("Gizle", "Hide"), "eye.slash", #selector(hide))
        add(menu, L.t("Çıkış", "Quit"), "power", #selector(quit))

        // Penguenin üstünde açılır; dışarı tıklayınca kendiliğinden kapanır.
        // Verilen nokta menünün SOL ÜST köşesidir → menü yüksekliği kadar yukarıdan başlat ki
        // alt kenarı penguenin başına otursun. Ekrana sığmazsa macOS kendisi kaydırır.
        guard let view = window.contentView else { return }
        let x = (view.bounds.width - menu.size.width) / 2
        menu.popUp(positioning: nil, at: NSPoint(x: x, y: view.bounds.height + menu.size.height + 2), in: view)
    }

    private func add(_ menu: NSMenu, _ title: String, _ symbol: String, _ action: Selector?) {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: "")
        item.target = self
        item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
        item.isEnabled = action != nil
        menu.addItem(item)
    }

    // ───────────── Menü çubuğu menüsü ─────────────

    private func makeStatusMenu() -> NSMenu {
        let menu = NSMenu()
        menu.autoenablesItems = false
        showHideItem.action = #selector(toggleHidden)
        showHideItem.target = self
        menu.addItem(showHideItem)
        let reset = NSMenuItem(title: L.t("Penguin'i yerine getir", "Bring Penguin back"), action: #selector(resetPosition), keyEquivalent: "")
        reset.target = self
        menu.addItem(reset)
        let settingsItem = NSMenuItem(title: L.t("Ayarlar…", "Settings…"), action: #selector(openSettings), keyEquivalent: ",")
        settingsItem.target = self
        menu.addItem(settingsItem)
        menu.addItem(.separator())
        let quitItem = NSMenuItem(title: L.t("Çıkış", "Quit"), action: #selector(quit), keyEquivalent: "q")
        quitItem.target = self
        menu.addItem(quitItem)
        menu.delegate = self
        return menu
    }

    func menuWillOpen(_ menu: NSMenu) {
        showHideItem.title = userHidden ? L.t("Göster", "Show") : L.t("Gizle", "Hide")
    }

    // ───────────── Eylemler ─────────────

    @objc private func openSearch() { onOpenSearch?() }
    @objc private func openCleaner() { onOpenCleaner?() }
    @objc private func openDevices() { onOpenDevices?() }
    @objc private func openUpdates() { onOpenUpdates?() }
    @objc private func openUninstall() { onOpenUninstall?() }
    @objc private func openSettings() { onOpenSettings?() }
    @objc private func hide() { setHidden(true) }
    @objc private func toggleHidden() { setHidden(!userHidden) }

    /// Dil değişince menü çubuğu menüsünü yeni dilde kur.
    func rebuildStatusMenu() {
        statusItem.menu = makeStatusMenu()
    }

    @objc private func resetPosition() {
        window.moveToDefaultPlace()
        onResetPosition?()
        setHidden(false)
    }

    private func setHidden(_ hidden: Bool) {
        guard hidden != userHidden else { return }
        userHidden = hidden
        onSetHidden?(hidden)
    }

    @objc private func quit() { NSApp.terminate(nil) }
}
