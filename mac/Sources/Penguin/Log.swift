import Foundation

/// ~/Library/Application Support/Penguin/log.txt — silinenler ve önemli olaylar.
/// Dosya sembolik bağlantıysa yazılmaz (O_NOFOLLOW): log başka bir dosyanın üstüne yazdırılamaz.
enum Log {
    static var directory: String { SafetyGuard.library + "/Application Support/Penguin" }
    static var path: String { directory + "/log.txt" }

    private static let queue = DispatchQueue(label: "penguin.log")
    private static let maxSize: off_t = 1_000_000   // 1 MB'ı geçince baştan başlar

    static func write(_ line: String) {
        let stamp: String = {
            let f = DateFormatter()
            f.locale = Locale(identifier: "en_US_POSIX")
            f.dateFormat = "yyyy-MM-dd HH:mm:ss"
            return f.string(from: Date())
        }()
        let text = "\(stamp)  \(line)\n"
        queue.sync {
            try? FileManager.default.createDirectory(atPath: directory, withIntermediateDirectories: true)
            guard !SafetyGuard.hasSymlink(directory) else { return }
            // O_TRUNC KULLANILMAZ: kısaltma ancak dosyanın gerçekten bizim log'umuz olduğu
            // doğrulandıktan sonra yapılır (yoksa hard link ile başka bir dosya boşaltılabilirdi).
            let fd = open(path, O_WRONLY | O_CREAT | O_NOFOLLOW | O_APPEND, 0o600)
            guard fd >= 0 else { return }
            defer { close(fd) }
            // Hard link tuzağına karşı: tek bağlantılı normal dosya olmalı.
            var fst = stat()
            guard fstat(fd, &fst) == 0, (fst.st_mode & S_IFMT) == S_IFREG, fst.st_nlink == 1 else { return }
            if fst.st_size > maxSize { ftruncate(fd, 0) }
            _ = text.withCString { Darwin.write(fd, $0, strlen($0)) }
        }
    }
}
