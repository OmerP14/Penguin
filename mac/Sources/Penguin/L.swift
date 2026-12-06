import Foundation

/// İki dilli yazılar: L.t("Türkçe", "English"). Dil şimdilik sistemden (Türkçe ise Türkçe);
/// Ayarlar'dan seçim Aşama M8'de gelir.
enum L {
    static var turkish: Bool = Locale.preferredLanguages.first?.hasPrefix("tr") ?? false

    static func t(_ tr: String, _ en: String) -> String { turkish ? tr : en }

    static var locale: Locale { Locale(identifier: turkish ? "tr_TR" : "en_US") }
}
