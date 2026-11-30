namespace Penguin.Features;

/// <summary>
/// Bilinen programlar ve tanıdık artık klasörleri. Program yüklü DEĞİLSE bu klasörler 🟢 (yüksek güven)
/// aday olur; yüklüyse bu klasörler o programa aittir ve asla aday olmaz.
///
/// Genişletmek için listeye bir satır ekle:
///   new("Görünen ad", new[] { "yüklü mü diye aranacak kelimeler" }, new[] { @"%APPDATA%\Klasör", ... })
/// Yol sonunda * kullanılabilir (ör. AndroidStudio*).
/// Oyun kayıtları / kişisel veri tutan klasörler BİLEREK eklenmemiştir.
/// </summary>
internal sealed record KnownApp(string Name, string[] InstalledIf, string[] Paths);

internal static class KnownApps
{
    public static readonly KnownApp[] All =
    {
        new("Unity", new[] { "unity" }, new[]
        {
            @"%APPDATA%\Unity", @"%LOCALAPPDATA%\Unity", @"%APPDATA%\UnityHub", @"%LOCALAPPDATA%\UnityHub",
            @"%PROGRAMDATA%\Unity", @"%USERPROFILE%\AppData\LocalLow\Unity", @"%LOCALAPPDATA%\unityhub-updater",
        }),
        new("Android Studio", new[] { "android studio" }, new[]
        {
            @"%USERPROFILE%\.android", @"%LOCALAPPDATA%\Google\AndroidStudio*", @"%APPDATA%\Google\AndroidStudio*",
            @"%LOCALAPPDATA%\Android",
        }),
        new("Gradle", new[] { "android studio", "intellij", "gradle", "eclipse" }, new[] { @"%USERPROFILE%\.gradle" }),
        new("Python", new[] { "python", "anaconda", "miniconda" }, new[]
        {
            @"%LOCALAPPDATA%\Programs\Python", @"%APPDATA%\Python", @"%LOCALAPPDATA%\pip",
        }),
        new("Node.js", new[] { "node.js", "nodejs" }, new[] { @"%APPDATA%\npm", @"%LOCALAPPDATA%\npm-cache" }),
        new("Visual Studio Code", new[] { "visual studio code" }, new[] { @"%APPDATA%\Code", @"%USERPROFILE%\.vscode" }),
        new("Epic Games Launcher", new[] { "epic games" }, new[] { @"%LOCALAPPDATA%\EpicGamesLauncher", @"%PROGRAMDATA%\Epic" }),
        new("Discord", new[] { "discord" }, new[] { @"%APPDATA%\discord", @"%LOCALAPPDATA%\Discord" }),
        new("Spotify", new[] { "spotify" }, new[] { @"%APPDATA%\Spotify", @"%LOCALAPPDATA%\Spotify" }),
        new("Slack", new[] { "slack" }, new[] { @"%APPDATA%\Slack", @"%LOCALAPPDATA%\slack" }),
        new("Zoom", new[] { "zoom" }, new[] { @"%APPDATA%\Zoom" }),
        new("Telegram", new[] { "telegram" }, new[] { @"%APPDATA%\Telegram Desktop" }),
        new("Figma", new[] { "figma" }, new[] { @"%APPDATA%\Figma", @"%LOCALAPPDATA%\Figma" }),
        new("Postman", new[] { "postman" }, new[] { @"%APPDATA%\Postman", @"%LOCALAPPDATA%\Postman" }),
        new("Docker Desktop", new[] { "docker" }, new[] { @"%APPDATA%\Docker", @"%APPDATA%\Docker Desktop", @"%LOCALAPPDATA%\Docker", @"%USERPROFILE%\.docker" }),
        new("JetBrains", new[] { "jetbrains", "intellij", "pycharm", "rider", "webstorm", "clion", "goland" }, new[] { @"%APPDATA%\JetBrains", @"%LOCALAPPDATA%\JetBrains" }),
        new("Adobe", new[] { "adobe" }, new[] { @"%APPDATA%\Adobe", @"%LOCALAPPDATA%\Adobe", @"%PROGRAMDATA%\Adobe" }),
        new("Blender", new[] { "blender" }, new[] { @"%APPDATA%\Blender Foundation" }),
        new("OBS Studio", new[] { "obs studio" }, new[] { @"%APPDATA%\obs-studio" }),
        new("VLC", new[] { "vlc" }, new[] { @"%APPDATA%\vlc" }),
        new("GIMP", new[] { "gimp" }, new[] { @"%APPDATA%\GIMP" }),
        new("Ollama", new[] { "ollama" }, new[] { @"%USERPROFILE%\.ollama", @"%LOCALAPPDATA%\Ollama" }),
        new("Battle.net", new[] { "battle.net" }, new[] { @"%APPDATA%\Battle.net", @"%LOCALAPPDATA%\Battle.net", @"%PROGRAMDATA%\Battle.net" }),
        new("Riot Client", new[] { "riot" }, new[] { @"%LOCALAPPDATA%\Riot Games", @"%PROGRAMDATA%\Riot Games" }),
        new("EA app / Origin", new[] { "ea app", "origin", "electronic arts" }, new[]
        {
            @"%LOCALAPPDATA%\Electronic Arts", @"%PROGRAMDATA%\EA Desktop", @"%LOCALAPPDATA%\Origin",
            @"%PROGRAMDATA%\Origin", @"%PROGRAMDATA%\Electronic Arts", @"%APPDATA%\EA", @"%APPDATA%\Electronic Arts",
            @"%PROGRAMDATA%\eaanticheat", @"%PROGRAMDATA%\Frostbite",
            // EA oyunları EA app olmadan çalışmaz; EA app yoksa bu oyunların AppData klasörleri de artıktır.
            @"%LOCALAPPDATA%\Battlefield*", @"%APPDATA%\Battlefield*",
        }),
        new("Ubisoft Connect", new[] { "ubisoft" }, new[] { @"%LOCALAPPDATA%\Ubisoft Game Launcher", @"%LOCALAPPDATA%\Ubisoft", @"%PROGRAMDATA%\Ubisoft" }),
        new("NuGet", new[] { ".net sdk", "visual studio", "nuget" }, new[] { @"%APPDATA%\NuGet", @"%LOCALAPPDATA%\NuGet" }),
    };

    /// <summary>Ortam değişkenlerini aç, sondaki * için eşleşen klasörleri bul. Sadece var olanlar döner.</summary>
    public static IEnumerable<string> Expand(string pattern)
    {
        string p = Environment.ExpandEnvironmentVariables(pattern);
        if (!p.EndsWith('*'))
        {
            if (Directory.Exists(p)) yield return p;
            yield break;
        }

        string? parent = Path.GetDirectoryName(p);
        string prefix = Path.GetFileName(p).TrimEnd('*');
        if (parent is null || !Directory.Exists(parent)) yield break;

        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(parent, prefix + "*").ToList(); }
        catch { yield break; }
        foreach (var d in dirs) yield return d;
    }
}
