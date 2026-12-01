# CLAUDE.md — Penguin projesi için talimatlar (eski adı: Pati)

Tüm plan `PLAN.md` dosyasında. İşe başlamadan önce onu oku.

## Kullanıcı hakkında
- Kullanıcı Türkçe konuşur; ona **Türkçe** cevap ver.
- Adım adım ilerlemeyi sever: **bir seferde tek aşama**. Her aşamanın sonunda nasıl test edeceğini (hangi komut, hangi menü, hangi buton) tam olarak söyle ve onay bekle.
- Bir şey karışırsa yamamak yerine temiz baştan kurmayı tercih eder.

## Kurallar
- `PLAN.md`'deki **performans bütçesi** her şeyden önemli: RAM < 30 MB, uyurken CPU %0. Bu bütçeyi bozacak bir şey ekleme (WPF, Electron, WebView, ağır NuGet paketleri, sürekli çalışan timer, arka planda disk tarama yok).
- NuGet paketi ekleme; gerekiyorsa önce kullanıcıya sor.
- İnternete bağlanan kod yazma. **İki istisna** (PLAN.md bölüm 4): (1) Güncellemeler özelliği — sadece kullanıcı "Güncellemeleri kontrol et / indir" dediğinde Windows Update ve winget çalıştırılır; (2) Penguin'in kendi güncellemesi — açılışta günde en fazla 1 kez GitHub'daki son Release'e tek istek, kurmadan önce kullanıcıya sorar, Ayarlar'dan kapatılabilir. İş bitince hiçbir bağlantı/servis/timer açık kalmaz; bunların dışında arka planda otomatik kontrol YOK.
- Temizlik özelliğinde `PLAN.md` bölüm 5'teki güvenlik kuralları **zorunlu**. Silme kodu yazarken yol doğrulamasını atlama.
- Her aşama bitince `PLAN.md`'deki ilgili kutuyu `[x]` yap ve anlamlı bir commit mesajıyla commit'le.

## Komutlar
- Derle: `dotnet build src/Penguin`
- Çalıştır: `dotnet run --project src/Penguin`
- Yayınla: `dotnet publish src/Penguin -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true`
