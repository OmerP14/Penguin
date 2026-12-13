# Penguin — Masaüstü Penguen Asistanı (Windows) — eski adı: Pati

Görev çubuğunun üstünde yaşayan, sevimli bir penguen. Tıklayınca menü açar: dosya bulur, kaldırılmış programların geride bıraktığı çöp dosyaları temizler.
**Ana kural: neredeyse sıfır kaynak.** Tamamen yerel çalışır. İnternete **sadece** iki durumda bağlanır: kullanıcı "Güncellemeleri kontrol et" dediğinde (Windows Update / winget) ve açılışta günde en fazla 1 kez Penguin'in kendi yeni sürümüne bakarken (GitHub, tek istek, Ayarlar'dan kapatılabilir, kurmadan önce sorar); iş bitince yine çevrimdışıdır.

---

## 1. Performans bütçesi (her aşamada kontrol edilecek)

| Ölçüt | Hedef |
|---|---|
| RAM (Görev Yöneticisi → "Bellek") | **< 30 MB** |
| CPU — penguen uyurken | **%0** (hiçbir timer çalışmaz) |
| CPU — penguen yürürken | **< %1** |
| Disk / ağ — boştayken | **Hiç** |
| Kurulum boyutu | < 5 MB (sprite'lar dahil) |

Bu hedefler tutmuyorsa özellik eklemeden önce düzeltilir.

## 2. Teknoloji

- **C# / .NET 10 (LTS), WinForms** (WPF DEĞİL — WPF daha çok RAM yer)
- Şeffaf, kenarları düzgün penguen için: **katmanlı pencere** (`WS_EX_LAYERED` + `UpdateLayeredWindow` P/Invoke, per-pixel alpha). `TransparencyKey` kullanılmayacak (kenarlar tırtıklı olur).
- Pencere: kenarlıksız, `TopMost`, görev çubuğunda görünmez (`ShowInTaskbar = false`), Alt+Tab'da görünmez (`WS_EX_TOOLWINDOW`).
- Animasyon: tek bir `System.Windows.Forms.Timer`, **8–10 FPS**. Penguen uyurken timer **durdurulur**.
- Sprite'lar: küçük PNG sprite sheet (örn. 32×32 kare, 2× ölçekli çizilir), program açılırken bir kere yüklenir, cache'lenir.
- Ayarlar: `%APPDATA%\Pati\settings.json` (System.Text.Json).
- **Hiçbir NuGet paketi kullanma** — sadece .NET'in kendisi + `Microsoft.VisualBasic` (Çöp Kutusu'na silme için, .NET'te dahili).
- Dağıtım: `dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true` (kullanıcıda .NET 10 Desktop Runtime gerekir).

## 3. Penguenin davranışı (durum makinesi)

```
Uyuyor ──(tıklama / rastgele uyanma ~10-20 dk)──► Oturuyor
Oturuyor ──(2 dk etkileşim yok)──► Uyuyor   ← timer durur, CPU %0
Herhangi ──(tıklama)──► Menü açılır (penguen "happy" animasyonu)
İş yapıyor (arama/temizlik) ──► "walk" animasyonu (yerinde paytak paytak) ──► bitti balonu
```

- **Penguen kendi kendine yürümez** (kullanıcı kararı): nereye konduysa orada kalır.
- Varsayılan yeri: ana ekranın sağ altı, görev çubuğunun hemen üstü (`Screen.PrimaryScreen.WorkingArea`).
- Sürükle-bırak ile taşınabilir.
- **Tam ekran uygulama (oyun, video) açılınca penguen gizlenir ve tamamen durur**, tam ekrandan çıkınca geri gelir. Algılama olay tabanlıdır (appbar `ABN_FULLSCREENAPP` bildirimi), sürekli kontrol yoktur.
- Uyurken uyanma için timer değil, tek seferlik uzun aralıklı zamanlayıcı kullanılır (CPU harcamaz).

## 4. Menü (penguene sol tık)

1. **🔍 Dosya bul** — küçük bir arama kutusu açılır.
   - **Windows Search dizini** kullanılır (`Provider=Search.CollatorDSO`, `SystemIndex`). `System.Data.OleDb` NuGet paketi gerektirdiği için Windows'un içindeki **ADO COM** bileşeniyle (`ADODB.Connection`, `dynamic`) sorgulanır. Yol için `System.ItemUrl` kullanılır (`ItemPathDisplay` yerelleştirilmiş gelir: "C:\Kullanıcılar\…"); tarihler UTC gelir, yerel saate çevrilir.
   - Dizin geride kalabildiği için (bu bilgisayarda günlerce yeni klasörleri indekslemediği görüldü) **her aramada ek olarak** Masaüstü / Belgeler / İndirilenler hızlıca taranır (arka plan thread'i, iptal edilebilir, `node_modules`/`.git`/`bin`/`obj` vb. atlanır, en çok 500 sonuç). Dizin kapalıysa sadece bu tarama kullanılır. Sadece kullanıcı arama yapınca çalışır.
   - Eşleşme: büyük-küçük harf ve Türkçe I/İ/ı duyarsız, birden çok kelime = hepsi adda geçmeli.
   - Sonuç listesi: çift tık → dosyayı aç, sağ tık → "Klasörde göster" (`explorer /select,`).
2. **🧹 Artık dosya temizliği (ANA ÖZELLİK)** — Kaldırılan programların geride bıraktığı çöpleri bulur. Örnek: Unity kaldırıldı ama `%APPDATA%\Unity`, `%LOCALAPPDATA%\Unity\cache`, `%PROGRAMDATA%\Unity` gibi klasörler duruyor → bunları bulur. **Kullanıcının kendi projelerine / dosyalarına asla dokunmaz.**
   Önce **tarar ve gösterir**, kullanıcı onaylamadan **hiçbir şey silinmez**.

   **Nasıl çalışır:**
   1. Yüklü programların listesini registry'den okur:
      `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall`, aynısı `WOW6432Node` altında ve `HKCU\...\Uninstall` (DisplayName, Publisher, InstallLocation).
   2. Artıkların bulunduğu yerleri tarar (sadece **1. seviye** klasörler, derine inmez → hızlı):
      `%APPDATA%`, `%LOCALAPPDATA%`, `%USERPROFILE%\AppData\LocalLow`, `%PROGRAMDATA%`, `C:\Program Files`, `C:\Program Files (x86)`, kullanıcı klasöründeki `.` ile başlayan klasörler (örn. `.unity`, `.gradle`), Başlat menüsündeki **kırık kısayollar**.
   3. Her klasörü yüklü programlarla eşleştirir (klasör adı ↔ DisplayName / Publisher / InstallLocation, büyük-küçük harf ve boşluk duyarsız). **Hiçbir yüklü programa ait olmayan** klasörler "artık" adayıdır.
   4. Adayları güven seviyesiyle gösterir:
      - 🟢 **Yüksek:** Bilinen bir programın tanıdık artık klasörü ve o program artık yüklü değil (bkz. `KnownApps` listesi aşağıda).
      - 🟡 **Orta:** Hiçbir yüklü programla eşleşmiyor.
      - Her satırda: klasör yolu, boyutu, son değiştirilme tarihi, "Klasörü aç" butonu.
      - Varsayılan olarak sadece 🟢 olanlar işaretli gelir; 🟡 olanları kullanıcı kendisi işaretler.
   5. Onaylananlar **Çöp Kutusu'na** gönderilir (geri alınabilir).

   **`KnownApps` (başlangıç listesi, kolayca genişletilebilir, JSON/sınıf olarak):**
   - Unity: `%APPDATA%\Unity`, `%LOCALAPPDATA%\Unity`, `%APPDATA%\UnityHub`, `%LOCALAPPDATA%\UnityHub`, `%PROGRAMDATA%\Unity`, `%USERPROFILE%\AppData\LocalLow\Unity`
   - Diğerleri için örnek: Android Studio (`.android`, `.gradle`, `%LOCALAPPDATA%\Google\AndroidStudio*`), Epic Games Launcher, Steam artıkları, Adobe, Discord, Spotify vb.

   **Ek (küçük) temizlikler:** `%TEMP%` içeriği ve Geri Dönüşüm Kutusu'nu boşaltma (ayrı onaylarla).
   **Tarayıcı çerezlerine / verilerine DOKUNULMAZ.**
   Her kalemin yanında boyutu gösterilir, toplam "X MB kazanacaksın".

   **Program kaldır (Aşama 5e):** Pati içinden "Program kaldır" → programın kendi kaldırıcısını (`UninstallString`) çalıştırır, bitince o programın artıklarını otomatik tarar.
3. **🔋 Cihaz şarjları** — Bağlı kablosuz cihazların (Bluetooth kulaklık, mouse, klavye, kumanda…) pil yüzdesini listeler.
   - Windows'un Ayarlar'da gösterdiği pil bilgisi cihaz özelliğinden okunur (SetupAPI / `CM_Get_DevNode_Property`, P/Invoke). İnternet yok, NuGet yok, ağır WinRT SDK yok.
   - Sadece menü açılınca okunur; arka planda takip edilmez.
   - Sınır: pilini Windows'a bildirmeyen cihazlar (bazı alıcılı/dongle'lı mouse'lar, üreticinin kendi programını isteyenler) görünmeyebilir → listede "pil bilgisi yok" yazar.
4. **🔄 Güncellemeler** — Donanım ve yazılım güncel mi, detaylı bakar; istenirse indirip kurar.
   - **Sistem bilgisi (çevrimdışı):** CPU, GPU, anakart/BIOS, RAM, diskler, ağ/Bluetooth/ses kartı; her birinin sürücü sürümü ve tarihi (registry + SetupAPI). Eski sürücüler (ör. 2+ yıllık) işaretlenir.
   - **Kontrol (sadece butona basınca internet):**
     - Windows Update COM API (`Microsoft.Update.Session`): Windows güncellemeleri + **sürücü** güncellemeleri (yonga seti, GPU, Bluetooth, vb.).
     - `winget upgrade`: yüklü programların yeni sürümleri.
   - Sonuçlar liste halinde; kullanıcı seçtiklerini **onaylayınca** indirilip kurulur (UAC izni istenir). Onaysız hiçbir şey kurulmaz.
   - İş bitince hiçbir bağlantı, servis veya timer açık kalmaz. Windows/program güncellemeleri için otomatik/arka plan kontrolü **yok**.
   - **Penguin'in kendi güncellemesi (tek istisna):** açılıştan 15 sn sonra, günde en fazla 1 kez GitHub'daki son Release'e bakılır (tek seferlik timer, sonra atılır). Yeni sürüm varsa kullanıcıya sorulur; onaylanırsa `Penguin.exe` sadece HTTPS ile GitHub'dan indirilir, doğrulanır (MZ başlığı, ürün adı "Penguin", sürüm = etiket, boyut = GitHub'ın bildirdiği) ve kendini kurar. Tam ekran/gizliyken sorulmaz. Ayarlar › Kurulum'dan kapatılabilir. Tam ekran uygulama açıkken başlatılmaz.
   - Sınır: GPU üreticisinin (NVIDIA/AMD/Intel) en yeni sürücüsü bazen Windows Update'e geç düşer; bu durumda "üreticinin sitesinde daha yenisi olabilir" notu gösterilir (Pati o siteye bağlanmaz).
5. **⚙️ Ayarlar** — Windows ile başlasın (HKCU `...\CurrentVersion\Run`), penguen boyutu (1×/2×/3×).
6. **❌ Çıkış**

Ayrıca bildirim alanında (sistem tepsisi) küçük bir ikon: Göster/Gizle, Çıkış.

## 5. Temizlik güvenlik kuralları (ZORUNLU)

- Hiçbir şey kullanıcı onayı olmadan silinmez.
- **Kullanıcı dosyaları asla aday olamaz.** Şu klasörler ve altları taramaya hiç girmez: Masaüstü, Belgeler, İndirilenler, Resimler, Videolar, Müzik, OneDrive, ve kullanıcının Ayarlar'dan eklediği "korunan klasörler".
  - **Tek istisna (kullanıcının açık isteğiyle):** Ekran görüntüleri ve Videolar\Yakalamalar klasörlerindeki **30 günden eski resimler** (sadece üst seviye; alt klasörler ve videolar hariç). Varsayılan işaretsiz, Çöp Kutusu'na gider.
- **Proje koruması:** İçinde proje işareti olan hiçbir klasör silinmez — örn. `Assets` + `ProjectSettings` (Unity projesi), `.git`, `*.sln`, `*.csproj`, `package.json`, `*.uproject`. Tarama sırasında bulunursa o klasör listeden çıkarılır.
- **Asla dokunulmayanlar:** `C:\Windows`, `Microsoft`, `Windows`, `Packages`, `NVIDIA*`, `Intel`, `AMD`, sürücü/sistem klasörleri, Pati'nin kendi klasörü, şu an çalışan bir programın kullandığı klasörler (açık dosya varsa atla).
- Yol doğrulaması: boş yol, kök dizin, kullanıcı klasörünün kendisi, taranan ana klasörlerin (`%APPDATA%` vb.) kendisi asla silinemez.
- Kilitli / erişilemeyen dosyalar sessizce atlanır, program çökmez.
- `Program Files` / `ProgramData` / `Windows` altındakiler yönetici izni ister; Pati normalde izinsiz çalışır, sadece bu kalemler seçilince UAC ile kısa ömürlü bir yardımcı süreç (`Pati.exe --temizle-yonetici`) açılır. Bu öğeler **varsayılan işaretsiz** gelir → normal temizlikte izin penceresi çıkmaz. Pati asla sürekli yönetici olarak çalıştırılmaz. **Yardımcı süreç de her yolu sıfırdan doğrular**, kendisine verilen listeye güvenmez; iş dosyasını sadece kullanıcının `Temp\Pati` klasöründen kabul eder.
- **Registry temizliği YAPILMAZ** (riskli, kazancı yok). Tek ve dar istisna: Pati'nin kendisinin kaldırdığı (kaldırıcısı olmayan / çalışmayan) programın KENDİ kaldırma kaydı silinir — önce `%APPDATA%Patiyedek*.reg` olarak yedeklenir.
- Her öğe silinmeden hemen önce **yeniden doğrulanır** (taramaya güvenilmez): program artığı klasörü ya bir tarama kökünün doğrudan alt klasörü ya da KnownApps yolu olmalı, proje içermemeli, çalışan bir program kullanmamalı.
- Temp / raporlar / önbellekler kalıcı silinir (sadece İÇLERİ; klasörlerin kendisi asla); program artıkları, kırık kısayollar ve ekran görüntüleri **Çöp Kutusu'na** gönderilir. Silmeden önce onay penceresi neyin nereye gideceğini gösterir (varsayılan düğme Vazgeç).
- Silinenler `%APPDATA%\Pati\log.txt` dosyasına yazılır.

## 6. Sprite'lar / Görseller

- **Hazır:** `src/Penguin/assets/penguin.png` — orijinal pixel-art penguen sprite sheet'i (`tools/penguin.py` ile üretildi, istenirse oradan yeniden üretilir).
  - Her kare **40×40 px**, şeffaf arka plan (altta yarı saydam gölge dahil). Ekranda **2× ölçekle** (80×80) `NearestNeighbor` interpolasyonla çizilecek (piksel görünümü bozulmasın).
  - Satırlar (yukarıdan aşağı), her satırda soldan sağa kareler:
    - Satır 0 `idle`: 4 kare (4. kare göz kırpma)
    - Satır 1 `walk`: 4 kare (paytak paytak yürüme). Sola yürürken resim yatay çevrilir.
    - Satır 2 `sleep`: 2 kare (Zzz)
    - Satır 3 `happy`: 4 kare (çömel → zıpla → zıpla → in; tıklanınca / iş bitince)
  - Boş hücreler şeffaftır; her animasyonun kare sayısı kodda sabit tanımlansın.
- Kullanıcı sonra penguen'i **Piskel** (ücretsiz, tarayıcıda: piskelapp.com) ile düzenleyebilir; aynı ızgara düzeni korunmalı.
- Telif hakkı olan bir karakter (bilinen çizgi film penguenleri, Linux maskotu vb.) **kullanılmaz**.

## 7. Klasör yapısı

```
pati/
├─ src/Penguin/
│  ├─ Penguin.csproj
│  ├─ Program.cs
│  ├─ PenguinWindow.cs      // katmanlı pencere, çizim, sürükleme
│  ├─ PenguinBrain.cs       // durum makinesi, timer yönetimi
│  ├─ Sprites.cs            // sprite sheet yükleme/kesme
│  ├─ Native.cs             // P/Invoke (UpdateLayeredWindow vb.)
│  ├─ Theme.cs              // ortak renkler, yazı tipleri, koyu başlık/menü
│  ├─ ShellIcons.cs         // sistem dosya ikonları (ek bellek yok)
│  ├─ Features/
│  │  ├─ FileSearch.cs      // Windows Search + yedek arama
│  │  ├─ SearchForm.cs
│  │  ├─ InstalledApps.cs   // registry'den yüklü programlar
│  │  ├─ LeftoverScanner.cs // artık klasör bulma + eşleştirme
│  │  ├─ KnownApps.cs       // bilinen programların artık yolları
│  │  ├─ SafetyGuard.cs     // korunan yollar + proje koruması
│  │  ├─ Cleaner.cs         // silme (Çöp Kutusu) + log
│  │  ├─ CleanerForm.cs
│  │  └─ UninstallForm.cs   // Aşama 5e
│  ├─ Settings.cs
│  └─ assets/penguin.png  // hazır sprite sheet
├─ PLAN.md
├─ CLAUDE.md
├─ tools/penguin.py       // sprite üretici (Python + Pillow)
└─ README.md
```

## 8. Aşamalar (sırayla, her biri test edilip commit'lenir)

- [x] **Aşama 1 — İskelet:** Boş WinForms projesi, kenarlıksız şeffaf pencere, ekranın altında duran tek bir sabit penguen resmi. RAM ölçümü. ✅ Ölçüm: ~7,7 MB RAM, boşta %0 CPU. (Sürükleme de burada eklendi.)
- [x] **Aşama 2 — Canlanma:** Sprite animasyonu, oturma, uyuma, tıklayınca zıplama, sürükleme (rastgele yürüme yok). Uyurken timer'ın durduğunu doğrula (CPU %0). ✅ Ölçüm: ~11 MB RAM, uyurken %0 CPU.
- [x] **Aşama 3 — Menü + tepsi ikonu:** Sol tık menüsü, sistem tepsisi ikonu, Çıkış. Tam ekran uygulamada penguenin gizlenip durması. ✅ Ölçüm: ~7 MB RAM.
- [x] **Aşama 4 — Dosya bul:** Windows Search ile arama penceresi. ✅ Ölçüm: boşta ~8,7 MB, arama penceresi açıkken ~17 MB, kapanınca geri iner.
- [x] **Aşama 4.5 — Modern arayüz:** Ortak koyu tema (penguen renkleri: gece laciverti, kar beyazı, gaga turuncusu), Windows 11 koyu başlık çubuğu + yuvarlak köşeler (DWM), koyu menüler. Dosya bul ekranı yeniden tasarlanır: penguenli başlık, gerçek dosya ikonları, okunur yol (Masaüstü › Ömer › CV), göreli tarih, boş durum ekranı, klavye kısayolları. Ek RAM harcamadan (WebView yok).
- [x] **Aşama 4.6 — Hızlı kopyalama + Ayarlar (ilk hali):** Menü dışına tıklayınca menünün kapanması. Penguen ayarları: "Pencerelerin üstünde dursun" (kapalıysa pencerelerin arkasında kalır) ve "Tam ekran video ve oyunlarda gizlen" (ikisi de varsayılan açık). Tıklayınca tek zıplama. Ayarlar penceresi (aç/kapa anahtarları, `settings.json`). (1) **Seçili metni otomatik kopyala:** düşük seviye fare kancası; sürükleme sırasında imleç bir an bile yazı imleci (I-beam) olduysa ya da çift tıklandıysa Ctrl+C gönderir; terminallerde, Pati'nin kendi pencerelerinde, Shift/Ctrl/Alt basılıyken çalışmaz; tam ekran uygulamada kanca tamamen kaldırılır. (2) **Ekran görüntülerini panoya kopyala:** Ekran görüntüleri ve VideolarYakalamalar klasörleri `FileSystemWatcher` ile (olay tabanlı) izlenir, yeni görüntü panoya alınır. İkisi de varsayılan KAPALI.
- [x] **Aşama 5a — Artık tarama:** Yüklü programlar (registry + Steam/Epic oyunları + PATH araçları + çalışan programlar) ile eşleştirme; KnownApps (🟢), 30 gündür dokunulmamış sahipsiz klasörler (🟢, LocalLow 90 gün), klasör içi "bu ne?" analizi (FolderInsight: exe üreticisi, günlük/önbellek/oyun kaydı), kullanımdakiler gizlenir. Ek çöp: Temp (1 günden eski), hata raporları/çökme dökümleri, eski oyun gölgelendirici önbellekleri (60 günden eski dosyalar; oynanan oyunlar etkilenmez), geliştirici önbellekleri (işaretsiz). Arayüz: kendi çizimli akıcı liste, açılır kapanır gruplar, grup onay kutusu, satıra tıklayınca seçim. ✅ Bu bilgisayarda ~11 GB güvenli temizlik bulundu (henüz silme yok).
- [x] **Aşama 5b — Onaylı temizlik:** Çöp Kutusu'na gönderme, temp, log. Güvenlik kuralları test edilir (sahte bir Unity projesi klasörüyle korumanın çalıştığı denenir). ✅ Onay penceresi, silmeden önce yeniden doğrulama, Çöp Kutusu / kalıcı ayrımı, UAC yardımcı süreci, log.txt, Geri Dönüşüm Kutusu boşaltma, eski ekran görüntüleri (işaretsiz). Sahte Unity/git projesi, Masaüstü, AppData\Microsoft ve kök yollarla güvenlik testi geçti.
- [x] **Aşama 5c — Cihaz şarjları:** Razer cihazlar (USB alıcı/kablo): Razer'ın kendi pil sorgusu, HID özellik raporu, sadece GET (fare/klavye 90 bayt 07 80/07 84; BlackShark V3 X kulaklık 64 bayt rapor 0x07). Bluetooth: Windows pil özelliği (DEVPKEY_Bluetooth_Battery). Sadece pencere açılınca/Yenile ile okunur; pencere açıkken bir cihaz şarjdaysa 20 sn.de bir sessizce yenilenir (kapanınca durur); penguen 30 dakikada bir sessizce pil kaydı alır (gizliyken / tam ekranda durur). Razer hassas değeri (0-255) kullanılır → şarj tahmini ~1 dakikada. Pil geçmişi (`pil-gecmisi.json`) ile tahmini şarj süresi ("~40 dk içinde dolar") ve kalan kullanım ("~2 gün yeter").
- [x] **Aşama 5d — Güncellemeler:** Önce çevrimdışı sistem/sürücü raporu; sonra butonla Windows Update (sürücüler dahil) + winget kontrolü; onaylananları indir/kur. ✅ Çevrimdışı rapor (donanım + sürücü sürüm/tarih, 2+ yıllık işareti); Windows Update COM araması (Windows + sürücü; sürücüler ve önizlemeler varsayılan işaretsiz), winget tablosu (dilden bağımsız ayrıştırma); kurulum: Windows güncellemeleri tek UAC ile yönetici yardımcısında (kendi araması), programlar winget ile sırayla; asla kendiliğinden yeniden başlatmaz.
- [x] **Aşama 5e — Program kaldır:** Yüklü programlar (boyut, yayıncı, sürüm, yaklaşık "son çalışma": UserAssist + exe son erişim zamanı; güncelleyici/kaldırıcı exe'leri hariç). "Uzun süredir çalışmamış olanlar" (2+ ay) öne çıkar; arama kutusu. Windows bileşenleri, sürücü paketleri, güncellemeler ve paylaşılan parçalar (Visual C++, .NET Runtime, WebView2, CLR Types…) gösterilmez. Onaydan sonra programın KENDİ kaldırıcısı açılır (MSI: /I → /X); kaldırıcı açıkken 2 sn'de bir kaydın silinip silinmediğine bakılır (en fazla 20 dk, "Beklemeyi bırak"). Bitince Temizlik açılır; az önce kaldırılan programın artıkları yeni değişmiş olsa da 🟢 gösterilir. Program ikonları exe'den okunmaz (son erişim zamanını bozmasın diye). **Kaldırıcısı yoksa / çalışmadıysa "Penguin kaldırsın":** klasör Çöp Kutusu'na + Başlat kısayolları + kaldırma kaydı (yedekli); klasör sadece Program Files / AppData altındaysa, ortak bir klasör değilse, proje içermiyorsa ve çalışan program yoksa (sahte programlarla test edildi).
- [x] **Aşama 6 — Ayarlar:** Dil (Otomatik / Türkçe / English), Windows ile başlat (HKCU Run), penguen boyutu (Küçük / Orta / Büyük; ayakları yerinde kalır), yerini hatırla; tüm ayarlar tek, kaydırılabilir pencerede, settings.json. Tek kopya (ikinci Penguin açılmaz).
- [x] **Aşama 7 — Cila:** Konuşma balonları (katmanlı pencere, birkaç sn sonra kapanır ve bırakılır; temizlik, arama, güncelleme, kaldırma, ekran görüntüsü, düşük pil, ilk açılış selamı; iki dilli). Uygulama ikonu (çok boyutlu .ico) ve sürüm bilgisi. Release: tek dosya `Penguin.exe` 570 KB, açılış ~0,3 sn, ~14 MB RAM, boşta %0 CPU. README (Türkçe + English, kişisel bilgi içermeyen ekran görüntüleri).
- [x] **Aşama 8 — İsim + dil:** Uygulamanın adı "Pati" yerine **"Penguin"** (exe, `src/Penguin`, tepsi, pencereler, `%APPDATA%\Penguin` — eski `Pati` klasörü ilk açılışta taşınır). Tüm yazılar `L.T("Türkçe", "English")` ile iki dilli; sayı ve tarih biçimi de dile uyar; Ayarlar'dan **Otomatik / Türkçe / English** (Aşama 6 ile birlikte yapıldı).
- [x] **Aşama 9 — Kurulum + ikonlar + bellek:** Exe açılınca **kendiliğinden kurulur** (kurulum klasörü dışından açıldıysa kendini kopyalar, eski sürümün üstüne yazar, kurulu kopyayı başlatır; kurulamazsa olduğu yerden çalışır ve Ayarlar'da "Kur" çıkar). Ayarlar'da **Kurulum**: "Kur" (exe → `%LOCALAPPDATA%\Programs\Penguin`, Başlat menüsü kısayolu, HKCU Yüklü uygulamalar kaydı; yönetici gerekmez) ve "Kaldır" (kısayol, Run kaydı, uygulama kaydı, `%APPDATA%\Penguin`; kurulum klasörü Penguin kapandıktan sonra, sadece tam yol eşleşirse silinir). Windows Ayarlar'daki "Kaldır" da çalışır (`--kaldir-penguin`). Tüm pencerelerde ve görev çubuğunda penguen ikonu. "Konuşma balonları" aç/kapa ayarı. Bellek: pencere kapanınca, uykuya dalınca ve açılıştan 8 sn sonra çalışma kümesi Windows'a geri verilir. ✅ Ölçüm: uyurken ~3 MB (Görev Yöneticisi "Bellek"), boşta %0 CPU.
- [x] **Aşama 10 — Eğlence animasyonları + ad:** Oturan penguen 1 dk dokunulmazsa bir kez rastgele bir animasyon oynar (art arda aynısı gelmez): kulaklıkla müzik (notalar uçar), kitap okuma (sayfa çevirir), dizüstünde kod yazma ("</>" belirir) — hepsi penguenin kendi karesinin içinde, pencere hiç kıpırdamaz; sonradan kaçma yerine **öpücük** (kalp uçurur) ve **arkadaş** (küçük mor penguen gelir, kalp atarlar) eklendi; tıklayınca / sürükleyince hemen biter. Ek timer yok: uyanıkken çalışan 8 FPS timer kullanılır, 2. dakikada yine uyur (CPU %0). Yeni kareler `tools/SpriteGen` (C#) ile mevcut karelerin üstüne çizilir. Arayüzde karakterin adı her yerde "Penguin".
- [x] **Aşama 11 — Daha çok eğlence + yayın:** 6 yeni animasyon: paytak paytak sağa sola gezinti (penguen 40×40 karesinin içinde en fazla 5 px kayar), dans, hapşırma, balık yeme, sakız balonu, kartopu jonglörlüğü (toplam 11). Animasyonlar tek bir tabloda (sprite satırı, kare sırası, kare süresi); sprite sheet satır başına 8 kare. Bellek: uyanıkken ~1,5 MB (açılış sonrası bırakma ile). README'ye animasyon vitrini (`docs/images/animations.png`, SpriteGen üretir). GitHub: açıklama, konular, v1.2.0 Release (`Penguin.exe`).
- [x] **Aşama 12 — Güvenlik denetimi + yeni README:** Yönetici yardımcılarına junction/symlink saldırılarına karşı `SafeFile` katmanı: dosyalar bağlantı takip edilmeden açılır, gerçek yol tanıtıcıdan doğrulanır, silme/yazma aynı tanıtıcıyla (TOCTOU yok); yolun hiçbir üst klasörü bağlantı olamaz; log/sonuç/yedek yazmaları hard link ve junction tuzaklarına kapalı; `reg.exe` yerine kendi `.reg` yedekleyici; explorer/notepad/cmd/timeout/winget tam yolla; kaldırırken sadece gerçek Penguin süreçleri kapatılır. 27 saldırı testi geçti (`SECURITY.md`). README İngilizce (`README.md`) + Türkçe (`README.tr.md`), en üstte dil seçimi ve indirme bağlantısı, nefes alan penguen GIF'i, animasyon GIF'i ve yeni ekran görüntüleri (`docs/images/en`, `docs/images/tr`).
- [x] **Aşama 13 — Kendini güncelleme + v1.3.0:** `SelfUpdate`: açılışta günde en fazla 1 kez GitHub'daki son sürüme bakar, varsa "Güncelle" diye sorar, indirip doğrular, kendini kurar ve yeniden açılır; Ayarlar › Kurulum'da açma/kapama. Kurulum, güncellemede kilitli eski exe için birkaç saniye tekrar dener. v1.3.0 Release.
- [x] **Aşama 14 — Sürüm görünür + v1.3.1:** Ayarlar › Kurulum'da kurulu sürüm ve son denetim zamanı; "Şimdi denetle" düğmesi (tam ekran/gizli olsa da bakar, güncelse "Güncelim!" der). v1.3.1 Release ile kendini güncelleme gerçek kullanımda denendi. v1.3.2: güncelleme sorusu her zaman en önde açılır (pencerelerin arkasında kalmaz), denetim sonucu log'a yazılır. v1.3.3: ekran görüntüsü dosya tamamen yazılınca panoya alınır (yarım/gri ve kaçan görüntüler giderildi); seçince kopyala kendi thread'inde, pano değişmezse Ctrl+C tekrar denenir; tam ekran durumu takılı kalmaz (ön plan değişiminde doğrulanır); güncelleme denetimi uykudan uyanınca ve tam ekran bitince de yapılır (günde en fazla 1).

## 9. İleride (şimdilik YAPMA)

- Nova sesli asistanla entegrasyon (penguen Nova'nın yüzü olur)
- Birden fazla karakter / kostüm

---

# 10. Mac sürümü (`mac/` klasörü)

Windows kodu (WinForms, P/Invoke, registry) Mac'te çalışmaz; Mac sürümü aynı fikirle **sıfırdan, yerel** yazılır. Aynı kurallar geçerli: performans bütçesi (Etkinlik Monitörü → "Bellek" < 30 MB, uyurken CPU %0), NuGet/paket yok, internete sadece kullanıcı isteyince, temizlikte bölüm 5'in Mac karşılığı zorunlu.

## 10.1 Teknoloji

- **Swift + AppKit** (SwiftUI/Electron/WebView YOK — daha çok RAM). Dış paket yok, sadece Apple'ın kendi kütüphaneleri.
- Swift Package (`mac/Package.swift`), Xcode projesi gerekmez. `mac/build.sh` derler ve `mac/build/Penguin.app` paketini kurar (ad-hoc imzalı).
- Dock'ta ve Cmd+Tab'da görünmez (`LSUIElement`). Pencere: kenarlıksız, şeffaf `NSPanel`, tüm masaüstlerinde (Spaces) görünür.
- Sprite sheet aynı: `src/Penguin/assets/penguin.png` (40×40 kareler), `NearestNeighbor` (interpolation none) ile 2× çizilir.
- Animasyon: tek `Timer`, 8 FPS; uyurken durur.
- Ayarlar: `~/Library/Application Support/Penguin/settings.json`.

## 10.2 Windows → Mac karşılıkları

| Windows | Mac |
|---|---|
| Görev çubuğunun üstü | Dock'un üstü, sağ alt (`NSScreen.visibleFrame`) |
| Sistem tepsisi ikonu | Menü çubuğu ikonu (`NSStatusItem`) |
| Windows Search | Spotlight (`NSMetadataQuery`) + Masaüstü/Belgeler/İndirilenler yedek tarama |
| Registry'deki yüklü programlar | `/Applications`, `~/Applications` içindeki `.app`'ler (bundle id, ad, üretici) |
| `%APPDATA%`, `%LOCALAPPDATA%`… | `~/Library/Application Support`, `Caches`, `Preferences`, `Containers`, `Group Containers`, `Saved Application State`, `Logs`, `HTTPStorages`, `WebKit`, `LaunchAgents` |
| Çöp Kutusu | `FileManager.trashItem` (geri alınabilir) |
| Bluetooth/Razer pil | IOKit kayıt defterindeki `BatteryPercent` (Bluetooth fare/klavye/kulaklık) |
| Windows Update + winget | `softwareupdate -l` + (kuruluysa) `brew outdated` — sadece butonla |
| Program kaldır | `.app`'i Çöp'e at + artıklarını tara |
| HKCU Run | Giriş öğesi (`SMAppService.mainApp`) |
| Tam ekran algılama (appbar) | Olay tabanlı: aktif masaüstü/uygulama değişince bakılır, sürekli kontrol yok |

## 10.3 Mac güvenlik kuralları (bölüm 5'in karşılığı)

- Asla aday olmaz: Masaüstü, Belgeler, İndirilenler, Resimler, Filmler, Müzik, iCloud Drive (`~/Library/Mobile Documents`), Fotoğraflar arşivi, korunan klasörler.
- Asla dokunulmaz: `/System`, `/usr`, `/bin`, `/sbin`, `/Library/Apple`, `com.apple.*` ile başlayan her şey, Penguin'in kendi klasörü, çalışan bir uygulamanın klasörü.
- Proje koruması aynı (`.git`, `Package.swift`, `*.xcodeproj`, `package.json`, Unity `Assets`+`ProjectSettings`…).
- Yol doğrulaması, silmeden önce yeniden doğrulama, sembolik bağlantı takip etmeme, log (`~/Library/Application Support/Penguin/log.txt`) aynen geçerli.
- Yönetici izni isteyen yerler (`/Library/...`) varsayılan işaretsiz.

## 10.4 Mac aşamaları

- [x] **Aşama M1 — İskelet:** Swift Package, `build.sh` → `Penguin.app` (Dock'ta görünmez). Kenarlıksız şeffaf pencere, Dock'un üstünde sağ altta sabit penguen, sürükleme, sağ tık → Çıkış. RAM ölçümü. ✅ Ölçüm: ~11 MB bellek, boşta %0 CPU, uygulama 91 KB.
- [x] **Aşama M2 — Canlanma:** Durum makinesi (oturma, uyuma, zıplama, 11 eğlence animasyonu) Windows'takiyle aynı; uyurken timer durur (CPU %0). ✅ Ölçüm: uyanıkken %0,2–0,3 CPU / 11 MB, uyurken %0 CPU (20 sn'de hiç CPU zamanı yok) / 10 MB. Kareler katman içeriği olarak verilir (çizim yok, `nearest` ölçekleme).
- [x] **Aşama M3 — Menü + menü çubuğu ikonu:** Sol tık menüsü, menü çubuğu ikonu (Göster/Gizle, Çıkış), tam ekranda gizlenme. ✅ Menü penguenin üstünde açılır (sol/sağ tık), menü çubuğunda Gizle/Göster, "Penguin'i yerine getir", Çıkış. Tam ekran: pencere `.fullScreenNone` ile tam ekran masaüstlerine hiç taşınmaz (anında kaybolur; bu olmadan Dock'ta görünmeyen uygulamaların pencereleri tam ekranda da görünür). Timer'ları durdurmak için olay tabanlı algılama: masaüstü/uygulama değişince 1,5 sn'lik kısa kontrol serisi; işaret = Dock'un ekranı kaplayan penceresi yok + ekran genişliğinde alt kenara inen pencere var (çentikli ekran ve Chrome'un ayrı araç çubuğu pencereleri için). ~13 MB.
- [x] **Aşama M4 — Dosya bul:** Spotlight + yedek tarama; çift tık → aç, sağ tık → Finder'da göster. ✅ Spotlight (ev klasörü + /Applications, `~/Library` ve gizli klasörler hariç; tek seferlik sorgu, sonuçlar gelince durur) + Masaüstü/Belgeler/İndirilenler taraması, birleştirilip en yeniye göre sıralanır (en çok 500). I/İ/ı ve aksan duyarsız, çok kelime = hepsi adda. Penguenli başlık, dosya ikonları, okunur yol, göreli tarih, boş durum ekranları, ↩ / ⌘↩ / ⌘C / esc. Arama ~0,1 sn. Tek kelimede Spotlight çökmesi testte yakalanıp düzeltildi. Menü yazıları iki dilli (`L.t`).
- [x] **Aşama M5a — Artık tarama:** Yüklü uygulamalar (bundle id, ad, üretici) ile `~/Library` altındaki klasörleri eşleştirir; KnownApps (🟢), uzun süredir dokunulmamış sahipsiz klasörler (🟢), diğer sahipsizler (🟡). Ek çöp: önbellekler, eski günlükler, çökme raporları. Sadece gösterir, silmez. ✅ Sahip listesi: /Applications (+alt klasör), ~/Applications, çalışan uygulamalar (yardımcı uygulamalar dahil), PATH komutları, imza takım kimlikleri (Group Containers), macOS bileşen adları + sistemin LaunchAgents/LaunchDaemons program adları. Düz adlara sadece Application Support/Caches/Logs'ta bakılır. Korunan: com.apple.*, is.workflow (Kestirmeler), UUID'ler, iPhone yedekleri, iCloud, tarayıcı profilleri, küçük harfli "…d" servis adları; proje/sembolik bağlantı içerenler çıkar. 🟢: KnownApps (29 uygulama) ya da 30/90 gündür dokunulmamış sahipsiz (Application Support/Containers/Group Containers hariç); son 7 günde değişen hiçbir şey 🟢 olmaz. Gruplar: 🟢 / 🟡 / önbellekler ve raporlar / geliştirici önbellekleri, kapalı gelir. Bu Mac'te 57 kalem, ~3,5 sn; testte Apple servisleri (contactsd vb.) ve bugün kullanılan GitKraken CLI 🟢 çıkıyordu, düzeltildi.
- [x] **Aşama M5b — Onaylı temizlik:** Çöp'e gönderme, silmeden önce yeniden doğrulama, log, güvenlik testleri (sahte proje klasörü, korunan yollar). ✅ Onay penceresi (Çöp / kalıcı ayrımı, varsayılan Vazgeç). Silmeden hemen önce sıfırdan doğrulama: `cleanPath` (`standardizingPath` yolu sessizce değiştirdiği için kullanılmaz; `.`, `..`, `//` reddedilir), yasak yollar, sembolik bağlantı, tarama kökünün doğrudan altı ya da KnownApps yolu, korunan ad, proje, çalışan uygulama. Artıklar Çöp'e, önbelleklerin sadece içi silinir (bağlantı hedefleri korunur). log.txt O_NOFOLLOW + tek bağlantı kontrolünden sonra kısaltma. Sahibi kullanıcı olmayan (root) öğeler listelenmez; Containers/Group Containers Tam Disk Erişimi ister → yoksa 🔒, işaretsiz, "Ayarları aç" uyarısı. Sahte ev klasöründe 34/34 güvenlik testi geçti. İlk gerçek temizlik: 36 öğe Çöp'e, 74 çökme raporu, 11,5 MB. `build.sh` Apple Development sertifikası varsa onunla imzalar (izinler derlemeler arasında kalıcı).
- [x] **Aşama M6 — Cihaz şarjları:** 4 kaynak: Bluetooth (system_profiler, AirPods sol/sağ/kutu dahil), IOKit BatteryPercent, Razer (HID özellik raporu), standart HID pil kullanımı (0x06/0x20, 0x85/0x65-66; HyperX vb.). Sadece pencere açılınca/yenilenince okunur.
  - ✅ Örnek verilerle doğrulandı; gerçek cihazla (AirPods, HyperX, Razer) Mac testi sonra yapılacak.
  - Windows'a da eklendi: Bluetooth LE Pil Servisi (GATT 0x180F/0x2A19) ve standart HID pil kullanımı. Önceden sadece Razer ve klasik Bluetooth özelliği okunuyordu. Windows'ta derlenip test edilecek.
- [x] **Aşama M7a — Güncellemeler:** Çevrimdışı "Bu Mac" raporu (model, işlemci, bellek, macOS, disk, pil sağlığı; seri no gösterilmez). Butonla: `softwareupdate -l` (kurulum Sistem Ayarları'na bırakılır, asla yeniden başlatmaz) + Homebrew `outdated --json=v2` (kullanıcının kurdukları seçili, yardımcı paketler ayrı ve seçisiz, sabitlenmişler gizli); onaydan sonra sırayla `brew upgrade` (tam yol, kabuk yok, girdi /dev/null, ad doğrulaması); güncelleme sürerken pencere kapanmaz. App Store için "App Store'u aç".
- [x] **Aşama M7b — Program kaldır:** /Applications ve ~/Applications (+1 alt klasör) uygulamaları; son açılma (Spotlight `kMDItemLastUsedDate`), boyut (arka planda, pencere açıkken), arama, sıralama (2+ ay açılmayanlar turuncu). Onaydan sonra: açıksa kibarca kapat (zorla değil), `.app` Çöp'e (kullanıcının değilse Finder'a taşıtılır, şifreyi macOS sorar), hemen ardından aynı onayla o uygulamanın artıkları da Çöp'e taşınır (Temizlik açılmaz; aynı üreticinin başka uygulaması yüklü olsa da bulunur; proje içerenler hariç, her yol Cleaner'da yeniden doğrulanır, Tam Disk Erişimi gerekenler atlanıp bildirilir). Üreticinin kendi kaldırıcısı varsa önerilir; bitene kadar 2 sn'de bir beklenir (en fazla 20 dk). Apple sistem uygulamaları, korumalı paketler, sembolik bağlantılar ve Penguin'in kendisi listelenmez. 24 test + 34 temizlik testi geçti.
- [x] **Aşama M8 — Ayarlar:** Dil (Otomatik/Türkçe/English, menü hemen değişir), Mac açılınca başlasın (`SMAppService`, macOS'un kendi giriş öğesi), boyut (60/80/112 nokta, piksel bozulmadan), yerini hatırla (sürükleme bitince kaydedilir; ekran yoksa varsayılan yer), konuşma balonları (temizlik, program kaldırma, güncelleme, ilk selam; tek seferlik zamanlayıcı, kapanınca bırakılır), pencerelerin üstünde dursun, tam ekranda gizlen. Her değişiklik hemen uygulanır; eski `settings.json` eksik alanlarla da okunur. ~13 MB.
  - Windows'taki ayarların hepsi, Mac'in kendi görünümüyle (Sistem Ayarları gibi gruplu kutular): + **Şarj süresi tahmini** (30 dk'da bir HAFİF okuma: Razer'a bilinen tek soru, standart HID'de sadece daha önce pil veren; pencere okuyorsa tur atlanır; geçmiş `battery-history.json`; şarjdayken pencere açıkken 20 sn'de bir yenileme; %15 altında bir kez balon), **Seçtiğim metni otomatik kopyala** (Erişilebilirlik ile seçili metin OKUNUR, tuşa basılmaz; şifre alanı/Penguin/değiştirici tuşlar hariç; tam ekranda kapalı), **Ekran görüntülerini panoya al** (ekran görüntüsü klasörü dosya olayıyla izlenir, sadece `kMDItemIsScreenCapture` işaretli yeni dosyalar), **Kurulum** (sürüm, Finder'da göster, Penguin'i kaldır).
- [x] **Aşama M9 — Cila + dağıtım:** Uygulama ikonu (.icns), README'ye Mac bölümü, GitHub Release'e `Penguin-mac.zip`, kendini güncelleme. ✅ Evrensel ikili (arm64 + x86_64), Apple Development imzası, `mac/package.sh` → `Penguin-mac.zip` (~1,2 MB). Mac sürümleri `mac-vX.Y.Z` etiketli ve `--latest=false` ile yayınlanır (Windows'un `releases/latest` → Penguin.exe güncellemesi etkilenmez). Kendini güncelleme: açılıştan 15 sn sonra, günde en fazla 1 kez tek GitHub isteği; sorar; indirileni doğrular (paket kimliği, sürüm, boyut, `codesign --verify --deep --strict`, çalışan Penguin'le aynı geliştirici ekibi); eskisini Çöp'e atıp yenisini açar. Ayarlar › Kurulum'dan kapatılabilir / "Şimdi denetle". Yeni Mac sürümü: `build.sh`'taki VERSION'ı artır → `./mac/package.sh` → `gh release create mac-vX.Y.Z mac/build/Penguin-mac.zip --latest=false` → README'deki Mac linkini yeni etikete çevir.
