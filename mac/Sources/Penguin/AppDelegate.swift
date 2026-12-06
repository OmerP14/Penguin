import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var window: PenguinWindow!
    private var brain: PenguinBrain!
    private var menu: PenguinMenu!
    private let fullScreen = FullScreenWatcher()

    /// Penguen şu an çalışıyor mu (görünür ve gizlenmemiş). Değilse tüm timer'lar durur.
    private var running = false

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
        menu = PenguinMenu(window: window)

        window.onClick = { [unowned self] in
            brain.onClick()      // zıplar
            menu.popUp()
        }
        window.onDragStart = { [unowned self] in brain.interrupt() }
        window.onDragEnd = { [unowned self] in brain.onDragEnd() }
        menu.onSetHidden = { [unowned self] _ in updateVisibility() }

        // Tam ekran uygulama (oyun, video…) açılınca penguen tamamen durur (CPU %0).
        // Görünmez olmayı macOS anında yapar (.fullScreenNone); bu izleyici timer'ları durdurur.
        fullScreen.screenProvider = { [unowned self] in window.screen }
        fullScreen.onChange = { [unowned self] _ in updateVisibility() }

        // Ekran kilitlenince / uyuyunca pencere görünmez olur → timer'lar durur.
        NotificationCenter.default.addObserver(forName: NSWindow.didChangeOcclusionStateNotification,
                                               object: window, queue: .main) { [unowned self] _ in
            updateRunning()
        }

        fullScreen.check()
        updateVisibility()
    }

    /// Gizle/Göster ve tam ekran durumuna göre pencereyi göster/sakla.
    private func updateVisibility() {
        let visible = !menu.userHidden && !fullScreen.isFullScreen
        if visible { window.show() } else { window.orderOut(nil) }
        updateRunning()
    }

    private func updateRunning() {
        let shouldRun = window.isVisible && window.occlusionState.contains(.visible)
        guard shouldRun != running else { return }
        running = shouldRun
        if shouldRun { brain.resume() } else { brain.pause() }
    }
}
