using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ToprakConnect;

internal sealed class RemoteSessionWindow : Window
{
    private const long MaxFileSize = 50L * 1024 * 1024;
    private readonly string _serverUrl;
    private readonly string _requestId;
    private readonly string _token;
    private readonly bool _isHost;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Image _screen = new() { Stretch = Stretch.Uniform, Focusable = true };
    private readonly TextBlock _status = new() { Foreground = Brushes.LightSkyBlue, VerticalAlignment = VerticalAlignment.Center };
    private ClientWebSocket? _socket;
    private FileStream? _incomingFile;
    private long _incomingBytes;
    private long _expectedIncomingBytes;
    private TaskCompletionSource<(bool Ok, string Message)>? _fileApproval;
    private TaskCompletionSource<(bool Ok, string Message)>? _fileCompletion;
    private int _screenWidth;
    private int _screenHeight;
    private bool _closing;

    public RemoteSessionWindow(string serverUrl, string requestId, string token, bool isHost)
    {
        _serverUrl = serverUrl;
        _requestId = requestId;
        _token = token;
        _isHost = isHost;
        Title = isHost ? "Toprak Connect — Ekranınız paylaşılıyor" : "Toprak Connect — Uzak bilgisayar";
        Width = 1100; Height = 720; MinWidth = 700; MinHeight = 480;
        Background = new SolidColorBrush(Color.FromRgb(8, 13, 24));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new DockPanel();
        var bar = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(13, 25, 42)), LastChildFill = true, Margin = new Thickness(0) };
        var send = new Button { Content = "Dosya gönder", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(10, 8, 8, 8), Background = new SolidColorBrush(Color.FromRgb(16, 63, 78)), Foreground = Brushes.White, BorderBrush = Brushes.Teal };
        send.Click += async (_, _) => await SendFileAsync();
        DockPanel.SetDock(send, Dock.Right); bar.Children.Add(send);
        var disconnect = new Button { Content = "Bağlantıyı kes", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 8, 8, 8), Background = new SolidColorBrush(Color.FromRgb(75, 29, 47)), Foreground = Brushes.White, BorderBrush = Brushes.IndianRed };
        disconnect.Click += (_, _) => Close(); DockPanel.SetDock(disconnect, Dock.Right); bar.Children.Add(disconnect);
        _status.Text = isHost ? "Güvenli oturum açılıyor… Ekranınız yalnızca bu bağlantı için paylaşılır." : "Uzak bilgisayara güvenli bağlantı kuruluyor…";
        bar.Children.Add(_status); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        if (isHost)
        {
            var hostInfo = new TextBlock { Text = "Ekran paylaşımı etkin. Bağlantıyı istediğiniz an kesebilirsiniz.", Foreground = Brushes.White, FontSize = 18, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            root.Children.Add(hostInfo);
        }
        else
        {
            _screen.Focusable = true;
            _screen.MouseMove += Viewer_MouseMove;
            _screen.MouseDown += Viewer_MouseDown;
            _screen.MouseUp += Viewer_MouseUp;
            _screen.MouseWheel += Viewer_MouseWheel;
            _screen.KeyDown += Viewer_KeyDown;
            _screen.KeyUp += Viewer_KeyUp;
            root.Children.Add(_screen);
        }
        Content = root;
        Loaded += async (_, _) => await StartAsync();
        Closed += async (_, _) => await StopAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var uri = new Uri(_serverUrl);
            var wsUri = new UriBuilder(uri) { Scheme = uri.Scheme == "https" ? "wss" : "ws", Path = $"ws/{(_isHost ? "host" : "join")}/{Uri.EscapeDataString(_requestId)}", Query = string.Empty }.Uri;
            _socket = new ClientWebSocket();
            _socket.Options.SetRequestHeader(_isHost ? "Authorization" : "X-Request-Token", _isHost ? $"Bearer {_token}" : _token);
            await _socket.ConnectAsync(wsUri, _stop.Token);
            _status.Text = _isHost ? "Bağlandı — ekranınız paylaşılıyor. Esc ile oturumu kapatabilirsiniz." : "Bağlandı — fare ve klavye kontrolü etkin. Dosya göndermek için üstteki düğmeyi kullanın.";
            if (_isHost)
            {
                var dimensions = GetDesktopSize(); _screenWidth = dimensions.Width; _screenHeight = dimensions.Height;
                _ = CaptureLoopAsync(_stop.Token);
            }
            await ReceiveLoopAsync(_stop.Token);
            if (!_closing) Dispatcher.Invoke(Close);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _status.Text = "Bağlantı kurulamadı: " + ex.Message;
            await Task.Delay(2500);
            if (!_closing) Close();
        }
    }

    private async Task CaptureLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _socket?.State == WebSocketState.Open)
        {
            try
            {
                var jpeg = CaptureDesktopJpeg();
                await SendBinaryAsync(jpeg, ct);
                await Task.Delay(150, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Dispatcher.Invoke(() => { _status.Text = "Ekran aktarımı durdu: " + ex.Message; }); break; }
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        while (!ct.IsCancellationRequested && _socket?.State == WebSocketState.Open)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close) return;
                if (ms.Length + result.Count > 16 * 1024 * 1024) throw new InvalidDataException("Aktarım paketi çok büyük.");
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Binary && !_isHost)
            {
                var data = ms.ToArray();
                await Dispatcher.InvokeAsync(() =>
                {
                    var image = new BitmapImage();
                    using var imageStream = new MemoryStream(data);
                    image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = imageStream; image.EndInit(); image.Freeze();
                    _screen.Source = image;
                });
            }
            else if (result.MessageType == WebSocketMessageType.Text)
            {
                using var doc = JsonDocument.Parse(ms.ToArray());
                await HandleMessageAsync(doc.RootElement, ct);
            }
        }
    }

    private async Task HandleMessageAsync(JsonElement message, CancellationToken ct)
    {
        var type = message.TryGetProperty("type", out var t) ? t.GetString() : null;
        if (_isHost && type == "input")
        {
            var kind = message.GetProperty("kind").GetString();
            if (kind == "move") InjectMouse(message.GetProperty("x").GetDouble(), message.GetProperty("y").GetDouble(), 0);
            else if (kind == "button") InjectMouse(message.GetProperty("x").GetDouble(), message.GetProperty("y").GetDouble(), message.GetProperty("button").GetInt32() * (message.GetProperty("down").GetBoolean() ? 1 : -1));
            else if (kind == "wheel") InjectWheel(message.GetProperty("delta").GetInt32());
            else if (kind == "key") InjectKey(message.GetProperty("vk").GetInt32(), message.GetProperty("down").GetBoolean());
        }
        else if (type == "file-start")
        {
            var name = Path.GetFileName(message.GetProperty("name").GetString() ?? "dosya.bin");
            var size = message.GetProperty("size").GetInt64();
            if (size < 0 || size > MaxFileSize) { await SendJsonAsync(new { type = "file-result", ok = false, message = "Dosya boyutu 50 MB sınırını aşıyor." }, ct); return; }
            var path = await Dispatcher.InvokeAsync(() =>
            {
                var dialog = new SaveFileDialog { Title = "Gelen dosyayı kaydet", FileName = name, OverwritePrompt = true };
                return dialog.ShowDialog(this) == true ? dialog.FileName : null;
            });
            if (path is null) { await SendJsonAsync(new { type = "file-result", ok = false, message = "Alıcı dosyayı kaydetmeyi iptal etti." }, ct); return; }
            _incomingFile?.Dispose(); _incomingFile = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            _incomingBytes = 0;
            _expectedIncomingBytes = size;
            await SendJsonAsync(new { type = "file-result", ok = true, message = "Dosya aktarımı kabul edildi." }, ct);
        }
        else if (type == "file-chunk" && _incomingFile is not null)
        {
            var bytes = Convert.FromBase64String(message.GetProperty("data").GetString() ?? "");
            if (_incomingBytes + bytes.Length > MaxFileSize) { _incomingFile.Dispose(); _incomingFile = null; throw new InvalidDataException("Dosya boyutu sınırı aşıldı."); }
            await _incomingFile.WriteAsync(bytes, ct); _incomingBytes += bytes.Length;
        }
        else if (type == "file-end" && _incomingFile is not null)
        {
            if (_incomingBytes != _expectedIncomingBytes)
                throw new InvalidDataException("Dosya aktarımı eksik veya bozuk; dosya tamamlanmadı.");
            await _incomingFile.FlushAsync(ct); await _incomingFile.DisposeAsync(); _incomingFile = null;
            Dispatcher.Invoke(() => { _status.Text = "Dosya başarıyla alındı."; });
            await SendJsonAsync(new { type = "file-result", ok = true, message = "Dosya kaydedildi." }, ct);
        }
        else if (type == "file-result")
        {
            var messageText = message.TryGetProperty("message", out var msg) ? msg.GetString() : "Dosya aktarımı tamamlandı.";
            var ok = message.TryGetProperty("ok", out var okValue) && okValue.GetBoolean();
            var result = (ok, messageText ?? "Dosya aktarımı tamamlandı.");
            if (_fileApproval is { Task.IsCompleted: false }) _fileApproval.TrySetResult(result);
            else _fileCompletion?.TrySetResult(result);
            Dispatcher.Invoke(() => { _status.Text = result.Item2; });
        }
    }

    private async Task SendFileAsync()
    {
        if (_socket?.State != WebSocketState.Open) { _status.Text = "Önce uzak bilgisayara bağlanın."; return; }
        var dialog = new OpenFileDialog { Title = "Gönderilecek dosyayı seçin", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        var info = new FileInfo(dialog.FileName);
        if (info.Length > MaxFileSize) { MessageBox.Show("Dosya boyutu en fazla 50 MB olabilir.", "Toprak Connect"); return; }
        try
        {
            _fileApproval = new TaskCompletionSource<(bool, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
            _fileCompletion = new TaskCompletionSource<(bool, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
            await SendJsonAsync(new { type = "file-start", name = info.Name, size = info.Length }, _stop.Token);
            var approval = await _fileApproval.Task.WaitAsync(TimeSpan.FromSeconds(60), _stop.Token);
            if (!approval.Ok) { _status.Text = approval.Message; return; }
            using var stream = File.OpenRead(dialog.FileName);
            var buffer = new byte[36 * 1024];
            int read;
            while ((read = await stream.ReadAsync(buffer, _stop.Token)) > 0)
                await SendJsonAsync(new { type = "file-chunk", data = Convert.ToBase64String(buffer, 0, read) }, _stop.Token);
            await SendJsonAsync(new { type = "file-end" }, _stop.Token);
            var completion = await _fileCompletion.Task.WaitAsync(TimeSpan.FromSeconds(60), _stop.Token);
            _status.Text = completion.Message;
        }
        catch (Exception ex) { _status.Text = "Dosya gönderilemedi: " + ex.Message; }
    }

    private async Task SendJsonAsync(object value, CancellationToken ct)
    {
        var json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value));
        await _sendLock.WaitAsync(ct);
        try { await _socket!.SendAsync(new ArraySegment<byte>(json), WebSocketMessageType.Text, true, ct); }
        finally { _sendLock.Release(); }
    }

    private async Task SendBinaryAsync(byte[] data, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct);
        try { await _socket!.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Binary, true, ct); }
        finally { _sendLock.Release(); }
    }

    private void Viewer_MouseMove(object sender, MouseEventArgs e) => SendInput(new { type = "input", kind = "move", x = NormalizedX(e.GetPosition(_screen).X), y = NormalizedY(e.GetPosition(_screen).Y) });
    private void Viewer_MouseDown(object sender, MouseButtonEventArgs e) { _screen.Focus(); SendButton(e, true); }
    private void Viewer_MouseUp(object sender, MouseButtonEventArgs e) => SendButton(e, false);
    private void SendButton(MouseButtonEventArgs e, bool down)
    {
        int button = e.ChangedButton switch { MouseButton.Left => 1, MouseButton.Right => 2, MouseButton.Middle => 3, _ => 0 };
        if (button != 0) SendInput(new { type = "input", kind = "button", button, down, x = NormalizedX(e.GetPosition(_screen).X), y = NormalizedY(e.GetPosition(_screen).Y) });
    }
    private void Viewer_MouseWheel(object sender, MouseWheelEventArgs e) => SendInput(new { type = "input", kind = "wheel", delta = e.Delta });
    private void Viewer_KeyDown(object sender, KeyEventArgs e) { SendInput(new { type = "input", kind = "key", vk = KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key), down = true }); e.Handled = true; }
    private void Viewer_KeyUp(object sender, KeyEventArgs e) { SendInput(new { type = "input", kind = "key", vk = KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key), down = false }); e.Handled = true; }
    private void SendInput(object value) { if (_socket?.State == WebSocketState.Open) _ = SendJsonAsync(value, _stop.Token); }
    private double NormalizedX(double x) => Math.Clamp(x / Math.Max(1, _screen.ActualWidth), 0, 1);
    private double NormalizedY(double y) => Math.Clamp(y / Math.Max(1, _screen.ActualHeight), 0, 1);

    private static byte[] CaptureDesktopJpeg()
    {
        var (width, height) = GetDesktopSize();
        var screenDc = GetDC(IntPtr.Zero); var memoryDc = CreateCompatibleDC(screenDc); var bitmap = CreateCompatibleBitmap(screenDc, width, height);
        var old = SelectObject(memoryDc, bitmap);
        try
        {
            BitBlt(memoryDc, 0, 0, width, height, screenDc, 0, 0, 0x00CC0020 | 0x40000000);
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            var encoder = new JpegBitmapEncoder { QualityLevel = 65 }; encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream(); encoder.Save(ms); return ms.ToArray();
        }
        finally { SelectObject(memoryDc, old); DeleteObject(bitmap); DeleteDC(memoryDc); ReleaseDC(IntPtr.Zero, screenDc); }
    }
    private static (int Width, int Height) GetDesktopSize() => (GetSystemMetrics(0), GetSystemMetrics(1));

    private static void InjectMouse(double x, double y, int button)
    {
        var (width, height) = GetDesktopSize();
        var flags = 0x8000u | 0x0001u;
        var input = new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dx = (int)(x * 65535), dy = (int)(y * 65535), dwFlags = flags } } };
        SendInputNative(1, new[] { input }, Marshal.SizeOf<INPUT>());
        if (button != 0)
        {
            uint flag = Math.Abs(button) switch { 1 => button > 0 ? 0x0002u : 0x0004u, 2 => button > 0 ? 0x0008u : 0x0010u, 3 => button > 0 ? 0x0020u : 0x0040u, _ => 0 };
            var click = new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flag } } };
            SendInputNative(1, new[] { click }, Marshal.SizeOf<INPUT>());
        }
    }
    private static void InjectWheel(int delta)
    {
        var input = new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { mouseData = unchecked((uint)delta), dwFlags = 0x0800 } } };
        SendInputNative(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }
    private static void InjectKey(int vk, bool down)
    {
        var input = new INPUT { type = 1, U = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)vk, dwFlags = down ? 0u : 0x0002u } } };
        SendInputNative(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    private async Task StopAsync()
    {
        if (_closing) return; _closing = true; _stop.Cancel();
        _incomingFile?.Dispose(); _incomingFile = null;
        if (_socket?.State == WebSocketState.Open)
        {
            try { await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "User disconnected.", CancellationToken.None); } catch { }
        }
        _socket?.Dispose(); _stop.Dispose(); _sendLock.Dispose();
        _fileApproval?.TrySetCanceled(); _fileCompletion?.TrySetCanceled();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion U; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr src, int sx, int sy, uint rop);
    [DllImport("user32.dll", EntryPoint = "SendInput")] private static extern uint SendInputNative(uint count, INPUT[] inputs, int size);
}
