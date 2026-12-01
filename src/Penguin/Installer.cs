using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Penguin;

/// <summary>
/// Penguin'i bilgisayara kurma / kaldırma. Sadece bu kullanıcı için, yönetici izni gerekmez:
///  - Exe → %LOCALAPPDATA%\Programs\Penguin\Penguin.exe
///  - Başlat menüsü kısayolu
///  - Windows "Yüklü uygulamalar" kaydı (HKCU ...\Uninstall\Penguin) → oradaki "Kaldır" da çalışır
/// Kaldırma: kısayol, kayıtlar, "Windows ile başlat", %APPDATA%\Penguin ve (Penguin kapanınca) kurulum klasörü.
/// Klasör silme SADECE tam olarak kurulum klasörüne yapılır.
/// </summary>
internal static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Penguin";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Penguin");

    public static string InstalledExe => Path.Combine(InstallDir, "Penguin.exe");

    private static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "Penguin.lnk");

    public static bool IsInstalled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return k != null && File.Exists(InstalledExe);
        }
    }

    public static bool RunningFromInstallDir =>
        Environment.ProcessPath is { } p &&
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(p)), Path.GetFullPath(InstallDir), StringComparison.OrdinalIgnoreCase);

    /// <summary>Kurar. Başarılıysa çağıran, kurulan exe'yi "--bekle" ile başlatıp kendini kapatır.</summary>
    public static bool Install(out string? error)
    {
        error = null;
        try
        {
            string src = Environment.ProcessPath ?? throw new InvalidOperationException("exe yolu bulunamadı");
            Directory.CreateDirectory(InstallDir);
            if (!RunningFromInstallDir)
            {
                // Güncellemede eski kopya yeni kapanıyor olabilir: exe birkaç saniye kilitli kalabilir.
                for (int i = 0; ; i++)
                {
                    try { File.Copy(src, InstalledExe, overwrite: true); break; }
                    catch (IOException) when (i < 20) { Thread.Sleep(500); }
                    catch (UnauthorizedAccessException) when (i < 20) { Thread.Sleep(500); }
                }
            }

            CreateShortcut(StartMenuShortcut, InstalledExe);

            using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
            string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
            k.SetValue("DisplayName", "Penguin");
            k.SetValue("DisplayIcon", InstalledExe);
            k.SetValue("DisplayVersion", version);
            k.SetValue("Publisher", "Penguin");
            k.SetValue("InstallLocation", InstallDir);
            k.SetValue("UninstallString", $"\"{InstalledExe}\" --kaldir-penguin");
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("EstimatedSize", (int)Math.Max(1, new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    /// <summary>
    /// Kaldırır. Kurulum klasöründen çalışıyorsa klasör, Penguin kapandıktan birkaç saniye sonra silinir.
    /// Taşınabilir (başka yerden çalışan) exe'ye dokunulmaz; yolu döndürülür ki kullanıcı isterse silsin.
    /// </summary>
    public static string? Uninstall()
    {
        // Çalışan diğer Penguin'leri kapat (ör. Windows Ayarlar'dan kaldırılırken).
        foreach (var p in Process.GetProcessesByName("Penguin"))
        {
            // Sadece gerçekten Penguin olanlar (aynı adlı başka bir programa dokunma).
            try
            {
                if (p.Id != Environment.ProcessId && p.MainModule?.FileName is { } exe
                    && (exe.Equals(InstalledExe, StringComparison.OrdinalIgnoreCase) || exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)))
                { p.Kill(); p.WaitForExit(3000); }
            }
            catch { }
            finally { p.Dispose(); }
        }

        try { using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true); run?.DeleteValue("Penguin", false); } catch { }
        try { if (File.Exists(StartMenuShortcut)) File.Delete(StartMenuShortcut); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch { }
        try { if (Directory.Exists(Settings.Folder) && !SafeFile.HasLinkInPath(Settings.Folder)) Directory.Delete(Settings.Folder, recursive: true); } catch { }

        // Kurulum klasörü: çalışan exe kendini silemez → kapandıktan sonra sil. SADECE tam kurulum klasörü.
        string dir = Path.GetFullPath(InstallDir);
        string expected = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Penguin"));
        if (Directory.Exists(dir) && string.Equals(dir, expected, StringComparison.OrdinalIgnoreCase) && dir.EndsWith(@"\Programs\Penguin", StringComparison.OrdinalIgnoreCase)
            && !SafeFile.HasLinkInPath(dir))
        {
            Process.Start(new ProcessStartInfo(SafeFile.System32("cmd.exe"), $"/c \"\"{SafeFile.System32("timeout.exe")}\" /t 3 /nobreak >nul & rmdir /s /q \"{dir}\"\"")
            {
                CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden,
            })?.Dispose();
        }

        return RunningFromInstallDir ? null : Environment.ProcessPath;
    }

    private static void CreateShortcut(string lnk, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        if (Type.GetTypeFromProgID("WScript.Shell") is not { } t) return;
        object shell = Activator.CreateInstance(t)!;
        try
        {
            object sc = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk })!;
            try
            {
                void Set(string name, object value) => sc.GetType().InvokeMember(name, BindingFlags.SetProperty, null, sc, new[] { value });
                Set("TargetPath", target);
                Set("WorkingDirectory", Path.GetDirectoryName(target)!);
                Set("IconLocation", target + ",0");
                Set("Description", "Penguin");
                sc.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            }
            finally { Marshal.FinalReleaseComObject(sc); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}
