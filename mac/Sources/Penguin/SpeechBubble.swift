import AppKit

/// Penguenin konuşma balonu: penguenin üstünde birkaç saniye görünür, sonra kapanır ve bırakılır.
/// Tıklamaları geçirir (altındaki şeye tıklanabilir). Sürekli çalışan bir şey yok: tek seferlik zamanlayıcı.
final class SpeechBubble: NSPanel {
    private var hideTimer: Timer?
    /// Kapanınca (sahibi balonu bıraksın diye).
    var onDismiss: (() -> Void)?
    private let label = NSTextField(wrappingLabelWithString: "")
    private let bubble = BubbleView()

    init() {
        super.init(contentRect: NSRect(x: 0, y: 0, width: 10, height: 10),
                   styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        isOpaque = false
        backgroundColor = .clear
        hasShadow = true
        ignoresMouseEvents = true
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        label.font = .systemFont(ofSize: 13, weight: .medium)
        label.textColor = .labelColor
        label.alignment = .center
        label.maximumNumberOfLines = 4
        bubble.addSubview(label)
        contentView = bubble
    }

    override var canBecomeKey: Bool { false }

    /// `penguin` penceresinin üstünde (yer yoksa altında) gösterir.
    func say(_ text: String, above penguin: NSWindow) {
        hideTimer?.invalidate()
        level = NSWindow.Level(rawValue: penguin.level.rawValue + 1)
        collectionBehavior = penguin.collectionBehavior

        label.stringValue = text
        let maxWidth: CGFloat = 240
        let fit = label.sizeThatFits(NSSize(width: maxWidth, height: 200))
        let pad: CGFloat = 12, tail = BubbleView.tail
        let w = min(maxWidth, ceil(fit.width)) + pad * 2
        let h = ceil(fit.height) + pad * 2 + tail

        let p = penguin.frame
        let area = (penguin.screen ?? NSScreen.main)?.visibleFrame ?? p
        let below = p.maxY + h > area.maxY
        var x = p.midX - w / 2
        x = min(max(x, area.minX + 4), area.maxX - w - 4)
        let y = below ? p.minY - h : p.maxY - 6
        bubble.tailDown = !below
        bubble.tailX = p.midX - x
        label.frame = NSRect(x: pad, y: (below ? 0 : tail) + pad, width: w - pad * 2, height: ceil(fit.height))
        setFrame(NSRect(x: x, y: y, width: w, height: h), display: true)
        bubble.needsDisplay = true
        orderFrontRegardless()

        let seconds = min(6, max(2.5, 2.5 + Double(text.count) * 0.045))
        hideTimer = Timer.scheduledTimer(withTimeInterval: seconds, repeats: false) { [weak self] _ in self?.dismiss() }
    }

    func dismiss() {
        hideTimer?.invalidate()
        hideTimer = nil
        orderOut(nil)
        onDismiss?()
        onDismiss = nil
    }
}

/// Yuvarlak köşeli balon + penguene bakan küçük kuyruk.
private final class BubbleView: NSView {
    static let tail: CGFloat = 8
    var tailDown = true
    var tailX: CGFloat = 0

    override func draw(_ dirtyRect: NSRect) {
        let t = BubbleView.tail
        let body = tailDown ? NSRect(x: 0, y: t, width: bounds.width, height: bounds.height - t)
                            : NSRect(x: 0, y: 0, width: bounds.width, height: bounds.height - t)
        let path = NSBezierPath(roundedRect: body.insetBy(dx: 0.5, dy: 0.5), xRadius: 12, yRadius: 12)
        let tx = min(max(tailX, 16), bounds.width - 16)
        let tri = NSBezierPath()
        if tailDown {
            tri.move(to: NSPoint(x: tx - 7, y: t + 1)); tri.line(to: NSPoint(x: tx, y: 0)); tri.line(to: NSPoint(x: tx + 7, y: t + 1))
        } else {
            tri.move(to: NSPoint(x: tx - 7, y: bounds.height - t - 1)); tri.line(to: NSPoint(x: tx, y: bounds.height)); tri.line(to: NSPoint(x: tx + 7, y: bounds.height - t - 1))
        }
        tri.close()
        path.append(tri)
        NSColor.windowBackgroundColor.setFill()
        path.fill()
        NSColor.separatorColor.setStroke()
        path.lineWidth = 1
        path.stroke()
    }
}
