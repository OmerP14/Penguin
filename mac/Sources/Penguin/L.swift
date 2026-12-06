import Foundation

/// İki dilli yazılar: L.t("Türkçe", "English"). Dil Ayarlar'dan seçilir; "Otomatik" macOS diline bakar.
enum L {
    static var turkish: Bool = systemTurkish

    static var systemTurkish: Bool { Locale.preferredLanguages.first?.hasPrefix("tr") ?? false }

    /// "auto" | "tr" | "en"
    static func apply(_ language: String) {
        turkish = language == "tr" || (language == "auto" && systemTurkish)
    }

    static func t(_ tr: String, _ en: String) -> String { turkish ? tr : en }

    static var locale: Locale { Locale(identifier: turkish ? "tr_TR" : "en_US") }
}
