<img src="assets/logo.svg" width="96" alt="FreshKit logo">

# FreshKit

Windows'a format attıktan sonra programları tek tek arayıp kurmayın. Listeden seçin, FreshKit sırayla kursun.

*A small Turkish-language Windows app that installs your selected programs one by one with winget, right after a fresh install.*

![FreshKit ekran görüntüsü](assets/screenshot.png)

## İndirme

**[Son sürümü indir](../../releases/latest)**: `FreshKit.exe` tek dosyadır, kurulum istemez.

Uygulama imzalı olmadığı için Windows ilk açılışta "Windows kişisel bilgisayarınızı korudu" uyarısı gösterebilir.
**Ek bilgi → Yine de çalıştır** ile açılır. Güvenmek istemezseniz kaynaktan kendiniz derleyebilirsiniz.

## Kullanım

1. Programları işaretleyin ya da hazır paket seçin: **Temel, Oyuncu, Yazılımcı, Ofis**.
2. **Seçilenleri kur**'a basın. Programlar sırayla ve sessizce kurulur.
3. Bazıları başarısız olursa **Başarısızları tekrar dene**'ye basın.

- Kurulu programlar "✓ kurulu" olarak görünür ve atlanır.
- **Innovorion Uygulamaları** (Voys, WinForge, Glowbar) GitHub'daki son sürümlerinden indirilir, GitHub'ın yayımladığı
  SHA256 ile doğrulanır. Taşınabilir olanlar `%LOCALAPPDATA%\Programs` altına kurulur ve Başlat menüsüne eklenir.
- Bilgisayarınıza uymayan araçlar (ör. NVIDIA kartı yoksa NVIDIA App) soluk görünür ve seçilemez.
  Takılı olmayan bir cihaz için kurmak isterseniz **Uyumsuzları da seçebileyim**'i işaretleyin.
- **Listeyi kaydet** ile seçiminizi USB'ye alın, bir sonraki formatta **Listeyi yükle** deyin.
- Her programda onay penceresi çıkmasın diye **Yönetici olarak yeniden başlat**'ı kullanın.
  Bazı kurucular (ör. Spotify) yönetici altında çalışmaz; onları normal modda kurun.
- **Durdur**, devam eden kurulumu bitirir, sıradakileri başlatmaz.

## Windows temizliği

**Windows temizliği** sekmesi, bilgisayarınızda bulunan yapay zeka bileşenlerini (Copilot, Recall, yapay zeka hizmeti,
Edge, Paint ve Not Defteri'ndeki yapay zeka), gereksiz hizmetleri ve hazır uygulamaları tek tek gösterir.
İstemediklerinizi seçip silebilirsiniz.

- Listeye bakmak için izin gerekmez, silmek için **yönetici izni** gerekir.
- **Uygulamalar** tüm kullanıcılardan silinir; geri isterseniz Microsoft Store'dan kurulur.
- **Hizmetler** kapatılmaz, tamamen silinir. Silmeden önce yedeği kayıt defterinde
  `HKLM\SOFTWARE\FreshKit\SilinenHizmetler` altına alınır. **Geri yükle** ile dönebilirsiniz.
- Edge, Paint, Not Defteri ve Click to Do'daki yapay zeka, programın içinde olduğu için silinemez; ayarla kapatılır ve geri açılabilir.
- Windows'un silinmesine izin vermediği sistem paketleri zorlanmaz. Büyük bir Windows güncellemesi silinenleri geri getirebilir.

## Gereksinimler

- Windows 10 veya 11 ve internet bağlantısı.
- [winget](https://aka.ms/getwinget) ("Uygulama Yükleyicisi"). Windows 11'de hazır gelir; yeni kurulumda
  Microsoft Store'dan güncellemeniz gerekebilir.

## Güvenlik

FreshKit kendisi program barındırmaz. Innovorion uygulamaları dışındaki indirme ve kurulum Microsoft'un
[winget](https://github.com/microsoft/winget-cli) aracıyla yapılır; dosya doğrulaması (hash) asla atlanmaz.
Kurulan programların lisans koşulları kurulum sırasında sizin adınıza kabul edilir.

## Program ekleme

Liste [`src/FreshKit.Core/catalog.json`](src/FreshKit.Core/catalog.json) dosyasındadır. Kimliği bulun:

```powershell
winget search "program adı"
```

Belirli donanım isteyen araçlara `"requires": ["nvidia"]` ekleyin (biri yeterlidir): `intel-cpu`, `amd-cpu`,
`nvidia`, `amd-gpu`, `intel-gpu`, `asus`, `msi`, `lenovo`, `hp`, `logitech`, `corsair`, `razer`.

Dosyaya bir satır ekleyip pull request açın:

```json
{"id": "Yayinci.Program", "name": "Program", "category": "Medya"}
```

Microsoft Store uygulamaları için `"source": "msstore"` ekleyin. winget'te hiç olmayan araçlar
(ör. NVIDIA App) için `"source": "web"` ve resmi `"url"` (https) yazın; FreshKit kurmak yerine o sayfayı açar. Kendinize özel liste için
`catalog.json` dosyasının bir kopyasını `FreshKit.exe` yanına koymanız yeterli.

## Kaynaktan derleme

[.NET SDK](https://dotnet.microsoft.com/download) 8 veya üstü gerekir.

```powershell
dotnet test tests/FreshKit.Tests
```

```powershell
dotnet build -c Release src/FreshKit
```

Çıktı: `src/FreshKit/bin/Release/net48/FreshKit.exe`

## Benzer projeler

[UniGetUI](https://github.com/Devolutions/UniGetUI), [WinUtil](https://github.com/ChrisTitusTech/winutil) ve
[Ninite](https://ninite.com). FreshKit bunlardan daha küçük: Türkçe, tek ekran, yalnızca format sonrası kurulum.

## Lisans

[MIT](LICENSE)
