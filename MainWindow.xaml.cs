using Microsoft.Win32;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ToprakConnect;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _approvalTimer;
    private SessionBrokerClient? _broker;
    private HostInvite? _hostInvite;
    private bool _checkingRequests;
    private string _serverUrl;

    public MainWindow()
    {
        InitializeComponent();
        _serverUrl = BrokerSettings.LoadServerUrl();
        LocalIdText.Text = "Sunucu bekleniyor";
        AccessCodeText.Text = "—";
        _approvalTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _approvalTimer.Tick += ApprovalTimer_Tick;
        Loaded += MainWindow_Loaded;
        Closed += (_, _) =>
        {
            _approvalTimer.Stop();
            _broker?.Dispose();
        };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e) =>
        await InitializeBrokerAsync();

    private async Task InitializeBrokerAsync()
    {
        _approvalTimer.Stop();
        _broker?.Dispose();
        _broker = null;
        _hostInvite = null;
        LocalIdText.Text = "—";
        AccessCodeText.Text = "—";

        if (!Uri.TryCreate(_serverUrl, UriKind.Absolute, out var serverUri) ||
            (serverUri.Scheme != Uri.UriSchemeHttps && serverUri.Scheme != Uri.UriSchemeHttp) ||
            (serverUri.Scheme == Uri.UriSchemeHttp && !serverUri.IsLoopback))
        {
            ConnectionStatusText.Text = "Sunucu adresi geçersiz. İnternet sunucusu için HTTPS kullanın.";
            return;
        }

        _broker = new SessionBrokerClient(_serverUrl);
        ConnectionStatusText.Text = "Sunucuya bağlanılıyor…";
        try
        {
            _hostInvite = await _broker.CreateHostAsync();
            LocalIdText.Text = _hostInvite.Id;
            AccessCodeText.Text = _hostInvite.JoinCode;
            ConnectionStatusText.Text = $"Davet hazır. Son kullanma: {_hostInvite.ExpiresAt.ToLocalTime():HH:mm}.";
            _approvalTimer.Start();
        }
        catch (HttpRequestException)
        {
            _hostInvite = null;
            ConnectionStatusText.Text = "Sunucuya ulaşılamadı. Sunucuyu başlatıp Ayarlar'dan adresini kontrol edin.";
        }
        catch (TaskCanceledException)
        {
            _hostInvite = null;
            ConnectionStatusText.Text = "Sunucu yanıt vermedi. Adresi ve bağlantıyı kontrol edin.";
        }
    }

    private void CopyId_Click(object sender, RoutedEventArgs e)
    {
        if (_hostInvite is null)
        {
            ConnectionStatusText.Text = "Kopyalanacak davet yok; önce sunucuya bağlanın.";
            return;
        }

        Copy(_hostInvite.Id, "Bilgisayar ID'si kopyalandı.");
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (_hostInvite is null)
        {
            ConnectionStatusText.Text = "Kopyalanacak erişim kodu yok; önce sunucuya bağlanın.";
            return;
        }

        Copy(_hostInvite.JoinCode, "Erişim kodu kopyalandı.");
    }

    private static void Copy(string value, string message)
    {
        Clipboard.SetText(value);
        MessageBox.Show(message, "Toprak Connect", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void FocusRemoteConnection()
    {
        RemoteConnectionPanel.BringIntoView();
        RemoteIdInput.Focus();
    }

    private void Connect_Click(object sender, RoutedEventArgs e) => FocusRemoteConnection();

    private async void ConnectNow_Click(object sender, RoutedEventArgs e)
    {
        if (_broker is null)
        {
            ConnectionStatusText.Text = "Sunucuya bağlanılamıyor. Ayarlar'dan çalışan bir sunucu adresi girin.";
            return;
        }

        var id = RemoteIdInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(id))
        {
            ConnectionStatusText.Text = "Bağlanmak için bilgisayar ID'sini girin.";
            RemoteIdInput.Focus();
            return;
        }

        if (!id.All(character => character is >= '0' and <= '9' or ' ' or '-'))
        {
            ConnectionStatusText.Text = "ID yalnızca rakamlardan, boşluklardan ve tirelerden oluşmalı.";
            RemoteIdInput.Focus();
            return;
        }

        var digitCount = id.Count(character => character is >= '0' and <= '9');
        if (digitCount < 6 || digitCount > 15)
        {
            ConnectionStatusText.Text = "Bilgisayar ID'si 6–15 rakam içermeli.";
            RemoteIdInput.Focus();
            return;
        }

        var joinCode = RemotePasswordInput.Password.Trim();
        if (string.IsNullOrWhiteSpace(joinCode))
        {
            ConnectionStatusText.Text = "Karşı bilgisayarda görünen erişim kodunu girin.";
            RemotePasswordInput.Focus();
            return;
        }

        try
        {
            var request = await _broker.RequestJoinAsync(
                new string(id.Where(character => character is >= '0' and <= '9').ToArray()),
                joinCode);
            ConnectionStatusText.Text = "Bağlantı isteği karşı bilgisayarın onayı bekliyor…";

            while (DateTimeOffset.UtcNow < request.ExpiresAt)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                var status = await _broker.GetRequestStatusAsync(request);
                if (status == "approved")
                {
                    ConnectionStatusText.Text = "İstek onaylandı. Güvenli uzak oturum açılıyor…";
                    var remoteWindow = new RemoteSessionWindow(_serverUrl, request.RequestId, request.RequestToken, isHost: false);
                    remoteWindow.Show();
                    return;
                }

                if (status == "denied")
                {
                    ConnectionStatusText.Text = "Karşı bilgisayar bağlantı isteğini reddetti.";
                    return;
                }
            }

            ConnectionStatusText.Text = "Onay isteğinin süresi doldu. Yeni bir davet kodu isteyin.";
        }
        catch (HttpRequestException)
        {
            ConnectionStatusText.Text = "İstek gönderilemedi. Sunucu adresini ve bağlantıyı kontrol edin.";
        }
        catch (UnauthorizedAccessException)
        {
            ConnectionStatusText.Text = "Erişim kodu yanlış veya daha önce kullanılmış.";
        }
        catch (KeyNotFoundException)
        {
            ConnectionStatusText.Text = "Bilgisayar ID'si bulunamadı veya davetin süresi doldu.";
        }
        catch (InvalidOperationException exception)
        {
            ConnectionStatusText.Text = exception.Message;
        }
        catch (TaskCanceledException)
        {
            ConnectionStatusText.Text = "Sunucu yanıt vermedi; bağlantı isteği tamamlanamadı.";
        }
    }

    private async void ApprovalTimer_Tick(object? sender, EventArgs e)
    {
        if (_checkingRequests || _broker is null || _hostInvite is null)
            return;

        _checkingRequests = true;
        try
        {
            var requests = await _broker.GetPendingRequestsAsync(_hostInvite);
            foreach (var request in requests)
            {
                var decision = MessageBox.Show(
                    $"Yeni bağlantı isteği alındı.\nİstek kodu: {request.RequestId}\n\nBu bağlantı isteğini kabul ediyor musunuz?",
                    "Bağlantı izni",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                var approve = decision == MessageBoxResult.Yes;
                await _broker.DecideAsync(_hostInvite, request.RequestId, approve);
                ConnectionStatusText.Text = approve
                    ? "İstek onaylandı. Uzak ekran oturumu hazırlanıyor…"
                    : "Bağlantı isteği reddedildi.";
                if (approve)
                {
                    var remoteWindow = new RemoteSessionWindow(_serverUrl, request.RequestId, _hostInvite.HostToken, isHost: true);
                    remoteWindow.Show();
                }
            }
        }
        catch (HttpRequestException)
        {
            _approvalTimer.Stop();
            ConnectionStatusText.Text = "Sunucu bağlantısı kesildi; gelen istek denetimi durduruldu.";
        }
        catch (TaskCanceledException)
        {
            _approvalTimer.Stop();
            ConnectionStatusText.Text = "Sunucu zaman aşımına uğradı; gelen istek denetimi durduruldu.";
        }
        finally
        {
            _checkingRequests = false;
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show("Eşleştirilmiş cihaz listesi bu sürümde bulunmuyor.", "Toprak Connect");

    private void Files_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show("Dosya aktarımı, onaylanmış uzak oturum penceresindeki 'Dosya gönder' düğmesinden yapılır. Dosyalar en fazla 50 MB olabilir ve alıcı kaydetme konumunu kendisi seçer.", "Toprak Connect — Dosya Transferi", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Chat_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show("Ağ üzerinden sohbet bu sürümde bulunmuyor.", "Toprak Connect — Sohbet");

    private void Home_Click(object sender, RoutedEventArgs e) => MainScrollViewer.ScrollToTop();
    private void Connections_Click(object sender, RoutedEventArgs e) => FocusRemoteConnection();
    private void History_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show("Henüz bağlantı geçmişi yok.", "Bağlantı Geçmişi");

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var serverUrl = Microsoft.VisualBasic.Interaction.InputBox(
            "Sunucu adresini girin. İnternet sunucuları HTTPS kullanmalıdır.",
            "Toprak Connect — Sunucu Ayarları",
            _serverUrl);
        if (string.IsNullOrWhiteSpace(serverUrl))
            return;

        if (!Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback))
        {
            MessageBox.Show(
                "Geçerli bir HTTPS adresi girin. HTTP yalnızca bu bilgisayardaki localhost sunucusu için kullanılabilir.",
                "Geçersiz sunucu adresi",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _serverUrl = uri.ToString().TrimEnd('/');
        BrokerSettings.SaveServerUrl(_serverUrl);
        await InitializeBrokerAsync();
    }

    private void About_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show("Toprak Connect v1.1\nOnaylı uzak ekran, fare/klavye kontrolü ve 50 MB dosya aktarımı. Oturumu Esc veya Bağlantıyı kes düğmesiyle sonlandırabilirsiniz.", "Hakkında");

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            Maximize_Click(sender, e);
        else
            DragMove();
    }
}
