import AppKit

/// Penguenin durum makinesi (Windows sürümüyle aynı). Penguen kendi kendine YÜRÜMEZ.
///
///   Uyuyor ──(tıklama / 10-20 dk sonra)──► Oturuyor
///   Oturuyor ──(1 dk etkileşim yok)──► Eğleniyor (11 animasyondan biri, birkaç sn) ──► Oturuyor
///   Oturuyor ──(2 dk etkileşim yok)──► Uyuyor
///   Herhangi ──(tıklama)──► Mutlu (bir kez zıplar) ──► Oturuyor
///   İş yapıyor (arama vb.) ──► yerinde paytaklama ──(bitti)──► Mutlu ──► Oturuyor
///
/// Tek bir animasyon timer'ı (8 FPS) vardır. Uyurken o timer DURUR; uyandırmayı
/// tek seferlik uzun aralıklı ayrı bir timer yapar → uyurken CPU %0.
final class PenguinBrain {
    private enum State { case sitting, happy, sleeping, working, fun }
    private enum Fun: CaseIterable { case music, read, code, kiss, friend, wander, dance, sneeze, fish, gum, juggle }

    private static let fps = 8.0
    private static let sleepAfter: TimeInterval = 2 * 60      // 2 dk etkileşim yok → uyku
    private static let funAfter: TimeInterval = 60            // 1 dk etkileşim yok → bir eğlence animasyonu
    private static let wakeRange: ClosedRange<TimeInterval> = (10 * 60)...(20 * 60)
    private static let fallAsleepTicks = 4 * 8                // uykuya dalarken ~4 sn Zzz, sonra timer durur

    private static let idleSequence = [0, 1, 2, 1]            // nefes alma

    private static func rep(_ seq: [Int], _ times: Int) -> [Int] { Array([[Int]](repeating: seq, count: times).joined()) }

    /// Eğlence animasyonları: sprite satırı, kare sırası, her kare kaç tick (8 tick = 1 sn).
    /// Kare −1 = düz oturan kare. Hepsi penguenin kendi karesinin içinde oynar; pencere kıpırdamaz.
    private static let funTable: [Fun: (anim: Anim, frames: [Int], ticks: Int)] = [
        .music: (.music, rep([0, 1, 2, 3], 5), 3),
        .read: (.read, [0, 1, 0, 1, 0, 3, 0, 1, 2, 2, 0, 1, 0, 1, 3, 0], 4),
        .code: (.code, [0, 0, 0, 1, 1, 1] + rep([2, 3], 9), 2),
        .kiss: (.kiss, [0, 0, 1, 2, 3, 3, 0, 0, 1, 2, 3, 3], 3),
        .friend: (.friend, [0, 0, 1, 1, 1, 2, 3, 2, 3, 2, 3, 1, 1, 0, 0], 4),
        .wander: (.wander, [-1, 0, 1, 2, 3, 3, 3, 2, 1, 0, -1, -1, 4, 5, 6, 7, 7, 7, 6, 5, 4, -1], 3),
        .dance: (.dance, rep([0, 1, 2, 3], 4), 3),
        .sneeze: (.sneeze, [-1, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 3, 3, -1], 3),
        .fish: (.fish, [0, 0, 0, 0, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3], 3),
        .gum: (.gum, [-1, 0, 0, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3], 3),
        .juggle: (.juggle, rep([0, 1, 2, 3, 4, 5], 4), 2),
    ]

    private let window: PenguinWindow
    private var sprites: Sprites { window.sprites }

    private var animTimer: Timer?
    private var wakeTimer: Timer?

    private var state: State = .sitting
    private var tick = 0
    private var stillSince = Date()
    private var blinkTicks = 0

    private var fun: Fun = .music
    private var lastFun: Fun?
    private var funDone = false
    private var working = false

    init(window: PenguinWindow) {
        self.window = window
    }

    func start() { wakeUp() }

    /// Penguen gizlenince: tüm timer'lar durur (CPU %0).
    func pause() {
        stopAnim()
        stopWake()
    }

    func resume() { wakeUp() }

    // ───────────── Dışarıdan gelen olaylar ─────────────

    func onClick() {
        if state == .sleeping { wakeUp() }
        enter(.happy)
    }

    /// Kullanıcı penguene dokundu (sürükleme başlıyor): eğlenceyi bırak, yerine dön.
    func interrupt() {
        if state == .fun { enter(.sitting) }
        if state == .sleeping { wakeUp() }
    }

    func onDragEnd() {
        if state == .sitting { stillSince = Date() }  // taşındı → uyku sayacı baştan
        funDone = false
    }

    /// Bir iş (arama, tarama…) başladı/bitti. Çalışırken yerinde paytaklar, bitince zıplar.
    func setWorking(_ value: Bool) {
        guard value != working else { return }
        working = value
        if value {
            stopWake()
            enter(.working)
            startAnim()
        } else if state == .working {
            enter(.happy)
        }
    }

    // ───────────── Timer'lar ─────────────

    private func startAnim() {
        guard animTimer == nil else { return }
        let t = Timer(timeInterval: 1 / PenguinBrain.fps, repeats: true) { [weak self] _ in self?.onTick() }
        t.tolerance = 0.02
        RunLoop.main.add(t, forMode: .common)   // sürüklerken / menü açıkken de oynasın
        animTimer = t
    }

    private func stopAnim() {
        animTimer?.invalidate()
        animTimer = nil
    }

    private func stopWake() {
        wakeTimer?.invalidate()
        wakeTimer = nil
    }

    // ───────────── Durumlar ─────────────

    private func wakeUp() {
        stopWake()
        enter(working ? .working : .sitting)
        startAnim()
    }

    private func enter(_ s: State) {
        state = s
        tick = 0
        if s == .sitting {
            stillSince = Date()
            funDone = false   // yeni sessiz dönem: 1 dk sonra yine bir eğlence
        }
        render()
    }

    private func onTick() {
        tick += 1
        switch state {
        case .sitting: tickSitting()
        case .happy: tickHappy()
        case .sleeping: tickSleeping()
        case .fun: tickFun()
        case .working: render()
        }
    }

    private func tickSitting() {
        let still = Date().timeIntervalSince(stillSince)
        if still >= PenguinBrain.sleepAfter { enter(.sleeping); return }
        if !funDone && still >= PenguinBrain.funAfter { startFun(); return }

        // Ara sıra göz kırp.
        if blinkTicks > 0 { blinkTicks -= 1 }
        else if Int.random(in: 0..<30) == 0 { blinkTicks = 2 }
        render()
    }

    private func tickHappy() {
        // Her kare 2 tick, bir kez zıpla, sonra otur.
        if tick >= Sprites.frameCount(.happy) * 2 {
            enter(working ? .working : .sitting)
            return
        }
        render()
    }

    private func tickSleeping() {
        if tick >= PenguinBrain.fallAsleepTicks {
            // Uykuya daldı: kareyi dondur, animasyon timer'ını durdur → CPU %0.
            window.draw(sprites.frame(.sleep, 1))
            stopAnim()
            let t = Timer(timeInterval: .random(in: PenguinBrain.wakeRange), repeats: false) { [weak self] _ in
                self?.wakeUp()
            }
            t.tolerance = 60   // sistem uyanmayı diğer işlerle birleştirebilsin (enerji tasarrufu)
            RunLoop.main.add(t, forMode: .common)
            wakeTimer = t
            return
        }
        render()
    }

    // ───────────── Eğlence animasyonları ─────────────

    private func startFun() {
        funDone = true
        let choices = Fun.allCases.filter { $0 != lastFun }   // art arda aynısı olmasın
        fun = choices.randomElement()!
        lastFun = fun
        // Uyku sayacı sıfırlanmaz: eğlence bitince ~1 dk sonra uyur.
        state = .fun
        tick = 0
        render()
    }

    private func tickFun() {
        let entry = PenguinBrain.funTable[fun]!
        if tick >= entry.frames.count * entry.ticks {
            // Oturmaya dön ama uyku sayacını sıfırlama (2. dakikada uyusun).
            state = .sitting
            tick = 0
        }
        render()
    }

    private func render() {
        let image: CGImage
        switch state {
        case .sitting:
            image = sprites.frame(.idle, blinkTicks > 0 ? 3 : PenguinBrain.idleSequence[(tick / 3) % PenguinBrain.idleSequence.count])
        case .happy:
            image = sprites.frame(.happy, (tick / 2) % Sprites.frameCount(.happy))
        case .working:
            image = sprites.frame(.walk, tick % Sprites.frameCount(.walk))
        case .fun:
            let entry = PenguinBrain.funTable[fun]!
            let f = entry.frames[min(tick / entry.ticks, entry.frames.count - 1)]
            image = f < 0 ? sprites.frame(.idle, 0) : sprites.frame(entry.anim, f)
        case .sleeping:
            image = sprites.frame(.sleep, (tick / 4) % Sprites.frameCount(.sleep))
        }
        window.draw(image)
    }
}
