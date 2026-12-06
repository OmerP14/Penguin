import AppKit

/// Penguenin yaşadığı pencere: kenarlıksız, şeffaf, her zaman üstte, tüm masaüstlerinde.
/// Dock'ta / Cmd+Tab'da görünmez, tıklayınca başka uygulamanın odağını çalmaz.
final class PenguinWindow: NSPanel {
    private let penguinView: PenguinView

    init(sprites: Sprites) {
        let size = sprites.size
        penguinView = PenguinView(frame: NSRect(x: 0, y: 0, width: size, height: size))

        super.init(contentRect: NSRect(x: 0, y: 0, width: size, height: size),
                   styleMask: [.borderless, .nonactivatingPanel],
                   backing: .buffered, defer: false)

        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        level = .floating
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        // Tüm masaüstlerinde görünür; Mission Control'de kıpırdamaz, Cmd+` ile seçilmez.
        collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle]
        contentView = penguinView

        moveToDefaultPlace()
    }

    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }

    func show(_ image: CGImage) {
        draw(image)
        orderFrontRegardless()
    }

    func draw(_ image: CGImage) {
        penguinView.image = image
        penguinView.needsDisplay = true
    }

    /// Varsayılan yer: ana ekranın sağ altı, Dock'un hemen üstü.
    func moveToDefaultPlace() {
        guard let screen = NSScreen.main ?? NSScreen.screens.first else { return }
        let area = screen.visibleFrame   // menü çubuğu ve Dock hariç alan
        let margin: CGFloat = 16
        setFrameOrigin(NSPoint(x: area.maxX - frame.width - margin, y: area.minY))
    }
}

/// Penguen karesini piksel bozulmadan (interpolasyonsuz) çizer, sürüklemeyi ve sağ tık menüsünü yönetir.
final class PenguinView: NSView {
    var image: CGImage?
    private var dragStart: NSPoint?      // ekran koordinatı
    private var windowStart: NSPoint?

    override var isFlipped: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        guard let image, let ctx = NSGraphicsContext.current?.cgContext else { return }
        ctx.clear(bounds)
        ctx.interpolationQuality = .none
        ctx.draw(image, in: bounds)
    }

    // ───────────── Sürükleme ─────────────

    override func mouseDown(with event: NSEvent) {
        guard let window else { return }
        dragStart = NSEvent.mouseLocation
        windowStart = window.frame.origin
    }

    override func mouseDragged(with event: NSEvent) {
        guard let window, let dragStart, let windowStart else { return }
        let now = NSEvent.mouseLocation
        window.setFrameOrigin(NSPoint(x: windowStart.x + now.x - dragStart.x,
                                      y: windowStart.y + now.y - dragStart.y))
    }

    override func mouseUp(with event: NSEvent) {
        dragStart = nil
        windowStart = nil
    }

    // ───────────── Sağ tık (geçici: menü Aşama M3'te gelir) ─────────────

    override func menu(for event: NSEvent) -> NSMenu? {
        let menu = NSMenu()
        menu.addItem(withTitle: "Çıkış", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "")
        return menu
    }
}
