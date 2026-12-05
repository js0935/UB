using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using LibVLCSharp.Shared;
using UpLive.App.ViewModels;
using UpLive.Core.Services;

namespace UpLive.App;

public partial class MainWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    private readonly MainViewModel _vm;
    private LibVLC? _libVlc;
    private MediaPlayer? _player;
    private LocalHeaderProxy? _proxy;
    private readonly object _logLock = new();
    private string? _logPath;
    private long _lastLoggedTime = -5000;
    private bool _isFullscreen;
    private WindowStyle _savedWindowStyle = WindowStyle.SingleBorderWindow;
    private WindowState _savedWindowState = WindowState.Normal;
    private ResizeMode _savedResizeMode = ResizeMode.CanResize;

    public MainWindow()
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.PlayRequested += OnPlayRequested;
        _vm.AudioChanged += ApplyAudioSettings;
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => { _vm.PlayRequested -= OnPlayRequested; _vm.AudioChanged -= ApplyAudioSettings; _vm.Dispose(); DisposePlayer(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        TryApplyDarkTitleBar();
    }

    private void TryApplyDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int enabled = 1;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));
            // COLORREF is 0x00BBGGRR.
            int border = 0x00442B1C;   // #1C2B44
            int caption = 0x001A0F0A;  // #0A0F1A
            int text = 0x00FFF1E8;     // #E8F1FF
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int));
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(int));
            DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref text, sizeof(int));
        }
        catch
        {
            // Older Windows builds ignore these attributes.
        }
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var args = Environment.GetCommandLineArgs();
        var autoplayIndex = Array.IndexOf(args, "--autoplay");
        var autoplayChannel = autoplayIndex >= 0 && autoplayIndex + 1 < args.Length ? args[autoplayIndex + 1] : null;
        if (autoplayChannel != null)
            _logPath = GetArg(args, "--log") ?? Path.Combine(Path.GetTempPath(), "uplive-autoplay.log");

        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            _libVlc = new LibVLC(enableDebugLogs: false);
            _player = new MediaPlayer(_libVlc);
            VideoView.MediaPlayer = _player;
            ApplyAudioSettings();
            _proxy = new LocalHeaderProxy(() => _vm.GetPlaybackHeaders(), uri => _vm.IsSensitivePlaybackHost(uri));
            _vm.Status += $"　·　代理埠 {_proxy.Port}";
            var wa = SystemParameters.WorkArea;
            Log($"window dpiScale={System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX:0.##} workArea={wa.Width:0}x{wa.Height:0} size={Width:0}x{Height:0}");
            HookPlayer();

            if (autoplayChannel != null)
            {
                Log($"autoplay start channel={autoplayChannel} proxy={_proxy.Port}");
                _vm.Trace = Log;
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    var ok = await _vm.AutoPlayAsync(autoplayChannel);
                    Log($"autoplay result ok={ok} status={_vm.Status} playUrl={_vm.PlayUrl}");
                });
            }

            if (args.Contains("--fullscreen"))
                _ = Dispatcher.InvokeAsync(() => EnterFullscreen("startup"), System.Windows.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            _vm.Status = $"VLC 初始化失敗：{ex.Message}";
            Log($"init failed: {ex}");
        }
    }

    private void HookPlayer()
    {
        if (_player == null) return;
        _player.Playing += (_, _) => Log("player: playing");
        _player.Buffering += (_, e) =>
        {
            if (e.Cache is <= 1 or >= 100) Log($"player: buffering {e.Cache:0}%");
        };
        _player.EncounteredError += (_, _) =>
        {
            Log("player: ERROR");
            Dispatcher.Invoke(() => _vm.Status = "播放錯誤（串流暫時無法使用）");
        };
        _player.EndReached += (_, _) => Log("player: end reached");
        _player.Vout += (_, e) => Log($"player: vout={e.Count}");
        _player.TimeChanged += (_, e) =>
        {
            if (e.Time - _lastLoggedTime < 2000) return;
            _lastLoggedTime = e.Time;
            Log($"player: time={e.Time}ms");
        };
    }

    private void OnPlayRequested(string url)
    {
        Dispatcher.Invoke(() =>
        {
            try
            {
                if (_libVlc == null || _player == null) { _vm.Status = "播放器尚未就緒"; return; }
                var playUrl = _proxy != null && LocalHeaderProxy.CanWrap(url) ? _proxy.Wrap(url) : url;
                Log($"media source={url}");
                Log($"media wrapped={playUrl}");
                var media = new Media(_libVlc, playUrl, FromType.FromLocation);
                media.AddOption(":network-caching=1500");
                _player.Play(media);
                media.Dispose();
            }
            catch (Exception ex)
            {
                _vm.Status = $"播放錯誤：{ex.Message}";
                Log($"play error: {ex}");
            }
        });
    }

    private void ChannelsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.PlayCommand.CanExecute(null))
            _vm.PlayCommand.Execute(null);
    }

    private void FullscreenButton_Click(object sender, RoutedEventArgs e) => ToggleFullscreen("button");

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down && !IsTextInputFocused())
        {
            MoveChannel(e.Key == Key.Down ? 1 : -1);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F11 || (e.Key == Key.Escape && _isFullscreen) ||
            (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Alt))
        {
            ToggleFullscreen($"key:{e.Key}");
            e.Handled = true;
        }
    }

    private static bool IsTextInputFocused() =>
        Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or System.Windows.Controls.PasswordBox;

    /// <summary>Select the previous/next channel in the current filtered list and play it.</summary>
    private void MoveChannel(int delta)
    {
        var items = _vm.Channels;
        if (items.Count == 0) return;

        var index = _vm.SelectedChannel == null ? -1 : items.IndexOf(_vm.SelectedChannel);
        if (index < 0) index = delta > 0 ? -1 : 0;

        var next = index + delta;
        if (next < 0) next = items.Count - 1;
        if (next >= items.Count) next = 0;
        if (next == index) return;

        _vm.SelectedChannel = items[next];
        ChannelsList.ScrollIntoView(_vm.SelectedChannel);
        if (_vm.PlayCommand.CanExecute(null))
            _vm.PlayCommand.Execute(null);
    }

    private void VideoHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        ToggleFullscreen("doubleclick");
        e.Handled = true;
    }

    private void ToggleFullscreen(string source = "api")
    {
        if (_isFullscreen) ExitFullscreen(source);
        else EnterFullscreen(source);
    }

    private void EnterFullscreen(string source = "api")
    {
        if (_isFullscreen) return;
        _isFullscreen = true;
        _savedWindowStyle = WindowStyle;
        _savedWindowState = WindowState;
        _savedResizeMode = ResizeMode;

        HeaderRow.Visibility = Visibility.Collapsed;
        ToolbarCard.Visibility = Visibility.Collapsed;
        SettingsExpander.Visibility = Visibility.Collapsed;
        FooterRow.Visibility = Visibility.Collapsed;
        CategoryColumn.MinWidth = 0;
        CategoryColumn.Width = new GridLength(0);
        GapColumn1.Width = new GridLength(0);
        ChannelColumn.MinWidth = 0;
        ChannelColumn.Width = new GridLength(0);
        GapColumn2.Width = new GridLength(0);
        ContentGrid.Margin = new Thickness(0);
        PlayerCard.CornerRadius = new CornerRadius(0);
        PlayerCard.BorderThickness = new Thickness(0);
        PlayerHeader.Visibility = Visibility.Collapsed;
        PlayerSourceRow.Visibility = Visibility.Collapsed;
        AccentLine.Visibility = Visibility.Collapsed;
        VideoHost.Margin = new Thickness(0);
        VideoHost.CornerRadius = new CornerRadius(0);
        VideoHost.BorderThickness = new Thickness(0);
        VideoHost.Background = System.Windows.Media.Brushes.Black;

        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
        Log($"fullscreen:enter source={source}");
        LogFullscreenGeometry();
    }

    private void ExitFullscreen(string source = "api")
    {
        if (!_isFullscreen) return;
        _isFullscreen = false;

        WindowState = WindowState.Normal;
        WindowStyle = _savedWindowStyle;
        ResizeMode = _savedResizeMode;

        HeaderRow.Visibility = Visibility.Visible;
        ToolbarCard.Visibility = Visibility.Visible;
        SettingsExpander.Visibility = Visibility.Visible;
        FooterRow.Visibility = Visibility.Visible;
        CategoryColumn.MinWidth = 130;
        CategoryColumn.Width = GridLength.Auto;
        GapColumn1.Width = new GridLength(12);
        ChannelColumn.MinWidth = 160;
        ChannelColumn.Width = GridLength.Auto;
        GapColumn2.Width = new GridLength(12);
        ContentGrid.Margin = new Thickness(20, 0, 20, 12);
        PlayerCard.CornerRadius = new CornerRadius(12);
        PlayerCard.BorderThickness = new Thickness(1);
        PlayerHeader.Visibility = Visibility.Visible;
        PlayerSourceRow.Visibility = Visibility.Visible;
        AccentLine.Visibility = Visibility.Visible;
        VideoHost.Margin = new Thickness(14, 0, 14, 0);
        VideoHost.CornerRadius = new CornerRadius(8);
        VideoHost.BorderThickness = new Thickness(1);
        VideoHost.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x04, 0x07, 0x0D));

        WindowState = _savedWindowState;
        TryApplyDarkTitleBar();
        Log($"fullscreen:exit source={source}");
    }

    private void LogFullscreenGeometry()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Log($"fullscreen:geometry state={WindowState} style={WindowStyle} actual={ActualWidth:0}x{ActualHeight:0} left={Left:0} top={Top:0}");
        };
        timer.Start();
    }

    private void VideoHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isFullscreen)
        {
            VideoView.ClearValue(FrameworkElement.WidthProperty);
            VideoView.ClearValue(FrameworkElement.HeightProperty);
            VideoView.VerticalAlignment = VerticalAlignment.Stretch;
            return;
        }

        var w = VideoHost.ActualWidth - VideoHost.BorderThickness.Left - VideoHost.BorderThickness.Right;
        var h = VideoHost.ActualHeight - VideoHost.BorderThickness.Top - VideoHost.BorderThickness.Bottom;
        if (w <= 0 || h <= 0) return;

        VideoView.Width = double.NaN;
        VideoView.Height = Math.Min(h, w * 9.0 / 16.0);
        VideoView.VerticalAlignment = VerticalAlignment.Center;
    }

    private static string? GetArg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private void Log(string message)
    {
        if (_logPath == null) return;
        var line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
        lock (_logLock)
        {
            try { File.AppendAllText(_logPath, line + Environment.NewLine); } catch { }
        }
    }

    private void ApplyAudioSettings()
    {
        if (_player == null) return;
        try
        {
            _player.Volume = _vm.Volume;
            _player.Mute = _vm.IsMuted;
        }
        catch { }
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e) => _vm.ToggleMute();

    private void CastButton_Click(object sender, RoutedEventArgs e)
    {
        _vm.Status = "投放功能待實作（需 CastDialog）";
    }

    private void DisposePlayer()
    {
        try { _player?.Stop(); } catch { }
        _player?.Dispose(); _player = null;
        _libVlc?.Dispose(); _libVlc = null;
        _proxy?.Dispose(); _proxy = null;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
