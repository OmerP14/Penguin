import AppKit

/// "Ekran görüntülerini panoya al": Cmd+Shift+3/4/5 ile alınan görüntü dosyaya kaydedilince
/// aynı görüntü panoya da konur (Cmd+V ile hemen yapıştırılır).
///
/// Ekran görüntüsü klasörü (macOS ayarı; varsayılan Masaüstü) dosya sistemi olayıyla izlenir:
/// klasör değişmedikçe hiçbir şey çalışmaz (CPU %0, tarama yok). Yeni dosyanın gerçekten bir ekran
/// görüntüsü olduğu macOS'un dosyaya koyduğu işaretten (kMDItemIsScreenCapture) anlaşılır;
/// başka resimlere dokunulmaz.
final class ScreenshotCopier {
    private var source: DispatchSourceFileSystemObject?
    private var folder = ""
    private var known = Set<String>()
    private var pending: DispatchWorkItem?

    var isRunning: Bool { source != nil }

    /// macOS'un ekran görüntüsü klasörü.
    static var screenshotFolder: String {
        let custom = UserDefaults(suiteName: "com.apple.screencapture")?.string(forKey: "location")
        let path = (custom.map { ($0 as NSString).expandingTildeInPath }) ?? (NSHomeDirectory() + "/Desktop")
        var isDir: ObjCBool = false
        return FileManager.default.fileExists(atPath: path, isDirectory: &isDir) && isDir.boolValue ? path : NSHomeDirectory() + "/Desktop"
    }

    func start() {
        guard source == nil else { return }
        folder = ScreenshotCopier.screenshotFolder
        let fd = open(folder, O_EVTONLY)
        guard fd >= 0 else { return }
        known = Set((try? FileManager.default.contentsOfDirectory(atPath: folder)) ?? [])
        let s = DispatchSource.makeFileSystemObjectSource(fileDescriptor: fd, eventMask: .write, queue: .main)
        s.setEventHandler { [weak self] in self?.folderChanged() }
        s.setCancelHandler { close(fd) }
        s.resume()
        source = s
    }

    func stop() {
        pending?.cancel()
        pending = nil
        source?.cancel()
        source = nil
        known = []
    }

    /// macOS önce gizli bir dosyaya yazıp sonra adlandırır: kısa bir süre bekleyip bak.
    private func folderChanged() {
        pending?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.scan() }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4, execute: work)
    }

    private func scan() {
        let names = Set((try? FileManager.default.contentsOfDirectory(atPath: folder)) ?? [])
        let new = names.subtracting(known)
        known = names
        for name in new where !name.hasPrefix(".") {
            let ext = (name as NSString).pathExtension.lowercased()
            guard ["png", "jpg", "jpeg", "heic", "tiff", "pdf"].contains(ext) else { continue }
            let path = folder + "/" + name
            guard ScreenshotCopier.isScreenCapture(path), !SafetyGuard.hasSymlink(path),
                  let attrs = try? FileManager.default.attributesOfItem(atPath: path),
                  let created = attrs[.creationDate] as? Date, Date().timeIntervalSince(created) < 120,
                  let image = NSImage(contentsOfFile: path) else { continue }
            let pb = NSPasteboard.general
            pb.clearContents()
            pb.writeObjects([image])
        }
    }

    /// macOS'un ekran görüntülerine koyduğu işaret (genişletilmiş öznitelik).
    static func isScreenCapture(_ path: String) -> Bool {
        getxattr(path, "com.apple.metadata:kMDItemIsScreenCapture", nil, 0, 0, XATTR_NOFOLLOW) > 0
    }
}
