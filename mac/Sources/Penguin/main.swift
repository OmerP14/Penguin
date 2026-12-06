import AppKit

// Penguin (Mac) — giriş noktası.
// Dock'ta ve Cmd+Tab'da görünmez (Info.plist: LSUIElement; burada da .accessory).
let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
