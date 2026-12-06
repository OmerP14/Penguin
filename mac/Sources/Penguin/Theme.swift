import AppKit

/// Windows sürümüyle aynı renkler (src/Penguin/Theme.cs): gece mavisi zemin, tek vurgu rengi gaga turuncusu.
enum Theme {
    static let night = hex(0x141B2E)     // pencere zemini
    static let ice = hex(0x1C2540)       // yüzeyler
    static let iceHover = hex(0x202A49)  // üzerine gelinen
    static let line = hex(0x283255)      // ayırıcı çizgiler
    static let snow = hex(0xEEF2FA)      // ana yazı
    static let mist = hex(0x8B97B5)      // ikincil yazı
    static let dim = hex(0x56617F)       // pasif yazı
    static let beak = hex(0xF5A623)      // vurgu

    static func hex(_ rgb: Int) -> NSColor {
        NSColor(srgbRed: CGFloat((rgb >> 16) & 0xFF) / 255, green: CGFloat((rgb >> 8) & 0xFF) / 255,
                blue: CGFloat(rgb & 0xFF) / 255, alpha: 1)
    }

    /// Pencereyi koyu temaya alır (başlık çubuğu dahil).
    static func apply(_ window: NSWindow) {
        window.appearance = NSAppearance(named: .darkAqua)
        window.backgroundColor = night
        window.titlebarAppearsTransparent = true
    }
}

/// Windows'taki aç/kapa anahtarı: açıkken turuncu yol + koyu düğme, kapalıyken çerçeveli koyu yol + beyaz düğme.
final class ToggleView: NSControl {
    var isOn: Bool { didSet { needsDisplay = true } }
    var onChange: ((Bool) -> Void)?

    init(isOn: Bool) {
        self.isOn = isOn
        super.init(frame: NSRect(x: 0, y: 0, width: 52, height: 28))
        translatesAutoresizingMaskIntoConstraints = false
        widthAnchor.constraint(equalToConstant: 52).isActive = true
        heightAnchor.constraint(equalToConstant: 28).isActive = true
        setAccessibilityRole(.checkBox)
    }

    required init?(coder: NSCoder) { fatalError() }

    override func draw(_ dirtyRect: NSRect) {
        let h: CGFloat = 22, w: CGFloat = 44
        let track = NSRect(x: (bounds.width - w) / 2, y: (bounds.height - h) / 2, width: w, height: h)
        let path = NSBezierPath(roundedRect: track, xRadius: h / 2, yRadius: h / 2)
        if isOn {
            Theme.beak.setFill(); path.fill()
        } else {
            Theme.ice.setFill(); path.fill()
            Theme.mist.setStroke(); path.lineWidth = 1; path.stroke()
        }
        let pad: CGFloat = 4, knob = h - pad * 2
        let kx = isOn ? track.maxX - pad - knob : track.minX + pad
        (isOn ? Theme.night : Theme.snow).setFill()
        NSBezierPath(ovalIn: NSRect(x: kx, y: track.minY + pad, width: knob, height: knob)).fill()
    }

    override func mouseDown(with event: NSEvent) {
        isOn.toggle()
        setAccessibilityValue(isOn)
        onChange?(isOn)
    }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

/// Windows'taki seçenek grubu: koyu kutu, seçili seçenek turuncu.
final class SegmentedView: NSControl {
    private let options: [String]
    var selected: Int { didSet { needsDisplay = true } }
    var onChange: ((Int) -> Void)?
    private var hover = -1
    private var tracking: NSTrackingArea?

    init(options: [String], selected: Int, width: CGFloat = 270) {
        self.options = options
        self.selected = selected
        super.init(frame: NSRect(x: 0, y: 0, width: width, height: 32))
        translatesAutoresizingMaskIntoConstraints = false
        widthAnchor.constraint(equalToConstant: width).isActive = true
        heightAnchor.constraint(equalToConstant: 32).isActive = true
    }

    required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { true }

    private func segment(_ i: Int) -> NSRect {
        let w = bounds.width / CGFloat(options.count)
        return NSRect(x: CGFloat(i) * w, y: 0, width: w, height: bounds.height)
    }

    override func draw(_ dirtyRect: NSRect) {
        let r: CGFloat = 8
        let all = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: r, yRadius: r)
        Theme.ice.setFill(); all.fill()
        Theme.line.setStroke(); all.lineWidth = 1; all.stroke()
        for (i, title) in options.enumerated() {
            let seg = segment(i).insetBy(dx: 3, dy: 3)
            let on = i == selected
            if on || i == hover {
                (on ? Theme.beak : Theme.iceHover).setFill()
                NSBezierPath(roundedRect: seg, xRadius: r - 2, yRadius: r - 2).fill()
            }
            let style = NSMutableParagraphStyle()
            style.alignment = .center
            style.lineBreakMode = .byTruncatingTail
            let attrs: [NSAttributedString.Key: Any] = [
                .font: NSFont.systemFont(ofSize: 13, weight: on ? .semibold : .regular),
                .foregroundColor: on ? Theme.night : Theme.snow,
                .paragraphStyle: style,
            ]
            let size = (title as NSString).size(withAttributes: attrs)
            (title as NSString).draw(in: NSRect(x: seg.minX, y: seg.midY - size.height / 2, width: seg.width, height: size.height),
                                     withAttributes: attrs)
        }
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let t = NSTrackingArea(rect: bounds, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways], owner: self)
        addTrackingArea(t)
        tracking = t
    }

    private func index(_ event: NSEvent) -> Int {
        let p = convert(event.locationInWindow, from: nil)
        return (0..<options.count).first { segment($0).contains(p) } ?? -1
    }

    override func mouseMoved(with event: NSEvent) {
        let i = index(event)
        if i != hover { hover = i; needsDisplay = true }
    }

    override func mouseExited(with event: NSEvent) { hover = -1; needsDisplay = true }

    override func mouseDown(with event: NSEvent) {
        let i = index(event)
        guard i >= 0, i != selected else { return }
        selected = i
        onChange?(i)
    }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

/// Windows'taki hap biçimli düğme (birincil: turuncu; ikincil: koyu çerçeveli).
final class PillButton: NSControl {
    private let title: String
    private let primary: Bool
    var onClick: (() -> Void)?
    private var pressed = false

    init(_ title: String, primary: Bool = false) {
        self.title = title
        self.primary = primary
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
        widthAnchor.constraint(equalToConstant: 130).isActive = true
        heightAnchor.constraint(equalToConstant: 34).isActive = true
        setAccessibilityRole(.button)
        setAccessibilityLabel(title)
    }

    required init?(coder: NSCoder) { fatalError() }

    override func draw(_ dirtyRect: NSRect) {
        let path = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: bounds.height / 2, yRadius: bounds.height / 2)
        if primary {
            (pressed ? Theme.beak.blended(withFraction: 0.2, of: .black)! : Theme.beak).setFill(); path.fill()
        } else {
            (pressed ? Theme.iceHover : Theme.ice).setFill(); path.fill()
            Theme.line.setStroke(); path.lineWidth = 1; path.stroke()
        }
        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 13, weight: .semibold),
            .foregroundColor: primary ? Theme.night : Theme.snow,
        ]
        let size = (title as NSString).size(withAttributes: attrs)
        (title as NSString).draw(at: NSPoint(x: (bounds.width - size.width) / 2, y: (bounds.height - size.height) / 2), withAttributes: attrs)
    }

    override func mouseDown(with event: NSEvent) { pressed = true; needsDisplay = true }

    override func mouseUp(with event: NSEvent) {
        pressed = false
        needsDisplay = true
        if bounds.contains(convert(event.locationInWindow, from: nil)) { onClick?() }
    }
}
