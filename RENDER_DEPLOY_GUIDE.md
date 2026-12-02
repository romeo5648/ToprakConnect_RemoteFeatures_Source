# Toprak Connect — Render dağıtım kılavuzu

Bu paket WPF istemcisini ve ASP.NET Core Session Broker/WebSocket relay sunucusunu içerir. Ana pencerenin XAML tasarımı ve Assets görselleri korunmuştur.

## Render'a dağıtım

1. GitHub'da **private** bir depo oluşturun (ör. `ToprakConnect`).
2. Bu klasörün içindeki tüm dosya ve klasörleri deponun köküne yükleyin. `render.yaml` dosyası kökte kalmalıdır.
3. Render hesabınızda GitHub bağlantısını yetkilendirin.
4. Dashboard > **New** > **Blueprint** yolunu açın.
5. Yeni private GitHub deponuzu seçin ve Blueprint'i uygulayın.
6. Render, `render.yaml` içindeki `top-connect-session-broker` Docker web servisini ve `Server/Dockerfile` dosyasını kullanarak kurulum yapar.
7. Deploy tamamlandığında servis sayfasındaki `https://...onrender.com` adresini kopyalayın.
8. Toprak Connect Windows uygulamasında **Ayarlar** bölümüne bu HTTPS adresini yapıştırın (sonunda `/` olması gerekmez). Kaydedince uygulama sunucuya bağlanıp ID ve tek kullanımlık erişim kodu alır.
9. İkinci Windows bilgisayarda da aynı HTTPS sunucu adresini Ayarlar'a girin. İlk bilgisayarın ID ve erişim kodunu ikinci bilgisayara verin. İlk bilgisayardaki kullanıcı gelen isteği açıkça onaylamalıdır.

## Render'da doğrulama

Tarayıcıda `https://SİZİN-SERVİS-ADIN.onrender.com/health` adresini açın. Beklenen yanıt: `{"status":"ok"}`. Render servisinin durumu Dashboard'da **Live** olmalıdır.

## Ücretsiz plan sınırları

Render Free web servisleri 15 dakika gelen trafik almazsa uykuya geçebilir; ilk istekte yaklaşık bir dakikalık uyanma süresi olabilir. Ücretsiz servisin dosya sistemi geçicidir ve servis yeniden başlatılır/uykuya geçer/yeniden dağıtılırsa RAM'deki davetler kaybolur. Bu nedenle bu yapı yalnızca bağlantı daveti ve onay akışını kısa test etmek içindir; kesintisiz veya üretim amaçlı uzaktan oturum için uygun değildir. Kaynak: https://render.com/docs/free

## Bu sürümde eklenen özellikler

- Kısa ömürlü ID ve tek kullanımlık erişim kodu; karşı bilgisayarda açık onay/ret
- Onaylı istekler için token doğrulamalı WebSocket relay (`/ws/host/{requestId}` ve `/ws/join/{requestId}`)
- Canlı ekran görüntüsü, uzaktan fare/klavye olayları ve iki yönlü 50 MB dosya aktarımı
- Bağlantıyı kesme ve `Esc` ile oturumu sonlandırma

## Önemli güvenlik ve dağıtım notu

Önce bu güncel paketi GitHub'a yükleyip Render'da sunucu servisini yeniden dağıtın; sonra Windows istemcisini iki bilgisayarda da güncel sürümle çalıştırın. Yalnızca HTTPS/WSS kullanın. TLS aktarım sırasında şifreleme sağlar; bu sürümde relay sunucusuna karşı uçtan uca şifreleme uygulanmamıştır. Bu nedenle güvenilmeyen sunucularda hassas ekran/dosya içeriği paylaşmayın. Host token ve erişim kodlarını kimseyle paylaşmayın. Uzaktan kontrol Windows güvenli masaüstü/UAC ekranlarını kontrol edemeyebilir. Kaynak paket derlenip iki gerçek Windows bilgisayarında uçtan uca test edilmeden üretim amaçlı güvenli/kararlı kabul edilmemelidir.
