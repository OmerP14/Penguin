namespace Penguin;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Yönetici izniyle (UAC) açılan kısa ömürlü yardımcılar: arayüz yok, işini yapıp çıkar.
        // Kullanıcının yazabildiği yerlere sadece SafeFile ile yazarlar (bağlantı tuzaklarına karşı).
        SafeFile.Elevated = args.Length == 2 && args[0] is "--temizle-yonetici" or "--guncelle-yonetici" or "--kaldir-yonetici";
        if (args.Length == 2 && args[0] == "--temizle-yonetici")
            return Features.Cleaner.ElevatedMain(args[1]);
        if (args.Length == 2 && args[0] == "--guncelle-yonetici")
            return Features.UpdateChecker.ElevatedMain(args[1]);
        if (args.Length == 2 && args[0] == "--kaldir-yonetici")
            return Features.ForceRemover.ElevatedMain(args[1]);

        Settings.MigrateOldFolder();          // eski "Pati" klasörü → "Penguin"
        L.Apply(Settings.Load().Language);    // dil, pencereler açılmadan önce

        // Windows Ayarlar > Uygulamalar > Penguin > Kaldır buraya gelir.
        if (args.Length == 1 && args[0] == "--kaldir-penguin")
            return UninstallFromWindows();

        // Tek kopya: Penguin zaten çalışıyorsa ikinciyi açma.
        // "--bekle": kurulumdan sonra yeni exe, eskisi kapanana kadar (en fazla 10 sn) bekler.
        using var single = new Mutex(false, @"Local\Penguin.Desktop.Single");
        bool acquired;
        try { acquired = single.WaitOne(args.Contains("--bekle") ? 10_000 : 0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) return 0;

#if !DEBUG
        // Exe'ye çift tıklamak = kurulum. Kurulum klasörü dışından açıldıysa kendini oraya kopyalar
        // (eski sürüm varsa üstüne yazar), kurulu kopyayı başlatır ve çıkar. Kurulamazsa olduğu yerden çalışır.
        if (!Installer.RunningFromInstallDir && Installer.Install(out _))
        {
            single.ReleaseMutex();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Installer.InstalledExe, "--bekle") { UseShellExecute = true })?.Dispose();
            return 0;
        }
#endif

        ApplicationConfiguration.Initialize();
        Application.Run(new PenguinWindow());
        single.ReleaseMutex();
        return 0;
    }

    private static int UninstallFromWindows()
    {
        ApplicationConfiguration.Initialize();
        using (var dlg = new ConfirmDialog(
                   L.T("Penguin kaldırılsın mı?", "Uninstall Penguin?"),
                   L.T("Penguin, ayarları, kayıtları ve Başlat menüsü kısayolu silinecek. Temizlikte Çöp Kutusu'na taşıdıkların orada kalır.",
                       "Penguin, its settings, logs and Start menu shortcut will be removed. Things you moved to the Recycle Bin stay there."),
                   L.T("Kaldır", "Uninstall"), null))
        {
            dlg.StartPosition = FormStartPosition.CenterScreen;
            if (dlg.ShowDialog() != DialogResult.OK) return 1;
        }
        Installer.Uninstall();
        return 0;
    }
}
