namespace Penguin;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Yönetici izniyle (UAC) açılan kısa ömürlü yardımcılar: arayüz yok, işini yapıp çıkar.
        if (args.Length == 2 && args[0] == "--temizle-yonetici")
            return Features.Cleaner.ElevatedMain(args[1]);
        if (args.Length == 2 && args[0] == "--guncelle-yonetici")
            return Features.UpdateChecker.ElevatedMain(args[1]);
        if (args.Length == 2 && args[0] == "--kaldir-yonetici")
            return Features.ForceRemover.ElevatedMain(args[1]);

        // Tek kopya: Penguin zaten çalışıyorsa ikinciyi açma.
        using var single = new Mutex(true, @"Local\Penguin.Desktop.Single", out bool first);
        if (!first) return 0;

        Settings.MigrateOldFolder();          // eski "Pati" klasörü → "Penguin"
        L.Apply(Settings.Load().Language);    // dil, pencereler açılmadan önce

        ApplicationConfiguration.Initialize();
        Application.Run(new PenguinWindow());
        return 0;
    }
}
