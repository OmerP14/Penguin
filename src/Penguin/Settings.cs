using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Penguin;

/// <summary>
/// Kullanıcı ayarları: %APPDATA%\Penguin\settings.json. Bozuk/eksik dosyada varsayılanlar kullanılır.
/// Eski adla (%APPDATA%\Pati) kalmış ayarlar ilk açılışta buraya taşınır.
/// </summary>
internal sealed class Settings
{
    /// <summary>Arayüz dili: "auto" (Windows diline göre), "tr", "en".</summary>
    public string Language { get; set; } = "auto";

    /// <summary>İlk açılış selamı gösterildi mi?</summary>
    public bool Welcomed { get; set; }

    /// <summary>Penguenin konuşma balonları ("1,2 GB temizledim!").</summary>
    public bool SpeechBubbles { get; set; } = true;

    /// <summary>Windows açılınca penguen de başlasın (HKCU\...\Run).</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>Penguen boyutu: 1 küçük, 2 orta, 3 büyük (piksel-art katı).</summary>
    public int PenguinSize { get; set; } = 2;

    /// <summary>Sürüklendiği yeri hatırla.</summary>
    public bool RememberPosition { get; set; } = true;
    public int? PositionX { get; set; }
    public int? PositionY { get; set; }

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

    /// <summary>Açılışta (günde en fazla 1 kez) Penguin'in yeni sürümüne bak; varsa sor.</summary>
    public bool AutoUpdate { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Penguin");

    private static string OldFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pati");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    /// <summary>Eski adla (Pati) kalmış ayar/log/pil geçmişi/yedek klasörünü bir kez yeni ada taşır.</summary>
    public static void MigrateOldFolder()
    {
        try
        {
            if (Directory.Exists(OldFolder) && !Directory.Exists(Folder))
                Directory.Move(OldFolder, Folder);

            // Eski adla kalmış "Windows ile başlat" kaydını kaldır (yenisi ayardan yazılır).
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            run?.DeleteValue("Pati", throwOnMissingValue: false);
        }
        catch { /* taşınamadı: yeni klasörle devam */ }
    }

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

    // ───────────── Windows ile başlat ─────────────

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Penguin";

    /// <summary>HKCU Run kaydını ayara göre yazar/siler (yönetici izni gerekmez).</summary>
    public void ApplyStartWithWindows()
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (StartWithWindows && Environment.ProcessPath is { } exe)
                run.SetValue(RunName, $"\"{exe}\"");
            else
                run.DeleteValue(RunName, throwOnMissingValue: false);
        }
        catch { }
    }
}

// Kaynak üretimli JSON: yansıma kullanmaz → daha az RAM, daha hızlı açılış. NuGet gerekmez.
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
internal partial class SettingsJson : JsonSerializerContext { }
