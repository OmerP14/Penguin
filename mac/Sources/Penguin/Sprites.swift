import AppKit

/// Sprite sheet'teki satırlar (yukarıdan aşağı) — Windows sürümüyle aynı düzen.
enum Anim: Int, CaseIterable {
    case idle = 0, walk, sleep, happy, music, read, code, kiss, friend, wander, dance, sneeze, fish, gum, juggle
}

/// penguin.png sprite sheet'ini açılışta bir kez yükler ve kareleri keser.
/// Kareler ana resmin parçalarıdır (`cropping`): ek piksel kopyası yok.
/// Izgara: 40×40 px kareler.
final class Sprites {
    static let frameSize = 40

    /// Her animasyonun kare sayısı (Anim sırasıyla).
    private static let frameCounts = [4, 4, 2, 4, 4, 4, 4, 4, 4, 8, 4, 4, 4, 4, 6]

    let scale: Int
    var size: CGFloat { CGFloat(Sprites.frameSize * scale) }

    private let frames: [[CGImage]]   // [anim][kare]

    static func frameCount(_ anim: Anim) -> Int { frameCounts[anim.rawValue] }

    init?(scale: Int) {
        self.scale = scale
        guard let url = Bundle.main.url(forResource: "penguin", withExtension: "png"),
              let source = CGImageSourceCreateWithURL(url as CFURL, nil),
              let sheet = CGImageSourceCreateImageAtIndex(source, 0, nil)
        else { return nil }

        let fs = Sprites.frameSize
        var all: [[CGImage]] = []
        for (row, count) in Sprites.frameCounts.enumerated() {
            var rowFrames: [CGImage] = []
            for col in 0..<count {
                let rect = CGRect(x: col * fs, y: row * fs, width: fs, height: fs)
                guard let frame = sheet.cropping(to: rect) else { return nil }
                rowFrames.append(frame)
            }
            all.append(rowFrames)
        }
        frames = all
    }

    func frame(_ anim: Anim, _ index: Int) -> CGImage {
        frames[anim.rawValue][index]
    }
}
