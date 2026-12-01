# Security / Güvenlik

[English](#english) · [Türkçe](#türkçe)

## English

### Threat model

Penguin deletes files, uninstalls programs and installs updates, so it is built on the assumption that **anything a normal (non-admin) process can write may be hostile**: folders in `%TEMP%` and `%APPDATA%`, registry entries under `HKCU`, and file names in general. The short-lived admin helpers that Penguin starts via UAC (`--temizle-yonetici`, `--guncelle-yonetici`, `--kaldir-yonetici`) are the main target, because a bug there could let other software turn "delete a temp file" into "delete a system file as admin".

### Protections

| Area | Protection |
|---|---|
| Admin helpers | Accept a job file only from the user's own `%TEMP%\Penguin`; `..` and junction tricks are rejected. They **don't trust the list**: every path is re-validated, the uninstall entry is re-read from the registry, and Windows Update is searched again. |
| Junction / symlink attacks | A path is never a candidate if it, or **any parent folder**, is a junction or symlink. Each file is opened **without following links**, its real location is checked through the file handle, and it is deleted **through that same handle**. Even if a folder is swapped for a link between check and delete (TOCTOU), nothing outside the junk location is touched. |
| Writing as admin | The log, the result files and the registry backup are written with the same handle check. If the file is a link, a hard link to another file, or points anywhere other than the expected folder, nothing is written; a file created in the wrong place is removed straight away. Result files are only ever created new, never overwritten. |
| Registry | The only key Penguin deletes is a single program's own uninstall entry, and only after a full `.reg` backup in `%APPDATA%\Penguin\yedek` (written by Penguin itself, no `reg.exe`). Key names containing `\`, `/` or `..` are refused. |
| Starting programs | `explorer`, `notepad`, `cmd`, `timeout` and `winget` are started by their full system path, never looked up in the app or current folder. Update IDs passed to winget are validated. |
| Delete rules | Windows, Microsoft and driver folders, personal folders and anything containing a project are never candidates; program leftovers go to the Recycle Bin. See [PLAN.md](PLAN.md) section 5. |
| Network | No telemetry, no background connections. The network is used only when you press "Check for updates", and for one self-update check a day on startup (can be turned off). |
| Self-update | One HTTPS request to the GitHub Releases API; asks before installing. The exe is downloaded only over HTTPS from GitHub hosts (redirects elsewhere are refused) and must match the size GitHub reports, start with an `MZ` header, have product name "Penguin" and the exact version of the release tag. |
| Uninstalling Penguin | Closes only processes that really are Penguin (checked by path), and removes only its own exact install folder. |

### Tests

Every protection above was tested by actually attacking it (27 tests, all passing):

- a file inside a junction that points to another folder → **not deleted**
- a junk folder that is itself a junction → **refused**
- a log file that is a hard link to another file → **not written**
- a result file in a folder that is a junction → **not written, nothing left at the target**
- an existing file as a result file → **not overwritten**
- job files outside `%TEMP%\Penguin`, via `..\`, or through a junction → **rejected by all three admin helpers**
- uninstall key names `""`, `..\Run`, `a/b`, `x\..\..\Run` → **rejected**
- a file that is in use → skipped, no crash; read-only junk → deleted
- registry backup round trip through `reg import` (text, quotes, Unicode, expand, multi-string, DWORD, QWORD, binary, multi-line, subkeys) → **identical**

### Known limits

- Penguin is installed per user (`%LOCALAPPDATA%\Programs\Penguin`, no admin needed). Like every per-user app, software that already runs as you could replace the exe; Windows shows the program in the UAC prompt, so only approve UAC when you started the action yourself.
- The exe is not code-signed, so Windows SmartScreen may warn on first run. Self-update therefore trusts the GitHub account that publishes the releases.

### Reporting a vulnerability

Please open a GitHub issue **without** exploit details and ask for a private contact, or use GitHub's private vulnerability reporting on this repository.

---

## Türkçe

### Tehdit modeli

Penguin dosya siler, program kaldırır ve güncelleme kurar. Bu yüzden şu varsayımla yazıldı: **normal (yönetici olmayan) bir sürecin yazabildiği her şey düşmanca olabilir**: `%TEMP%` ve `%APPDATA%` klasörleri, `HKCU` kayıtları, dosya adları. En önemli hedef, Penguin'in UAC ile açtığı kısa ömürlü yönetici yardımcılarıdır (`--temizle-yonetici`, `--guncelle-yonetici`, `--kaldir-yonetici`). Oradaki bir hata, başka bir yazılımın "geçici dosyayı sil" işini "sistem dosyasını yönetici olarak sil"e çevirmesine izin verebilirdi.

### Korumalar

| Alan | Koruma |
|---|---|
| Yönetici yardımcıları | İş dosyasını sadece kullanıcının kendi `%TEMP%\Penguin` klasöründen kabul eder; `..` ve junction hileleri reddedilir. **Listeye güvenmez**: her yol yeniden doğrulanır, kaldırma kaydı kayıt defterinden yeniden okunur, Windows Update yeniden aranır. |
| Junction / symlink saldırıları | Yolun kendisi ya da **herhangi bir üst klasörü** junction/symlink ise aday olamaz. Her dosya **bağlantı takip edilmeden** açılır, gerçek konumu dosya tanıtıcısı (handle) üzerinden kontrol edilir ve **aynı tanıtıcıyla** silinir. Kontrolle silme arasında klasör bir bağlantıyla değiştirilse bile (TOCTOU) çöp konumu dışındaki hiçbir şeye dokunulmaz. |
| Yönetici olarak yazma | Log, sonuç dosyaları ve kayıt yedeği aynı tanıtıcı kontrolüyle yazılır. Dosya bir bağlantıysa, başka bir dosyaya hard link ise ya da beklenen klasörden başka bir yeri gösteriyorsa hiçbir şey yazılmaz; yanlış yerde oluşan dosya hemen geri silinir. Sonuç dosyaları her zaman yeni oluşturulur, asla üstüne yazılmaz. |
| Kayıt defteri | Penguin'in sildiği tek anahtar bir programın kendi kaldırma kaydıdır; o da `%APPDATA%\Penguin\yedek` klasörüne tam `.reg` yedeği alındıktan sonra (yedeği Penguin kendisi yazar, `reg.exe` yok). İçinde `\`, `/` ya da `..` geçen anahtar adları reddedilir. |
| Program başlatma | `explorer`, `notepad`, `cmd`, `timeout` ve `winget` tam sistem yoluyla başlatılır; uygulama ya da çalışma klasöründe aranmaz. winget'e giden güncelleme kimlikleri doğrulanır. |
| Silme kuralları | Windows, Microsoft ve sürücü klasörleri, kişisel klasörler ve içinde proje olan hiçbir şey aday olamaz; program artıkları Çöp Kutusu'na gider. Bkz. [PLAN.md](PLAN.md) bölüm 5. |
| Ağ | Telemetri yok, arka planda bağlantı yok. İnternet sadece "Güncellemeleri kontrol et"e bastığında ve açılışta günde bir kez kendini güncelleme kontrolünde kullanılır (kapatılabilir). |
| Kendini güncelleme | GitHub Releases API'ye tek HTTPS isteği; kurmadan önce sorar. Exe sadece HTTPS ile GitHub sunucularından indirilir (başka yere yönlendirme reddedilir); boyutu GitHub'ın bildirdiğiyle tutmalı, `MZ` başlığıyla başlamalı, ürün adı "Penguin" ve sürümü Release etiketiyle birebir aynı olmalı. |
| Penguin'i kaldırma | Sadece gerçekten Penguin olan süreçleri kapatır (yoluna bakarak) ve sadece kendi kurulum klasörünü siler. |

### Testler

Yukarıdaki her koruma gerçekten saldırılarak denendi (27 test, hepsi geçti):

- başka klasörü gösteren bir junction içindeki dosya → **silinmedi**
- kendisi junction olan çöp klasörü → **reddedildi**
- başka bir dosyaya hard link olan log → **yazılmadı**
- junction olan klasördeki sonuç dosyası → **yazılmadı, hedefte dosya kalmadı**
- sonuç dosyası olarak var olan bir dosya → **üstüne yazılmadı**
- `%TEMP%\Penguin` dışındaki, `..\` ile ya da junction üzerinden gelen iş dosyaları → **üç yönetici yardımcısı da reddetti**
- kaldırma anahtar adları `""`, `..\Run`, `a/b`, `x\..\..\Run` → **reddedildi**
- kullanımdaki dosya → atlandı, çökme yok; salt okunur çöp → silindi
- kayıt yedeği `reg import` ile geri yüklendi (metin, tırnak, Türkçe karakter, expand, multi-string, DWORD, QWORD, binary, çok satır, alt anahtar) → **birebir aynı**

### Bilinen sınırlar

- Penguin kullanıcıya özel kurulur (`%LOCALAPPDATA%\Programs\Penguin`, yönetici izni gerekmez). Kullanıcıya özel kurulan her uygulamada olduğu gibi, zaten senin adına çalışan bir yazılım exe'yi değiştirebilir. Windows, UAC penceresinde programı gösterir; UAC'yi sadece işlemi sen başlattıysan onayla.
- Exe kod imzalı değil, bu yüzden Windows SmartScreen ilk açılışta uyarabilir. Bu yüzden kendini güncelleme, Release'leri yayınlayan GitHub hesabına güvenir.

### Açık bildirme

Lütfen açığın ayrıntılarını yazmadan bir GitHub issue açıp özel iletişim iste ya da bu depodaki GitHub "private vulnerability reporting" özelliğini kullan.
