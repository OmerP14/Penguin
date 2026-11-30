using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pati;

/// <summary>
/// Kullanıcı ayarları: %APPDATA%\Pati\settings.json. Bozuk/eksik dosyada varsayılanlar kullanılır.
/// </summary>
internal sealed class Settings
{
    /// <summary>Tam ekran video/oyun açılınca penguen gizlensin.</summary>
    public bool HideInFullscreen { get; set; } = true;

    /// <summary>Penguen pencerelerin üstünde dursun (kapalıysa pencerelerin arkasında kalır).</summary>
    public bool AlwaysOnTop { get; set; } = true;

    /// <summary>Şarj süresi / kalan kullanım tahmini (30 dakikada bir sessiz pil kaydı + şarjda 20 sn yenileme).</summary>
    public bool BatteryEstimates { get; set; } = true;

    /// <summary>Fareyle seçilen metni otomatik panoya kopyala.</summary>
    public bool CopyOnSelect { get; set; }

    /// <summary>Yeni ekran görüntülerini otomatik panoya al.</summary>
    public bool CopyScreenshots { get; set; }

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pati");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.Settings) ?? new Settings();
        }
        catch { /* bozuk dosya → varsayılanlar */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
            File.Move(tmp, FilePath, overwrite: true); // yarım yazılmış dosya kalmasın
        }
        catch { /* yazılamadı: bir sonraki açılışta varsayılanlar */ }
    }
}

// Kaynak üretimli JSON: yansıma kullanmaz → daha az RAM, daha hızlı açılış. NuGet gerekmez.
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
internal partial class SettingsJson : JsonSerializerContext { }
