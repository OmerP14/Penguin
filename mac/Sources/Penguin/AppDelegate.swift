import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var sprites: Sprites!
    private var window: PenguinWindow!

    func applicationDidFinishLaunching(_ notification: Notification) {
        guard let loaded = Sprites(scale: 2) else {
            let alert = NSAlert()
            alert.messageText = "Penguin"
            alert.informativeText = "Sprite sheet bulunamadı: penguin.png"
            alert.runModal()
            NSApp.terminate(nil)
            return
        }
        sprites = loaded
        window = PenguinWindow(sprites: sprites)
        window.show(sprites.frame(.idle, 0))
    }
}
