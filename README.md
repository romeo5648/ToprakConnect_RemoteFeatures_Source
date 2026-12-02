# Toprak Connect — Windows Edition

Koyu lacivert ve turkuaz tema, bağlantı çizgili T logosu ve WPF masaüstü paneli içeren C# projesi.

## Gereksinimler
- Visual Studio 2026
- Visual Studio Installer'da **.NET masaüstü geliştirme** iş yükü
- .NET 10 SDK

## Açma
1. ZIP'i bir klasöre çıkar.
2. `ToprakConnect.csproj` dosyasını Visual Studio 2026 ile aç.
3. Üstte hedef olarak `ToprakConnect` seçili olsun.
4. `Derle > Çözümü Yeniden Derle` ve ardından F5.

## EXE yayımlama
Proje klasöründe terminal aç:

```powershell
dotnet publish .\ToprakConnect.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

EXE, `bin\Release\net10.0-windows\win-x64\publish\ToprakConnect.exe` altında oluşur.

## Özellikler
- Kısa ömürlü bilgisayar ID'si ve tek kullanımlık erişim kodu
- Bağlantı başlamadan önce karşı bilgisayarda açık kullanıcı onayı
- HTTPS/WSS üzerinden WebSocket rölesi
- Onaydan sonra canlı masaüstü görüntüsü
- Uzak fare ve klavye olayları (oturum sahibi tarafından onaylandıktan sonra)
- İki yönde, alıcının kaydetme konumunu seçtiği en fazla 50 MB dosya aktarımı
- `Esc` veya **Bağlantıyı kes** ile oturumu kapatma

Ana pencerenin neon tasarımı ve mevcut görselleri korunmuştur. Gerçek uzak oturum için hem Windows uygulamasının hem `Server` broker'ının güncel sürümü dağıtılmalıdır.

Sunucuyu Visual Studio'daki `https` profiliyle başlatın; uygulamanın varsayılan adresi `https://localhost:7080` olur. Komut satırında `http://127.0.0.1:5080` kullanıyorsanız uygulamadaki **Ayarlar** bölümünden bu adresi girin. İnternet sunucusu için HTTPS adresini ayarlayın. Sunucuyu üretime açmadan önce `Server\README.md` içindeki güvenlik notlarını izleyin.

Ücretsiz deneme dağıtımı için kökteki `render.yaml` ve `Server\Dockerfile` hazırdır. Render'a bağlanacak özel GitHub deposu gerekir; ücretsiz servis boşta kalınca uyuyabilir ve bu prototipin bellekteki davetlerini sıfırlayabilir.

## Windows EXE oluşturma
`Build-ToprakConnect.ps1` dosyasını Windows PowerShell'de çalıştırın. Script, .NET 10 SDK'yı kontrol eder ve `win-x64` için tek dosyalı, self-contained EXE yayımlar. Ayrıca `.github/workflows/windows-build.yml` GitHub Actions iş akışı, depoya push edildiğinde Windows üzerinde EXE üretip `ToprakConnect-win-x64` adıyla artifact olarak yükler.

## Güvenlik ve test notları
Bu proje uzaktan giriş yetkisi verdiği için yalnızca tanıdığınız kişilere erişim kodu verin. İnternet kullanımında HTTPS/WSS zorunludur. Oturum sahibi her isteği ayrı ayrı onaylamalıdır; dosya alırken kaydetme penceresi karşı bilgisayarda açılır. Uzak masaüstü aktarımı işletim sistemi izinleri, UAC güvenli masaüstü, çoklu monitör, DPI ve bazı klavye düzenlerinde kısıtlanabilir. Bu kaynak paketi derlenip iki gerçek Windows bilgisayarında uçtan uca test edilmeden üretim ortamında güvenli/kararlı kabul edilmemelidir. Render'da `Server` güncellendikten sonra istemcilerin de yeni sürümle yayımlanması gerekir.
