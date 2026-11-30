using System.Text.Json;
using System.Text.Json.Serialization;

namespace Penguin.Features;

/// <summary>Bir cihazın bir andaki pil okuması.</summary>
internal sealed record BatteryReading(DateTime At, double Percent, bool Charging);

/// <summary>
/// Pil geçmişi: %APPDATA%\Penguin\pil-gecmisi.json. Sadece pencere açılınca / yenilenince yazılır.
/// İki okuma arasındaki hızdan şarj süresi ve kalan kullanım süresi TAHMİN edilir.
/// </summary>
internal static class BatteryHistory
{
    private const int MaxPerDevice = 60;
    private static readonly TimeSpan Keep = TimeSpan.FromDays(10);

    private static string FilePath => Path.Combine(Settings.Folder, "pil-gecmisi.json");

    public static Dictionary<string, List<BatteryReading>> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize(File.ReadAllText(FilePath), HistoryJson.Default.DictionaryStringListBatteryReading)
                       ?? new();
        }
        catch { }
        return new();
    }

    /// <summary>Yeni okumaları ekler ve kaydeder. Okunamayan (null) cihazlar eklenmez.</summary>
    private static readonly object FileLock = new();

    public static Dictionary<string, List<BatteryReading>> Record(IEnumerable<DeviceBatteryInfo> devices)
    {
        lock (FileLock) return RecordCore(devices);
    }

    private static Dictionary<string, List<BatteryReading>> RecordCore(IEnumerable<DeviceBatteryInfo> devices)
    {
        var all = Load();
        var now = DateTime.Now;
        foreach (var d in devices)
        {
            if ((d.Precise ?? d.Percent) is not double p) continue;
            if (!all.TryGetValue(d.Name, out var list)) all[d.Name] = list = new List<BatteryReading>();
            list.Add(new BatteryReading(now, p, d.Charging));
            list.RemoveAll(r => now - r.At > Keep);
            if (list.Count > MaxPerDevice) list.RemoveRange(0, list.Count - MaxPerDevice);
        }
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(all, HistoryJson.Default.DictionaryStringListBatteryReading));
        }
        catch { }
        return all;
    }

    /// <summary>Cihaz için tahmin cümlesi; yeterli veri yoksa null ya da "ölçüyorum".</summary>
    public static string? Estimate(DeviceBatteryInfo d, Dictionary<string, List<BatteryReading>> all)
    {
        if ((d.Precise ?? d.Percent) is not double pct || !all.TryGetValue(d.Name, out var list) || list.Count == 0)
            return null;

        // Şu anki kesintisiz durumun (hep şarjda / hep pilde) en eski okumasını bul.
        // Şarjdayken yüzde geriye doğru azalmalı (ya da sabit), pildeyken artmalı; bozulduğu yerde zincir biter.
        var last = list[^1];
        int i = list.Count - 1;
        while (i > 0)
        {
            var prev = list[i - 1];
            if (prev.Charging != last.Charging) break;
            bool monotonic = last.Charging ? prev.Percent <= list[i].Percent : prev.Percent >= list[i].Percent;
            if (!monotonic) break;
            i--;
        }
        var first = list[i];
        double hours = (last.At - first.At).TotalHours;
        double delta = Math.Abs(last.Percent - first.Percent);

        if (d.Charging)
        {
            if (pct >= 99.5) return L.T("Dolu; kabloyu çıkarabilirsin.", "Full; you can unplug it.");
            if (pct >= 98.5) return L.T("Neredeyse doldu; birkaç dakika içinde tamamlanır.", "Almost full; done in a few minutes.");
            // Razer 0,4 puan adımla ölçer: ~1 dakika ve 0,75 puanlık değişim yeterli.
            if (hours < 1 / 60.0 || delta < 0.75) return L.T("Şarj hızını ölçüyorum; yaklaşık 1 dakika içinde tahmin ederim.", "Measuring the charge speed; I'll estimate in about a minute.");
            double perHour = delta / hours;
            // Lityum piller %80'den sonra yavaşlar: o kısmı 1,5 kat yavaş say.
            double toEighty = Math.Max(0, 80 - pct) / perHour;
            double rest = (100 - Math.Max(pct, 80)) / perHour * 1.5;
            var eta = TimeSpan.FromHours(toEighty + rest);
            if (eta.TotalHours > 24) return L.T("Çok yavaş şarj oluyor; kablo ya da adaptörü kontrol et.", "Charging very slowly; check the cable or adapter.");
            return L.T($"Tahminen {Duration(eta)} içinde dolar ({DateTime.Now + eta:HH:mm} civarı).", $"Should be full in about {Duration(eta)} (around {DateTime.Now + eta:HH:mm}).");
        }

        // Boşalma yavaştır: en az 1 saatlik veri gerekir (penguen 30 dakikada bir sessizce kaydeder).
        if (hours < 1 || delta < 0.75) return L.T("Ne kadar yeteceğini birkaç saatlik kullanımdan sonra söyleyebilirim.", "I can tell how long it lasts after a few hours of use.");
        double drainPerHour = delta / hours;
        var left = TimeSpan.FromHours(pct / drainPerHour);
        return L.T($"Bu kullanımla yaklaşık {Duration(left)} yeter.", $"At this rate it lasts about {Duration(left)}.");
    }

    private static string Duration(TimeSpan t) => t.TotalMinutes switch
    {
        < 2 => L.T("birkaç dakika", "a few minutes"),
        < 60 => L.T($"{Math.Round(t.TotalMinutes / 5) * 5:0} dk", $"{Math.Round(t.TotalMinutes / 5) * 5:0} min"),
        < 24 * 60 => t.Minutes >= 15 && t.TotalHours < 10 ? L.T($"{(int)t.TotalHours} sa {Math.Round(t.Minutes / 15.0) * 15:0} dk", $"{(int)t.TotalHours} h {Math.Round(t.Minutes / 15.0) * 15:0} min") : L.T($"{Math.Round(t.TotalHours):0} saat", $"{Math.Round(t.TotalHours):0} hours"),
        _ => L.T($"{Math.Round(t.TotalDays):0} gün", $"{Math.Round(t.TotalDays):0} days"),
    };
}

[JsonSerializable(typeof(Dictionary<string, List<BatteryReading>>))]
internal partial class HistoryJson : JsonSerializerContext { }
