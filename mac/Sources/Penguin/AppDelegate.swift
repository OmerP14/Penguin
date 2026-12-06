import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var window: PenguinWindow!
    private var brain: PenguinBrain!

    func applicationDidFinishLaunching(_ notification: Notification) {
        guard let sprites = Sprites(scale: 2) else {
            let alert = NSAlert()
            alert.messageText = "Penguin"
            alert.informativeText = "Sprite sheet bulunamadı: penguin.png"
            alert.runModal()
            NSApp.terminate(nil)
            return
        }
        window = PenguinWindow(sprites: sprites)
        brain = PenguinBrain(window: window)

        window.onClick = { [unowned self] in brain.onClick() }
        window.onDragStart = { [unowned self] in brain.interrupt() }
        window.onDragEnd = { [unowned self] in brain.onDragEnd() }

        brain.start()
        window.show()
    }
}
