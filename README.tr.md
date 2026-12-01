<p align="center"><a href="README.md">English</a> · <b>Türkçe</b></p>

<p align="center">
  <img src="docs/images/penguin.gif" width="160" alt="Nefes alan penguen">
</p>

<h1 align="center">Penguin</h1>

<p align="center">
  Windows masaüstünde, görev çubuğunun üstünde yaşayan küçük bir piksel penguen.<br>
  Ona tıkla: dosyanı bulsun, çöpleri temizlesin, program kaldırsın, cihaz şarjlarını söylesin, güncellemeleri kursun.
</p>

<p align="center">
  <a href="https://github.com/OmerP14/Penguin/releases/latest"><b>⬇️ Penguin.exe'yi indir</b></a>
  &nbsp;·&nbsp; Windows 10 / 11 &nbsp;·&nbsp; ~620 KB
</p>

---

- **Neredeyse sıfır kaynak:** uyurken ~1-3 MB bellek, boştayken %0 CPU, tek dosya ~620 KB
- **Tamamen yerel:** İnternete sadece sen "Güncellemeleri kontrol et" dediğinde ve günde bir kez Penguin'in yeni sürümüne bakmak için bağlanır
- **Güvenli:** Senin onayın olmadan hiçbir şeyi silmez; sistem dosyalarına ve projelerine dokunmaz
- **Türkçe / English**

## İndir ve kur

1. Son sürümden **[Penguin.exe](https://github.com/OmerP14/Penguin/releases/latest)** dosyasını indir.
2. Çift tıkla, kendini kurar: `%LOCALAPPDATA%\Programs\Penguin` klasörüne kopyalanır, Başlat menüsüne eklenir ve Windows'un **Yüklü uygulamalar** listesinde görünür (yönetici izni gerekmez).
3. **Kendini günceller:** açılışta, günde en fazla bir kez GitHub'da yeni sürüm var mı bakar; varsa kurmadan önce sorar (Ayarlar › Kurulum'dan kapatılabilir). Yeni bir exe'yi elle açarsan da eskisinin üstüne kurulur.

**Gereksinim:** Windows 10 / 11 ve [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
**Kaldırmak için:** Ayarlar › Kurulum › Kaldır ya da Windows Ayarlar › Uygulamalar › Penguin › Kaldır.

## Neler yapar

| | |
|---|---|
| 🔍 **Dosya bul** | Windows arama dizini + Masaüstü / Belgeler / İndirilenler. Yazmayı bırakınca arar. |
| 🧹 **Temizlik** | Kaldırılmış programların artıkları, geçici dosyalar, hata raporları, eski oyun önbellekleri. Her klasörün ne olduğunu söyler; emin olduklarını işaretler, gerisini sana bırakır. Program artıkları Çöp Kutusu'na gider. |
| 🗑️ **Program kaldır** | Yüklü programlar boyut ve son çalışma tarihiyle. Programın kendi kaldırıcısını açar, bitince artıklarını gösterir. |
| 🔋 **Cihaz şarjları** | Razer (kablosuz alıcı) ve Bluetooth cihazların pili; ne zaman dolacağı / ne kadar yeteceği tahmini. |
| 🔄 **Güncellemeler** | Windows Update (sürücüler dahil) + programlar (winget). Bilgisayarının donanım ve sürücü bilgileri. Asla kendiliğinden yeniden başlatmaz. |
| 📋 **Hızlı kopyalama** | Seçtiğin metni ve aldığın ekran görüntülerini kendiliğinden panoya alır (isteğe bağlı). |

<p>
  <img src="docs/images/tr/cleaner.png" width="49%" alt="Temizlik">
  <img src="docs/images/tr/uninstall.png" width="49%" alt="Program kaldır">
</p>
<p>
  <img src="docs/images/tr/updates.png" width="49%" alt="Güncellemeler">
  <img src="docs/images/tr/search.png" width="49%" alt="Dosya bul">
</p>
<p>
  <img src="docs/images/tr/devices.png" width="49%" alt="Cihaz şarjları">
  <img src="docs/images/tr/settings.png" width="49%" alt="Ayarlar">
</p>

## Penguen

- Tıklayınca zıplar ve menüyü açar; sürükleyip istediğin yere koyabilirsin, yerini hatırlar.
- 1 dakika dokunulmazsa kendi yerinde kendini eğlendirir; 2. dakikada uyur.
- Uyurken hiçbir şey çalışmaz (CPU %0, ~1-3 MB bellek).
- Oyun ya da tam ekran video açınca kaybolur, çıkınca geri gelir.
- Bir iş bitince küçük bir balonla haber verir ("1,2 GB temizledim!").
- Saatin yanındaki tepsi ikonundan gizleyip gösterebilir, kaybolursa "Penguin'i yerine getir" diyebilirsin.

### Boş kalınca neler yapar?

<p align="center"><img src="docs/images/animations.gif" alt="Eğlence animasyonları"></p>

| | | |
|---|---|---|
| 🎧 Kulaklıkla müzik dinler | 📖 Kitap okur, sayfa çevirir | 💻 Kod yazar (`</>`) |
| 💋 Öpücük atar | 💜 Mor arkadaşı ziyarete gelir | 🐾 Paytak paytak sağa sola yürür |
| 🕺 Dans eder | 🤧 Hapşırır | 🐟 Balık yer |
| 🫧 Sakız balonu şişirir… patlar | ⛄ Kartopu jonglörlüğü yapar | 😴 2. dakikada uyur |

Hepsi kendi yerinde olur, penguen yerinden kıpırdamaz; tıklarsan hemen biter.

## Güvenlik

Temizlik ve kaldırma, [PLAN.md](PLAN.md) bölüm 5'teki kurallarla çalışır; uygulamanın tamamı güvenlik denetiminden geçti, ayrıntılar [SECURITY.md](SECURITY.md) dosyasında.

- Hiçbir şey onaysız silinmez; silmeden hemen önce her öğe yeniden doğrulanır.
- Windows, Microsoft, sürücü klasörleri, kişisel klasörlerin (Masaüstü, Belgeler…) ve içinde proje olan klasörler (`.git`, `.sln`, `package.json`, Unity projesi…) asla aday olmaz.
- Program artıkları Çöp Kutusu'na gider (geri alınabilir); her işlem `%APPDATA%\Penguin\log.txt` dosyasına yazılır.
- Yönetici izni gerekenler varsayılan olarak işaretsizdir; Penguin sürekli yönetici olarak çalışmaz.
- Telemetri yok, arka planda ağ bağlantısı yok. Kendini güncelleme kontrolü GitHub'a tek bir HTTPS isteğidir; kurmadan önce sorar ve indirileni doğrular (Penguin olmalı, sürümü ve boyutu tutmalı).
- BIOS güncellemez (yanlış giderse anakart açılmayabilir; bu iş üreticinin aracıyla yapılmalı).

## Kaynaktan derle

```
dotnet publish src/Penguin -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

`publish\Penguin.exe` dosyasını çalıştırman yeterli, kendini kurar. Geliştirme sırasında:

```
dotnet run --project src/Penguin
```

C# / .NET 10, WinForms (WPF/Electron/WebView yok), NuGet paketi yok. Penguen ve balonlar katmanlı pencere (`UpdateLayeredWindow`) ile çizilir; arayüzler kendi çizimimiz. Ayrıntılı plan ve kurallar: [PLAN.md](PLAN.md).
