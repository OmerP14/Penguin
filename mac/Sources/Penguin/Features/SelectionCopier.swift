import AppKit
import ApplicationServices

/// "Seçtiğim metni otomatik kopyala": fareyle sürükleyerek ya da çift/üç tıklayarak metin seçince
/// seçili metin panoya alınır.
///
/// Windows'tan farkı: Cmd+C GÖNDERİLMEZ. Seçili metin macOS'un Erişilebilirlik arayüzünden
/// (AXSelectedText) doğrudan OKUNUR — bu yüzden terminallerde de güvenlidir, hiçbir tuşa basılmaz.
/// Bunun için macOS'un Erişilebilirlik izni gerekir (bir kez sorulur).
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

    private static func copySelection() {
        guard trusted else { return }
        if NSWorkspace.shared.frontmostApplication?.processIdentifier == ProcessInfo.processInfo.processIdentifier { return }
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, 0.3)   // yanıt vermeyen uygulama Penguin'i bekletmesin
        var focused: CFTypeRef?
        guard AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &focused) == .success,
              let focused, CFGetTypeID(focused) == AXUIElementGetTypeID() else { return }
        let element = focused as! AXUIElement
        AXUIElementSetMessagingTimeout(element, 0.3)

        // Şifre alanı: asla.
        var subrole: CFTypeRef?
        if AXUIElementCopyAttributeValue(element, kAXSubroleAttribute as CFString, &subrole) == .success,
           (subrole as? String) == (kAXSecureTextFieldSubrole as String) { return }

        var selected: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, kAXSelectedTextAttribute as CFString, &selected) == .success,
              let text = selected as? String,
              !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, text.count <= 1_000_000 else { return }
        let pb = NSPasteboard.general
        if pb.string(forType: .string) == text { return }
        pb.clearContents()
        pb.setString(text, forType: .string)
    }
}
