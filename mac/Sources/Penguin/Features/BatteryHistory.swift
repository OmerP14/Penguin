import Foundation

/// Pil geçmişi: ~/Library/Application Support/Penguin/battery-history.json (Windows'taki pil-gecmisi.json'un aynısı).
/// İki okuma arasındaki hızdan şarj süresi ve kalan kullanım süresi TAHMİN edilir.
/// Birden çok pili olan cihazlarda (AirPods: sol/sağ/kutu) her pil ayrı tutulur.
enum BatteryHistory {
    struct Reading: Codable {
        let at: Date
        let percent: Double
        let charging: Bool
    }

    private static let maxPerDevice = 60
    private static let keep: TimeInterval = 10 * 86400
    private static let queue = DispatchQueue(label: "penguin.battery-history")

    static var path: String { Log.directory + "/battery-history.json" }

    /// Cihazın bir pilinin geçmiş anahtarı.
    static func key(_ d: DeviceBatteryInfo, _ part: DeviceBatteryInfo.Part) -> String {
        part.label.isEmpty ? d.name : d.name + " · " + part.label
    }

    static func load() -> [String: [Reading]] {
        guard !SafetyGuard.hasSymlink(path), let data = FileManager.default.contents(atPath: path),
              let all = try? JSONDecoder().decode([String: [Reading]].self, from: data) else { return [:] }
        return all
    }

    /// Yeni okumaları ekler, kaydeder ve tüm geçmişi döndürür.
    @discardableResult
    static func record(_ devices: [DeviceBatteryInfo]) -> [String: [Reading]] {
        queue.sync {
            var all = load()
            let now = Date()
            for d in devices {
                for part in d.parts {
                    let k = key(d, part)
                    var list = all[k] ?? []
                    list.append(Reading(at: now, percent: Double(part.percent), charging: d.charging))
                    list.removeAll { now.timeIntervalSince($0.at) > keep }
                    if list.count > maxPerDevice { list.removeFirst(list.count - maxPerDevice) }
                    all[k] = list
                }
            }
            let fm = FileManager.default
            try? fm.createDirectory(atPath: Log.directory, withIntermediateDirectories: true)
            if !SafetyGuard.hasSymlink(Log.directory), let data = try? JSONEncoder().encode(all) {
                if let type = try? fm.attributesOfItem(atPath: path)[.type] as? FileAttributeType, type == .typeSymbolicLink {
                    try? fm.removeItem(atPath: path)
                }
                try? data.write(to: URL(fileURLWithPath: path), options: .atomic)
            }
            return all
        }
    }

    /// Cihaz için tahmin cümlesi (en düşük pili esas alınır); yeterli veri yoksa nil ya da "ölçüyorum".
    static func estimate(_ d: DeviceBatteryInfo, _ all: [String: [Reading]]) -> String? {
        guard let part = d.parts.min(by: { $0.percent < $1.percent }),
              let list = all[key(d, part)], let last = list.last else { return nil }
        let pct = Double(part.percent)

        // Şu anki kesintisiz durumun (hep şarjda / hep pilde) en eski okumasını bul.
        var i = list.count - 1
        while i > 0 {
            let prev = list[i - 1]
            if prev.charging != last.charging { break }
            let monotonic = last.charging ? prev.percent <= list[i].percent : prev.percent >= list[i].percent
            if !monotonic { break }
            i -= 1
        }
        let first = list[i]
        let hours = last.at.timeIntervalSince(first.at) / 3600
        let delta = abs(last.percent - first.percent)

        if d.charging {
            if pct >= 99.5 { return L.t("Dolu; kabloyu çıkarabilirsin.", "Full; you can unplug it.") }
            if pct >= 98.5 { return L.t("Neredeyse doldu; birkaç dakika içinde tamamlanır.", "Almost full; done in a few minutes.") }
            if hours < 1.0 / 60 || delta < 0.75 {
                return L.t("Şarj hızını ölçüyorum; birkaç dakika içinde tahmin ederim.", "Measuring the charge speed; I'll estimate in a few minutes.")
            }
            let perHour = delta / hours
            // Lityum piller %80'den sonra yavaşlar: o kısmı 1,5 kat yavaş say.
            let toEighty = max(0, 80 - pct) / perHour
            let rest = (100 - max(pct, 80)) / perHour * 1.5
            let eta = (toEighty + rest) * 3600
            if eta > 24 * 3600 { return L.t("Çok yavaş şarj oluyor; kabloyu ya da adaptörü kontrol et.", "Charging very slowly; check the cable or adapter.") }
            let f = DateFormatter()
            f.dateFormat = "HH:mm"
            let at = f.string(from: Date().addingTimeInterval(eta))
            return L.t("Tahminen \(duration(eta)) içinde dolar (\(at) civarı).", "Should be full in about \(duration(eta)) (around \(at)).")
        }

        // Boşalma yavaştır: en az 1 saatlik veri gerekir (penguen 30 dakikada bir sessizce kaydeder).
        if hours < 1 || delta < 0.75 {
            return L.t("Ne kadar yeteceğini birkaç saatlik kullanımdan sonra söyleyebilirim.", "I can tell how long it lasts after a few hours of use.")
        }
        let left = pct / (delta / hours) * 3600
        return L.t("Bu kullanımla yaklaşık \(duration(left)) yeter.", "At this rate it lasts about \(duration(left)).")
    }

    private static func duration(_ seconds: TimeInterval) -> String {
        let minutes = seconds / 60
        switch minutes {
        case ..<2: return L.t("birkaç dakika", "a few minutes")
        case ..<60:
            let m = Int((minutes / 5).rounded() * 5)
            return L.t("\(m) dk", "\(m) min")
        case ..<(24 * 60):
            let h = Int(minutes / 60), m = Int(minutes) % 60
            if m >= 15 && h < 10 {
                let q = Int((Double(m) / 15).rounded() * 15)
                return L.t("\(h) sa \(q) dk", "\(h) h \(q) min")
            }
            return L.t("\(Int((minutes / 60).rounded())) saat", "\(Int((minutes / 60).rounded())) hours")
        default:
            return L.t("\(Int((minutes / 1440).rounded())) gün", "\(Int((minutes / 1440).rounded())) days")
        }
    }
}
