using System.Globalization;

namespace Penguin;

/// <summary>
/// Dil desteği (Türkçe / English). Her yazı kullanıldığı yerde iki diliyle birlikte durur:
///   L.T("Temizlik", "Cleanup")
/// Böylece bir çeviri eksik kalamaz ve ayrı bir dosyayı senkron tutmak gerekmez.
/// "auto": Windows'un arayüz dili Türkçe ise Türkçe, değilse İngilizce.
/// </summary>
internal static class L
{
    public static bool En { get; private set; }

    public static void Apply(string language)
    {
        En = language switch
        {
            "en" => true,
            "tr" => false,
            _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "tr",
        };
        // Sayı ve tarih biçimi de dile uysun ("1,48 GB" / "1.48 GB"), arka plan işleri dahil.
        // Kod içi karşılaştırmalar Ordinal / Invariant olduğu için Türkçe I/ı kuralı onları etkilemez.
        CultureInfo.CurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentCulture = Culture;
    }

    public static string T(string tr, string en) => En ? en : tr;

    /// <summary>Tarih/ay adları için kültür.</summary>
    public static CultureInfo Culture => En ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo("tr-TR");
}
