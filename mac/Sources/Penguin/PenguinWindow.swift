import AppKit

/// Penguenin yaşadığı pencere: kenarlıksız, şeffaf, her zaman üstte, tüm masaüstlerinde.
/// Dock'ta / Cmd+Tab'da görünmez, tıklayınca başka uygulamanın odağını çalmaz.
final class PenguinWindow: NSPanel {
    let sprites: Sprites
    private let penguinView: PenguinView

    /// Tıklama (sürüklemeden bırakıldı).
    var onClick: (() -> Void)?
    /// Sürükleme başladı / bitti.
    var onDragStart: (() -> Void)?
    var onDragEnd: (() -> Void)?

    init(sprites: Sprites) {
        self.sprites = sprites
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
        // .fullScreenNone: tam ekran masaüstlerine HİÇ taşınmaz → tam ekrana geçerken macOS onu
        // masaüstüyle birlikte anında kaydırır (algılamayı beklemez). Denendi: bu olmadan Dock'ta
        // görünmeyen uygulamaların pencereleri tam ekranda da görünür.
        collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenNone]
        contentView = penguinView
        penguinView.owner = self

        moveToDefaultPlace()
    }

    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }

    func show() { orderFrontRegardless() }

    /// Bir kare gösterir. Çizim yok: hazır resim katmana verilir, GPU ölçekler (piksel bozulmaz).
    func draw(_ image: CGImage) {
        penguinView.setImage(image)
    }

    /// Varsayılan yer: ana ekranın sağ altı, Dock'un hemen üstü.
    func moveToDefaultPlace() {
        guard let screen = NSScreen.main ?? NSScreen.screens.first else { return }
        let area = screen.visibleFrame   // menü çubuğu ve Dock hariç alan
        let margin: CGFloat = 16
        setFrameOrigin(NSPoint(x: area.maxX - frame.width - margin, y: area.minY))
    }
}

/// Penguen karesini katman içeriği olarak gösterir; tıklama / sürükleme / sağ tık menüsü.
final class PenguinView: NSView {
    weak var owner: PenguinWindow?

    private var dragStart: NSPoint?      // ekran koordinatı
    private var windowStart: NSPoint?
    private var dragging = false
    private static let dragThreshold: CGFloat = 3

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        layerContentsRedrawPolicy = .never
        layer?.magnificationFilter = .nearest       // piksel görünümü bozulmasın
        layer?.contentsGravity = .resize
        layer?.actions = ["contents": NSNull()]      // kare değişirken geçiş animasyonu yok
    }

    required init?(coder: NSCoder) { fatalError() }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    func setImage(_ image: CGImage) {
        layer?.contents = image
    }

    // ───────────── Tıklama / sürükleme ─────────────

    override func mouseDown(with event: NSEvent) {
        guard let window else { return }
        dragStart = NSEvent.mouseLocation
        windowStart = window.frame.origin
        dragging = false
    }

    override func mouseDragged(with event: NSEvent) {
        guard let window, let dragStart, let windowStart else { return }
        let now = NSEvent.mouseLocation
        let dx = now.x - dragStart.x, dy = now.y - dragStart.y
        if !dragging {
            guard abs(dx) > PenguinView.dragThreshold || abs(dy) > PenguinView.dragThreshold else { return }
            dragging = true
            owner?.onDragStart?()
        }
        window.setFrameOrigin(NSPoint(x: windowStart.x + dx, y: windowStart.y + dy))
    }

    override func mouseUp(with event: NSEvent) {
        if dragging { owner?.onDragEnd?() } else { owner?.onClick?() }
        dragStart = nil
        windowStart = nil
        dragging = false
    }

    // Sağ tık da aynı menüyü açar.
    override func rightMouseDown(with event: NSEvent) {
        owner?.onClick?()
    }
}
