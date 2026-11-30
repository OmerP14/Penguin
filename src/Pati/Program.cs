namespace Pati;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Yönetici izniyle (UAC) açılan kısa ömürlü temizlik yardımcısı: arayüz yok, işini yapıp çıkar.
        if (args.Length == 2 && args[0] == "--temizle-yonetici")
            return Features.Cleaner.ElevatedMain(args[1]);
        if (args.Length == 2 && args[0] == "--guncelle-yonetici")
            return Features.UpdateChecker.ElevatedMain(args[1]);
        if (args.Length == 2 && args[0] == "--kaldir-yonetici")
            return Features.ForceRemover.ElevatedMain(args[1]);

        ApplicationConfiguration.Initialize();
        Application.Run(new PenguinWindow());
        return 0;
    }
}
