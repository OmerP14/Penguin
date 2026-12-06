import AppKit

/// Tek bir sprite karesini piksel bozulmadan (nearest) gösteren küçük görünüm. Pencerelerde kullanılır.
final class SpriteView: NSView {
    init(image: CGImage, size: CGFloat) {
        super.init(frame: NSRect(x: 0, y: 0, width: size, height: size))
        wantsLayer = true
        layer?.magnificationFilter = .nearest
        layer?.contentsGravity = .resizeAspect
        layer?.actions = ["contents": NSNull()]
        layer?.contents = image
        translatesAutoresizingMaskIntoConstraints = false
        widthAnchor.constraint(equalToConstant: size).isActive = true
        heightAnchor.constraint(equalToConstant: size).isActive = true
    }

    required init?(coder: NSCoder) { fatalError() }

    var image: CGImage? {
        get { layer?.contents as! CGImage? }
        set { layer?.contents = newValue }
    }
}
