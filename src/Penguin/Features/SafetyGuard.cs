namespace Penguin.Features;

/// <summary>
/// Temizlik güvenlik kuralları (PLAN.md bölüm 5). Bir yol buradan geçmeden aday OLAMAZ.
/// Kural: şüphede kal → aday yapma. Yanlışlıkla bir şeyi göstermemek, yanlışlıkla silmekten iyidir.
/// </summary>
internal static class SafetyGuard
{
    /// <summary>Bu adla başlayan klasörlere hiç dokunulmaz (sistem, sürücü, donanım, paylaşılan).</summary>
    private static readonly string[] ProtectedPrefixes =
    {
        "Microsoft", "Windows", "NVIDIA", "Intel", "AMD", "ATI ", "Realtek", "Dolby", "Waves",
        "regid.", "Package Cache", "Packages", "WindowsApps", "ModifiableWindowsApps",
    };

    /// <summary>Tam adıyla korunan klasörler.</summary>
    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows'un kendi / paylaşılan
        "Temp", "Programs", "Common Files", "Reference Assemblies", "MSBuild", "dotnet", "Internet Explorer",
        "Uninstall Information", "WindowsPowerShell", "PackageManagement", "Comms", "ConnectedDevicesPlatform",
        "D3DSCache", "CrashDumps", "IsolatedStorage", "VirtualStore", "PeerDistRepub", "Publishers",
        "PlaceholderTileLogoFolder", "Application Data", "History", "Temporary Internet Files", "ElevatedDiagnostics",
        "Diagnostics", "USOPrivate", "USOShared", "SoftwareDistribution", "ssh", "Desktop", "Documents",
        "Start Menu", "Templates", "Favorites", "Downloads", "Music", "Pictures", "Videos", "OneDrive",
        "Default", "Public", "All Users", "Fonts", "fontconfig", "DBG", "LocalLow", "Local", "Roaming",
        "SquirrelTemp", "CEF", "GroupPolicy", "WinGet", "chocolatey", "scoop",
        "ToastNotificationManagerCompat", ".IdentityService", "IdentityNexusIntegration", "Whesvc",
        "Backup", "Backups", "Yedek", "Yedekler", "Saved Games", "Save", "Saves", "SaveGames",
        // Penguin'in kendisi
        "Penguin", "Pati", // uygulamanın kendi klasörleri (eski ad dahil)
    };

    /// <summary>Kullanıcı klasöründeki "." ile başlayan ama hassas olanlar (anahtarlar, kimlikler, ortak ayarlar).</summary>
    private static readonly HashSet<string> ProtectedDotFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ssh", ".gnupg", ".aws", ".azure", ".kube", ".config", ".local", ".cache", ".claude", ".git",
        ".gitconfig", ".vs", ".templateengine", ".ms-ad", ".dotnet", ".nuget", ".pki", ".oracle_jre_usage",
    };

    /// <summary>Proje işaretleri: bunlardan biri varsa klasör ASLA aday olmaz.</summary>
    private static readonly string[] ProjectFiles = { "package.json", "Cargo.toml", "pyproject.toml", "go.mod", "pom.xml", "build.gradle", "build.gradle.kts", "CMakeLists.txt", "Makefile" };
    private static readonly string[] ProjectPatterns = { "*.sln", "*.csproj", "*.vcxproj", "*.uproject", "*.godot", "project.godot" };

    private static readonly string[] UserFolders = BuildUserFolders();

    private static string[] BuildUserFolders()
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Path.Combine(user, "Downloads"),
            Path.Combine(user, "OneDrive"),
        };
        string? oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrEmpty(oneDrive)) list.Add(oneDrive);
        return list.Where(p => !string.IsNullOrEmpty(p)).Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Klasör adı korunuyor mu? (sistem, sürücü, paylaşılan, hassas)</summary>
    public static bool IsProtectedName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        if (ProtectedNames.Contains(name)) return true;
        if (name.StartsWith('.') && ProtectedDotFolders.Contains(name)) return true;
        foreach (var p in ProtectedPrefixes)
            if (name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>Yol bir kullanıcı klasöründe (Masaüstü, Belgeler…) veya altında mı?</summary>
    public static bool IsInUserFolder(string path)
    {
        string p = Normalize(path);
        foreach (var u in UserFolders)
            if (p.Equals(u, StringComparison.OrdinalIgnoreCase) || p.StartsWith(u + "\\", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// Bir yolun aday olabilmesi için TEMEL kontroller: boş değil, kök değil, kullanıcı klasörü değil,
    /// taranan ana klasörlerden biri değil, Windows klasörü altında değil, kısayol (junction) değil.
    /// </summary>
    public static bool IsSafeCandidatePath(string path, IEnumerable<string> scanRoots)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string p;
        try { p = Normalize(path); } catch { return false; }

        if (Path.GetPathRoot(p) is { } root && p.Equals(Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
            return false; // C:\

        string windows = Normalize(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        if (p.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return false;

        string user = Normalize(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (p.Equals(user, StringComparison.OrdinalIgnoreCase)) return false;

        foreach (var r in scanRoots)
            if (p.Equals(Normalize(r), StringComparison.OrdinalIgnoreCase)) return false;

        if (IsInUserFolder(p)) return false;

        // Yolun her parçası kontrol edilir: korunan bir klasörün altındaki hiçbir şey aday olamaz.
        foreach (var segment in p.Split('\\', StringSplitOptions.RemoveEmptyEntries).Skip(1))
            if (segment is "Microsoft" or "Windows" or "WindowsApps" or "Packages")
                return false;

        try
        {
            var attr = File.GetAttributes(p);
            if ((attr & FileAttributes.ReparsePoint) != 0) return false; // junction/symlink: dokunma
            if ((attr & FileAttributes.System) != 0) return false;
        }
        catch { return false; }

        // Üst klasörlerden biri bile bağlantıysa yol, göründüğü yerde değildir: dokunma.
        if (SafeFile.HasLinkInPath(p)) return false;

        return true;
    }

    /// <summary>
    /// İçinde proje işareti var mı? (klasörün kendisi ve 2 seviye altı; node_modules/.git içine girilmez)
    /// Varsa klasör listeden çıkarılır.
    /// </summary>
    public static bool ContainsProject(string dir)
    {
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint };
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((dir, 0));
        int visited = 0;

        while (queue.Count > 0)
        {
            var (d, depth) = queue.Dequeue();
            if (++visited > 400) return true; // çok büyük/karmaşık: emin olamıyoruz → koru
            try
            {
                if (Directory.Exists(Path.Combine(d, ".git"))) return true;
                if (Directory.Exists(Path.Combine(d, "Assets")) && Directory.Exists(Path.Combine(d, "ProjectSettings"))) return true; // Unity projesi
                foreach (var f in ProjectFiles)
                    if (File.Exists(Path.Combine(d, f))) return true;
                foreach (var pattern in ProjectPatterns)
                    if (Directory.EnumerateFiles(d, pattern, opts).Any()) return true;

                if (depth < 2)
                    foreach (var sub in Directory.EnumerateDirectories(d, "*", opts))
                    {
                        string n = Path.GetFileName(sub);
                        if (n is "node_modules" or ".git" or "__pycache__") continue;
                        queue.Enqueue((sub, depth + 1));
                    }
            }
            catch { /* erişilemedi: geç */ }
        }
        return false;
    }

    /// <summary>Klasörün kendisinde veya bir alt seviyesinde .exe var mı? (kurulu bir program olabilir)</summary>
    public static bool ContainsExecutable(string dir)
    {
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false };
        try
        {
            if (Directory.EnumerateFiles(dir, "*.exe", opts).Any()) return true;
            foreach (var sub in Directory.EnumerateDirectories(dir, "*", opts).Take(50))
                if (Directory.EnumerateFiles(sub, "*.exe", opts).Any()) return true;
        }
        catch { return true; } // emin değiliz → program var say (daha güvenli)
        return false;
    }
}
