import AppKit
import ApplicationServices

/// "Seçtiğim metni otomatik kopyala": fareyle sürükleyerek ya da çift/üç tıklayarak metin seçince
/// seçili metin panoya alınır.
///
/// Seçili metin önce macOS'un Erişilebilirlik arayüzünden (AXSelectedText) doğrudan OKUNUR. Seçimi
/// duyurmayan uygulamalarda (bazı Chrome/Electron sayfaları) odak bir metin alanındaysa Cmd+C gönderilir;
/// Mac'te Cmd+C terminalde de sadece kopyalar. Bunun için macOS'un Erişilebilirlik izni gerekir (bir kez sorulur).
///
/// Kaynak: sadece fare bırakma olaylarını dinleyen sistem izleyicisi (olay yoksa CPU %0). Şifre
/// alanları, Penguin'in kendi pencereleri ve Cmd/Ctrl/Option/Shift basılıyken çalışmaz.
final class SelectionCopier {
    private var monitor: Any?
    private var downAt: NSPoint?

    var isRunning: Bool { monitor != nil }

    static var trusted: Bool { AXIsProcessTrusted() }

    /// macOS'un Erişilebilirlik izni penceresini açar (izin verilmemişse).
    static func requestTrust() {
        let key = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
        _ = AXIsProcessTrustedWithOptions([key: true] as CFDictionary)
    }

    func start() {
        guard monitor == nil else { return }
        monitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .leftMouseUp]) { [weak self] e in
            self?.handle(e)
        }
    }

    func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        downAt = nil
    }

    private func handle(_ e: NSEvent) {
        if e.type == .leftMouseDown {
            downAt = NSEvent.mouseLocation
            return
        }
        guard let start = downAt else { return }
        downAt = nil
        if !e.modifierFlags.intersection([.command, .control, .option, .shift]).isEmpty { return }
        let now = NSEvent.mouseLocation
        let dragged = hypot(now.x - start.x, now.y - start.y) > 4
        guard dragged || e.clickCount >= 2 else { return }
        // Uygulama seçimi güncellesin diye çok kısa bekle.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) { SelectionCopier.copySelection() }
    }

    /// Tanı: her denemenin sonucunu log'a yazar (sorun ararken açılır; normalde kapalı).
    static var diagnostics = false
    private static func note(_ s: String) { if diagnostics { Log.write("Metin kopyala: " + s) } }

    /// Seçili metni duyurmayan uygulamalara (Chrome, VS Code ve diğer Electron uygulamaları) erişilebilirliği
    /// açmaları söylenen uygulamalar (her uygulamaya bir kez).
    private static var enabledPids = Set<pid_t>()

    private static let textRoles: Set<String> = [kAXTextAreaRole as String, kAXTextFieldRole as String,
                                                 kAXStaticTextRole as String, "AXWebArea", kAXComboBoxRole as String]

    private static func copySelection() {
        guard trusted else { note("Erişilebilirlik izni yok"); return }
        guard let front = NSWorkspace.shared.frontmostApplication else { return }
        let pid = front.processIdentifier
        if pid == ProcessInfo.processInfo.processIdentifier { return }
        let appName = front.localizedName ?? "?"

        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 0.3)   // yanıt vermeyen uygulama Penguin'i bekletmesin
        if enabledPids.insert(pid).inserted {
            // Chromium / Electron: erişilebilirlik ağacını aç (zararsız; ekran okuyucuların yaptığı).
            AXUIElementSetAttributeValue(app, "AXManualAccessibility" as CFString, kCFBooleanTrue)
        }

        var focusedRef: CFTypeRef?
        var err = AXUIElementCopyAttributeValue(app, kAXFocusedUIElementAttribute as CFString, &focusedRef)
        if err != .success {
            let system = AXUIElementCreateSystemWide()
            AXUIElementSetMessagingTimeout(system, 0.3)
            err = AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &focusedRef)
        }
        guard err == .success, let focusedRef, CFGetTypeID(focusedRef) == AXUIElementGetTypeID() else {
            note("\(appName): odaktaki öğe okunamadı (\(err.rawValue))")
            return
        }
        let element = focusedRef as! AXUIElement
        AXUIElementSetMessagingTimeout(element, 0.3)

        var roleRef: CFTypeRef?, subroleRef: CFTypeRef?
        AXUIElementCopyAttributeValue(element, kAXRoleAttribute as CFString, &roleRef)
        AXUIElementCopyAttributeValue(element, kAXSubroleAttribute as CFString, &subroleRef)
        let role = roleRef as? String ?? "", subrole = subroleRef as? String ?? ""
        // Şifre alanı: asla.
        if subrole == (kAXSecureTextFieldSubrole as String) { return }

        var selected: CFTypeRef?
        if AXUIElementCopyAttributeValue(element, kAXSelectedTextAttribute as CFString, &selected) == .success,
           let text = selected as? String, !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            guard text.count <= 1_000_000 else { return }
            let pb = NSPasteboard.general
            if pb.string(forType: .string) != text {
                pb.clearContents()
                pb.setString(text, forType: .string)
            }
            note("\(appName): kopyalandı (\(role), \(text.count) karakter)")
            return
        }

        // Uygulama seçimi duyurmuyor ama odak bir metin alanında: Cmd+C gönder (Mac'te Cmd+C terminalde de
        // sadece kopyalar). Metin dışı yerlerde (Finder listesi, pencere sürükleme) asla gönderilmez.
        guard textRoles.contains(role) else {
            note("\(appName): metin alanı değil (\(role))")
            return
        }
        sendCopy()
        note("\(appName): seçim okunamadı, Cmd+C gönderildi (\(role))")
    }

    /// Cmd+C (sadece kopyala tuşu; başka hiçbir tuş yok).
    private static func sendCopy() {
        let src = CGEventSource(stateID: .combinedSessionState)
        let c: CGKeyCode = 8   // "C"
        guard let down = CGEvent(keyboardEventSource: src, virtualKey: c, keyDown: true),
              let up = CGEvent(keyboardEventSource: src, virtualKey: c, keyDown: false) else { return }
        down.flags = .maskCommand
        up.flags = .maskCommand
        down.post(tap: .cghidEventTap)
        up.post(tap: .cghidEventTap)
    }
}
