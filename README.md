# 🐧 Penguin

Windows masaüstünde, görev çubuğunun üstünde yaşayan küçük bir penguen. Ona tıkla: dosyanı bulsun, kaldırdığın programların geride bıraktığı çöpleri temizlesin, kablosuz cihazlarının şarjını söylesin, güncellemelerini kursun.

![Penguen ve konuşma balonları](docs/images/penguin.png)

- **Neredeyse sıfır kaynak:** ~14 MB bellek, boştayken %0 CPU, tek dosya 570 KB
- **Tamamen yerel:** İnternete sadece sen "Güncellemeleri kontrol et" dediğinde bağlanır
- **Güvenli:** Senin onayın olmadan hiçbir şeyi silmez; sistem dosyalarına ve projelerine dokunmaz
- **Türkçe / English**

## Neler yapar

| | |
|---|---|
| 🔍 **Dosya bul** | Windows arama dizini + Masaüstü / Belgeler / İndirilenler. Yazmayı bırakınca arar. |
| 🧹 **Temizlik** | Kaldırılmış programların artıkları, geçici dosyalar, hata raporları, eski oyun önbellekleri. Her klasörün ne olduğunu söyler; emin olduklarını işaretler, gerisini sana bırakır. Program artıkları Çöp Kutusu'na gider. |
| 🗑️ **Program kaldır** | Yüklü programlar boyut ve son çalışma tarihiyle. Programın kendi kaldırıcısını açar, bitince artıklarını gösterir. Kaldırıcısı olmayanları güvenli kurallarla kendisi kaldırır. |
| 🔋 **Cihaz şarjları** | Razer (kablosuz alıcı) ve Bluetooth cihazların pili; ne zaman dolacağı / ne kadar yeteceği tahmini. |
| 🔄 **Güncellemeler** | Windows Update (sürücüler dahil) + programlar (winget). Bilgisayarının donanım ve sürücü bilgileri. Asla kendiliğinden yeniden başlatmaz. |
| 📋 **Hızlı kopyalama** | Seçtiğin metni ve aldığın ekran görüntülerini kendiliğinden panoya alır (isteğe bağlı). |

<p>
  <img src="docs/images/cleanup.png" width="49%" alt="Temizlik">
  <img src="docs/images/updates.png" width="49%" alt="Güncellemeler">
</p>
<p>
  <img src="docs/images/devices.png" width="49%" alt="Cihaz şarjları">
  <img src="docs/images/settings.png" width="49%" alt="Ayarlar">
</p>

## Penguen

- Tıklayınca zıplar ve menüyü açar; sürükleyip istediğin yere koyabilirsin, yerini hatırlar.
- 1 dakika dokunulmazsa kendini eğlendirir: kulaklıkla müzik dinler, kitap okur, kod yazar ya da yana kaçıp geri gelir.
- 2 dakika dokunulmazsa uyur; uyurken hiçbir şey çalışmaz (CPU %0).
- Oyun ya da tam ekran video açınca kaybolur, çıkınca geri gelir.
- Bir iş bitince küçük bir balonla haber verir ("1,2 GB temizledim!").
- Saatin yanındaki tepsi ikonundan gizleyip gösterebilir, kaybolursa "Penguin'i yerine getir" diyebilirsin.

## Güvenlik

Temizlik ve kaldırma, [PLAN.md](PLAN.md) bölüm 5'teki kurallarla çalışır. Kısaca:

- Hiçbir şey onaysız silinmez; silmeden önce her öğe yeniden doğrulanır.
- Windows, Microsoft, sürücü klasörleri, kişisel klasörlerin (Masaüstü, Belgeler…) ve içinde proje olan klasörler (`.git`, `.sln`, `package.json`, Unity projesi…) asla aday olmaz.
- Program artıkları Çöp Kutusu'na gider (geri alınabilir); her işlem `%APPDATA%\Penguin\log.txt` dosyasına yazılır.
- Yönetici izni gerekenler varsayılan olarak işaretsizdir; Penguin sürekli yönetici olarak çalışmaz.
- BIOS güncellemez (yanlış giderse anakart açılmayabilir; bu iş üreticinin aracıyla yapılmalı).

## Kurulum

**Gereksinim:** Windows 10 / 11 ve [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

Kaynaktan derleyip tek dosya exe oluşturmak için:

```
dotnet publish src/Penguin -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

`publish\Penguin.exe` dosyasını çalıştırman yeterli, kendini kurar: exe `%LOCALAPPDATA%\Programs\Penguin` klasörüne kopyalanır, Başlat menüsüne eklenir ve Windows'un **Yüklü uygulamalar** listesinde görünür (yönetici izni gerekmez). Kaldırmak için **Ayarlar › Kurulum › Kaldır** ya da Windows Ayarlar › Uygulamalar › Penguin › Kaldır.

Geliştirme sırasında:

```
dotnet run --project src/Penguin
```

## Teknik

C# / .NET 10, WinForms (WPF/Electron/WebView yok), NuGet paketi yok. Penguen ve balonlar katmanlı pencere (`UpdateLayeredWindow`) ile çizilir; arayüzler kendi çizimimiz. Ayrıntılı plan ve kurallar: [PLAN.md](PLAN.md).

---

## English

**Penguin** is a tiny pixel-art penguin that lives above your Windows taskbar. Click it to find files, clean up leftovers from uninstalled programs, temporary files and old caches, uninstall programs (with their own uninstaller, then remove what they left behind), see the battery of wireless devices (Razer receivers and Bluetooth, with charge-time estimates), and install Windows, driver and program updates.

It uses about 14 MB of memory, 0% CPU when idle, and ships as a single 570 KB exe. It only goes online when you press "Check for updates", never deletes anything without your approval, and never touches system folders, your personal folders or your projects. The UI is available in Turkish and English (Settings → Language).

Requires Windows 10/11 and the .NET 10 Desktop Runtime. Build with the `dotnet publish` command above. Just run the exe and it installs itself: it copies itself to `%LOCALAPPDATA%\Programs\Penguin`, adds a Start menu shortcut and an entry in Windows' installed apps (no admin needed). Uninstall from Settings or from Windows Settings › Apps.
