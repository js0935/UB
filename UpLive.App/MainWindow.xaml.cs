using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using LibVLCSharp.Shared;
using UpLive.App.Animation;
using UpLive.App.ViewModels;
using UpLive.Core.Chromecast;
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
    private bool _isWindowFullscreen;
    private bool _isTransitioning;
    private IntPtr _mouseHook;
    private readonly HookProc _mouseHookProc;
    private int _lastClickTick;
    private int _lastClickX;
    private int _lastClickY;
    private int _lastToggleTick;
    private double _savedCategoryWidth;
    private double _savedChannelWidth;
    private double _savedHeaderHeight;
    private double _savedSettingsHeight;
    private double _savedFooterHeight;
    private double _savedSourceHeight;
    private WindowStyle _savedWindowStyle = WindowStyle.SingleBorderWindow;
    private WindowState _savedWindowState = WindowState.Normal;
    private ResizeMode _savedResizeMode = ResizeMode.CanResize;

    private LocalHeaderProxy? _castProxy;
    private ChromecastDevice? _castTarget;
    private ChromecastController? _castController;
    private CancellationTokenSource? _discoveryCts;
    private bool _castDiscovering;
    private readonly ObservableCollection<ChromecastDevice> _castDevices = new();

    private int _volume = 80;
    private int _lastVolume = 80;
    private bool _muted;

    public MainWindow()
    {
        InitializeComponent();
        _mouseHookProc = MouseHookProc;
        CastDeviceList.ItemsSource = _castDevices;
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width > 0 && workArea.Height > 0)
        {
            Width = Math.Min(Width, workArea.Width);
            Height = Math.Min(Height, workArea.Height);
        }
        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.PlayRequested += OnPlayRequested;
        Loaded += MainWindow_Loaded;
        Closed += (_, _) =>
        {
            UninstallMouseHook();
            _vm.PlayRequested -= OnPlayRequested;
            try { _discoveryCts?.Cancel(); _discoveryCts?.Dispose(); } catch { }
            _ = _castController?.DisconnectAsync();
            _vm.Dispose();
            DisposePlayer();
            DisposeCastProxy();
        };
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
        InstallMouseHook();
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
            ApplyVolume();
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
        _player.Playing += (_, _) =>
        {
            Log("player: playing");
            Dispatcher.BeginInvoke(new Action(() => UpdatePlayPauseIcon(true)));
        };
        _player.Paused += (_, _) =>
        {
            Log("player: paused");
            Dispatcher.BeginInvoke(new Action(() => UpdatePlayPauseIcon(false)));
        };
        _player.Stopped += (_, _) =>
        {
            Log("player: stopped");
            Dispatcher.BeginInvoke(new Action(() => UpdatePlayPauseIcon(false)));
        };
        _player.Buffering += (_, e) =>
        {
            if (e.Cache is <= 1 or >= 100) Log($"player: buffering {e.Cache:0}%");
        };
        _player.EncounteredError += (_, _) =>
        {
            Log("player: ERROR");
            Dispatcher.Invoke(() => _vm.Status = "播放錯誤（串流暫時無法使用）");
        };
        _player.EndReached += (_, _) =>
        {
            Log("player: end reached");
            Dispatcher.BeginInvoke(new Action(() => UpdatePlayPauseIcon(false)));
        };
        _player.Vout += (_, e) => Log($"player: vout={e.Count}");
        _player.TimeChanged += (_, e) =>
        {
            if (e.Time - _lastLoggedTime < 2000) return;
            _lastLoggedTime = e.Time;
            Log($"player: time={e.Time}ms");
        };
    }

    private void PlayerPlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_player == null) return;
        if (_player.IsPlaying)
        {
            _player.SetPause(true);
            return;
        }
        if (_player.Media != null)
        {
            _player.Play();
            return;
        }
        if (_vm.PlayCommand.CanExecute(null))
            _vm.PlayCommand.Execute(null);
    }

    private void UpdatePlayPauseIcon(bool playing)
    {
        PlayerPlayPauseIcon.Text = playing ? "\uE769" : "\uE768";
        PlayerPlayPauseButton.ToolTip = playing ? "暫停" : "播放";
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

    // ---- Chromecast 投放 ---------------------------------------------------

    private async void CastButton_Click(object sender, RoutedEventArgs e)
    {
        if (CastPopup.IsOpen)
        {
            CastPopup.IsOpen = false;
            return;
        }

        if (string.IsNullOrWhiteSpace(_vm.PlayUrl))
        {
            _vm.Status = "請先播放頻道再投放";
            return;
        }

        CastStopButton.Visibility = _castTarget != null ? Visibility.Visible : Visibility.Collapsed;
        CastPopup.IsOpen = true;
        await DiscoverCastDevicesAsync();
    }

    private async void CastRescan_Click(object sender, RoutedEventArgs e) => await DiscoverCastDevicesAsync();

    private async void CastDeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CastDeviceList.SelectedItem is not ChromecastDevice device) return;
        CastDeviceList.SelectedItem = null;
        CastPopup.IsOpen = false;
        await CastToDeviceAsync(device);
    }

    private async void CastStop_Click(object sender, RoutedEventArgs e)
    {
        CastPopup.IsOpen = false;
        await StopCastAsync();
    }

    private async Task DiscoverCastDevicesAsync()
    {
        if (_castDiscovering) return;
        _castDiscovering = true;

        try { _discoveryCts?.Cancel(); } catch { }
        _discoveryCts?.Dispose();
        _discoveryCts = new CancellationTokenSource();
        var token = _discoveryCts.Token;

        _castDevices.Clear();
        CastEmptyText.Text = "附近沒有 Chromecast 裝置";
        CastEmptyText.Visibility = Visibility.Collapsed;
        CastBusyText.Text = "搜尋中…";
        CastBusyText.Visibility = Visibility.Visible;

        try
        {
            IReadOnlyList<ChromecastDevice> found;
            try
            {
                found = await ChromecastDiscovery.DiscoverAsync(TimeSpan.FromSeconds(4), token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                CastBusyText.Text = "搜尋失敗";
                CastEmptyText.Text = $"搜尋失敗：{ex.Message}";
                CastEmptyText.Visibility = Visibility.Visible;
                return;
            }

            if (token.IsCancellationRequested) return;

            foreach (var device in found) _castDevices.Add(device);
            CastBusyText.Text = found.Count == 0 ? "找不到裝置" : $"找到 {found.Count} 台";
            CastEmptyText.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _castDiscovering = false;
        }
    }

    private async Task CastToDeviceAsync(ChromecastDevice device)
    {
        if (string.IsNullOrWhiteSpace(_vm.PlayUrl))
        {
            _vm.Status = "請先播放頻道再投放";
            return;
        }

        var lan = LanAddress.Get();
        if (lan == null)
        {
            _vm.Status = "找不到區網 IP，無法投放至電視";
            return;
        }

        EnsureCastLog();

        try
        {
            DisposeCastProxy();
            DisposeCastController();

            _castProxy = new LocalHeaderProxy(
                () => _vm.GetPlaybackHeaders(),
                uri => _vm.IsSensitivePlaybackHost(uri),
                port: 0,
                bindAddress: IPAddress.Any,
                publicHost: lan.ToString());
            _castProxy.Log = msg => Log("cast-proxy: " + msg);

            var lanUrl = _castProxy.Wrap(_vm.PlayUrl);
            var (contentType, live) = DescribeStream(_vm.PlayUrl);
            var baseUrl = $"http://{lan}:{_castProxy.Port}";

            Log($"cast: device={device.Name} endpoint={device.Endpoint}");
            Log($"cast: lanUrl={lanUrl} contentType={contentType} live={live}");

            _vm.Status = $"投放至「{device.Name}」…";
            var controller = new ChromecastController { Log = msg => Log("cast: " + msg) };
            _castController = controller;
            await controller.PlayAsync(device, lanUrl, device.Name, contentType, live);

            _castTarget = device;
            _vm.Status = $"已投放至「{device.Name}」· {baseUrl}";
            Log($"cast: success {device.Name} via {baseUrl}");
            UpdateCastIndicator();
        }
        catch (Exception ex)
        {
            Log($"cast: FAILED {ex}");
            _vm.Status = $"投放失敗：{ex.Message}";
            DisposeCastProxy();
            DisposeCastController();
            _castTarget = null;
            UpdateCastIndicator();
        }
    }

    /// <summary>Ensures cast diagnostics are written to a stable log file.</summary>
    private void EnsureCastLog()
    {
        if (_logPath != null) return;
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UpLive.Win");
            Directory.CreateDirectory(dir);
            _logPath = Path.Combine(dir, "cast.log");
        }
        catch
        {
            // Logging is best effort only.
        }
    }

    private async Task StopCastAsync()
    {
        _castTarget = null;
        var controller = _castController;
        _castController = null;
        if (controller != null)
        {
            try { await controller.StopAsync(); } catch { }
            try { await controller.DisposeAsync(); } catch { }
        }

        DisposeCastProxy();
        UpdateCastIndicator();
        _vm.Status = "已停止投放";
    }

    private void UpdateCastIndicator()
    {
        if (_castTarget != null)
        {
            CastButton.ToolTip = $"投放中：{_castTarget.Name}（點擊管理）";
            CastButton.Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush");
        }
        else
        {
            CastButton.ToolTip = "投放至電視（Chromecast）";
            CastButton.ClearValue(Control.ForegroundProperty);
        }
    }

    private void DisposeCastProxy()
    {
        _castProxy?.Dispose();
        _castProxy = null;
    }

    private void DisposeCastController()
    {
        var controller = _castController;
        _castController = null;
        if (controller != null)
            _ = controller.DisposeAsync();
    }

    /// <summary>Guesses the Cast media MIME type / stream type from the source URL.</summary>
    private static (string ContentType, bool Live) DescribeStream(string url)
    {
        var path = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : url;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".m3u8" => ("application/x-mpegURL", true),
            ".mpd" => ("application/dash+xml", true),
            ".mp4" or ".m4v" => ("video/mp4", false),
            ".webm" => ("video/webm", false),
            ".mp3" => ("audio/mpeg", false),
            ".aac" => ("audio/aac", false),
            ".ts" => ("video/mp2t", true),
            _ => ("application/x-mpegURL", true), // 直播頻道多為 HLS
        };
    }

    // ---- 音量控制 ---------------------------------------------------------

    private void VolumeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_muted || _volume <= 0)
        {
            var restore = _lastVolume > 0 ? _lastVolume : 80;
            if (VolumeSlider.Value <= 0)
            {
                VolumeSlider.Value = restore;
            }
            else
            {
                _muted = false;
                _volume = (int)Math.Round(VolumeSlider.Value);
                ApplyVolume();
                UpdateVolumeIcon();
            }
        }
        else
        {
            _lastVolume = _volume;
            VolumeSlider.Value = 0;
        }
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _volume = (int)Math.Round(e.NewValue);
        if (_volume > 0)
        {
            _muted = false;
            _lastVolume = _volume;
        }
        else
        {
            _muted = true;
        }

        ApplyVolume();
        UpdateVolumeIcon();
    }

    private void ApplyVolume()
    {
        if (_player != null)
        {
            try { _player.Volume = _muted ? 0 : _volume; }
            catch { /* 播放器尚未就緒。 */ }
        }

        if (VolumeText != null)
            VolumeText.Text = (_muted ? 0 : _volume).ToString();
    }

    private void UpdateVolumeIcon()
    {
        if (VolumeIcon == null) return;
        VolumeIcon.Text = _muted || _volume <= 0 ? "\uE74F"   // 靜音
            : _volume <= 33 ? "\uE993"                        // 音量 1
            : _volume <= 66 ? "\uE994"                        // 音量 2
            : "\uE995";                                       // 音量 3
    }

    private void FullscreenButton_Click(object sender, RoutedEventArgs e) => ToggleFullscreen("button");

    private void WindowFullscreenButton_Click(object sender, RoutedEventArgs e) => ToggleWindowFullscreen("button");

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down && !IsTextInputFocused())
        {
            MoveChannel(e.Key == Key.Down ? 1 : -1);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _isWindowFullscreen)
        {
            ExitWindowFullscreen("key:escape");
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
        if (_isWindowFullscreen) ExitWindowFullscreen("doubleclick");
        else ToggleFullscreen("doubleclick");
        e.Handled = true;
    }

    private void ToggleWindowFullscreen(string source = "api")
    {
        if (_isTransitioning) return;
        if (_isWindowFullscreen) ExitWindowFullscreen(source);
        else EnterWindowFullscreen(source);
    }

    private void EnterWindowFullscreen(string source = "api")
    {
        if (_isWindowFullscreen || _isTransitioning) return;
        if (_isFullscreen) ExitFullscreen($"{source}:from-fullscreen");

        _isWindowFullscreen = true;
        _isTransitioning = true;
        UpdateWindowFullscreenButton();

        _savedCategoryWidth = CategoryColumn.ActualWidth;
        _savedChannelWidth = ChannelColumn.ActualWidth;
        _savedHeaderHeight = HeaderRow.ActualHeight;
        _savedSettingsHeight = SettingsExpander.ActualHeight;
        _savedFooterHeight = FooterRow.ActualHeight;
        _savedSourceHeight = PlayerSourceRow.ActualHeight;

        CategoryColumn.MinWidth = 0;
        ChannelColumn.MinWidth = 0;
        CategoryColumn.Width = new GridLength(_savedCategoryWidth);
        ChannelColumn.Width = new GridLength(_savedChannelWidth);
        HeaderRow.Height = _savedHeaderHeight;
        SettingsExpander.Height = _savedSettingsHeight;
        FooterRow.Height = _savedFooterHeight;
        PlayerSourceRow.Height = _savedSourceHeight;

        var duration = new Duration(TimeSpan.FromMilliseconds(280));
        var storyboard = new Storyboard();

        AddAnimation(storyboard, CategoryColumn, ColumnDefinition.WidthProperty, LengthTo(_savedCategoryWidth, 0, duration));
        AddAnimation(storyboard, GapColumn1, ColumnDefinition.WidthProperty, LengthTo(GapColumn1.ActualWidth, 0, duration));
        AddAnimation(storyboard, ChannelColumn, ColumnDefinition.WidthProperty, LengthTo(_savedChannelWidth, 0, duration));
        AddAnimation(storyboard, GapColumn2, ColumnDefinition.WidthProperty, LengthTo(GapColumn2.ActualWidth, 0, duration));

        AddAnimation(storyboard, ContentGrid, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(24, 0, 24, 12), new Thickness(0), duration));
        AddAnimation(storyboard, HeaderRow, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(24, 16, 24, 10), new Thickness(0), duration));
        AddAnimation(storyboard, SettingsExpander, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(24, 0, 24, 10), new Thickness(0), duration));
        AddAnimation(storyboard, FooterRow, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(24, 0, 24, 14), new Thickness(0), duration));
        AddAnimation(storyboard, PlayerSourceRow, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(16, 12, 16, 14), new Thickness(0), duration));
        AddAnimation(storyboard, VideoHost, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(16, 0, 16, 0), new Thickness(0), duration));

        AddAnimation(storyboard, HeaderRow, FrameworkElement.HeightProperty, DoubleTo(_savedHeaderHeight, 0, duration));
        AddAnimation(storyboard, SettingsExpander, FrameworkElement.HeightProperty, DoubleTo(_savedSettingsHeight, 0, duration));
        AddAnimation(storyboard, FooterRow, FrameworkElement.HeightProperty, DoubleTo(_savedFooterHeight, 0, duration));
        AddAnimation(storyboard, PlayerSourceRow, FrameworkElement.HeightProperty, DoubleTo(_savedSourceHeight, 0, duration));

        AddAnimation(storyboard, HeaderRow, UIElement.OpacityProperty, DoubleTo(1, 0, duration));
        AddAnimation(storyboard, SettingsExpander, UIElement.OpacityProperty, DoubleTo(1, 0, duration));
        AddAnimation(storyboard, FooterRow, UIElement.OpacityProperty, DoubleTo(1, 0, duration));
        AddAnimation(storyboard, PlayerSourceRow, UIElement.OpacityProperty, DoubleTo(1, 0, duration));
        AddAnimation(storyboard, CategoriesCard, UIElement.OpacityProperty, DoubleTo(1, 0, duration));
        AddAnimation(storyboard, ChannelsCard, UIElement.OpacityProperty, DoubleTo(1, 0, duration));

        AddAnimation(storyboard, PlayerCard, Border.BorderThicknessProperty,
            ThicknessTo(new Thickness(1), new Thickness(0), duration));
        AddAnimation(storyboard, VideoHost, Border.BorderThicknessProperty,
            ThicknessTo(new Thickness(1), new Thickness(0), duration));

        storyboard.Completed += (_, _) =>
        {
            storyboard.Remove();

            HeaderRow.Visibility = Visibility.Collapsed;
            SettingsExpander.Visibility = Visibility.Collapsed;
            FooterRow.Visibility = Visibility.Collapsed;
            PlayerSourceRow.Visibility = Visibility.Collapsed;
            AccentLine.Visibility = Visibility.Collapsed;

            HeaderRow.ClearValue(FrameworkElement.HeightProperty);
            SettingsExpander.ClearValue(FrameworkElement.HeightProperty);
            FooterRow.ClearValue(FrameworkElement.HeightProperty);
            PlayerSourceRow.ClearValue(FrameworkElement.HeightProperty);

            HeaderRow.Opacity = 1;
            SettingsExpander.Opacity = 1;
            FooterRow.Opacity = 1;
            PlayerSourceRow.Opacity = 1;
            CategoriesCard.Opacity = 1;
            ChannelsCard.Opacity = 1;

            CategoryColumn.Width = new GridLength(0);
            GapColumn1.Width = new GridLength(0);
            ChannelColumn.Width = new GridLength(0);
            GapColumn2.Width = new GridLength(0);

            ContentGrid.Margin = new Thickness(0);
            PlayerSourceRow.Margin = new Thickness(16, 12, 16, 14);
            PlayerCard.BorderThickness = new Thickness(0);
            PlayerCard.CornerRadius = new CornerRadius(0);
            VideoHost.Margin = new Thickness(0);
            VideoHost.BorderThickness = new Thickness(0);
            VideoHost.CornerRadius = new CornerRadius(0);
            VideoHost.Background = System.Windows.Media.Brushes.Black;

            _isTransitioning = false;
            Log($"window-fullscreen:enter source={source}");
        };

        storyboard.Begin();
    }

    private void ExitWindowFullscreen(string source = "api")
    {
        if (!_isWindowFullscreen || _isTransitioning) return;
        _isWindowFullscreen = false;
        _isTransitioning = true;
        UpdateWindowFullscreenButton();

        HeaderRow.Visibility = Visibility.Visible;
        SettingsExpander.Visibility = Visibility.Visible;
        FooterRow.Visibility = Visibility.Visible;
        PlayerSourceRow.Visibility = Visibility.Visible;
        AccentLine.Visibility = Visibility.Visible;

        HeaderRow.Height = 0;
        SettingsExpander.Height = 0;
        FooterRow.Height = 0;
        PlayerSourceRow.Height = 0;

        HeaderRow.Opacity = 0;
        SettingsExpander.Opacity = 0;
        FooterRow.Opacity = 0;
        PlayerSourceRow.Opacity = 0;
        CategoriesCard.Opacity = 0;
        ChannelsCard.Opacity = 0;

        PlayerSourceRow.Margin = new Thickness(0);
        ContentGrid.Margin = new Thickness(0);
        VideoHost.Margin = new Thickness(0);
        PlayerCard.BorderThickness = new Thickness(0);
        VideoHost.BorderThickness = new Thickness(0);
        PlayerCard.CornerRadius = new CornerRadius(12);
        VideoHost.CornerRadius = new CornerRadius(8);

        var duration = new Duration(TimeSpan.FromMilliseconds(260));
        var storyboard = new Storyboard();

        AddAnimation(storyboard, CategoryColumn, ColumnDefinition.WidthProperty, LengthTo(0, _savedCategoryWidth, duration));
        AddAnimation(storyboard, GapColumn1, ColumnDefinition.WidthProperty, LengthTo(0, 12, duration));
        AddAnimation(storyboard, ChannelColumn, ColumnDefinition.WidthProperty, LengthTo(0, _savedChannelWidth, duration));
        AddAnimation(storyboard, GapColumn2, ColumnDefinition.WidthProperty, LengthTo(0, 12, duration));

        AddAnimation(storyboard, ContentGrid, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(0), new Thickness(24, 0, 24, 12), duration));
        AddAnimation(storyboard, HeaderRow, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(0), new Thickness(24, 16, 24, 10), duration));
        AddAnimation(storyboard, SettingsExpander, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(0), new Thickness(24, 0, 24, 10), duration));
        AddAnimation(storyboard, FooterRow, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(0), new Thickness(24, 0, 24, 14), duration));
        AddAnimation(storyboard, PlayerSourceRow, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(0), new Thickness(16, 12, 16, 14), duration));
        AddAnimation(storyboard, VideoHost, FrameworkElement.MarginProperty,
            ThicknessTo(new Thickness(0), new Thickness(16, 0, 16, 0), duration));

        AddAnimation(storyboard, HeaderRow, FrameworkElement.HeightProperty, DoubleTo(0, _savedHeaderHeight, duration));
        AddAnimation(storyboard, SettingsExpander, FrameworkElement.HeightProperty, DoubleTo(0, _savedSettingsHeight, duration));
        AddAnimation(storyboard, FooterRow, FrameworkElement.HeightProperty, DoubleTo(0, _savedFooterHeight, duration));
        AddAnimation(storyboard, PlayerSourceRow, FrameworkElement.HeightProperty, DoubleTo(0, _savedSourceHeight, duration));

        AddAnimation(storyboard, HeaderRow, UIElement.OpacityProperty, DoubleTo(0, 1, duration));
        AddAnimation(storyboard, SettingsExpander, UIElement.OpacityProperty, DoubleTo(0, 1, duration));
        AddAnimation(storyboard, FooterRow, UIElement.OpacityProperty, DoubleTo(0, 1, duration));
        AddAnimation(storyboard, PlayerSourceRow, UIElement.OpacityProperty, DoubleTo(0, 1, duration));
        AddAnimation(storyboard, CategoriesCard, UIElement.OpacityProperty, DoubleTo(0, 1, duration));
        AddAnimation(storyboard, ChannelsCard, UIElement.OpacityProperty, DoubleTo(0, 1, duration));

        AddAnimation(storyboard, PlayerCard, Border.BorderThicknessProperty,
            ThicknessTo(new Thickness(0), new Thickness(1), duration));
        AddAnimation(storyboard, VideoHost, Border.BorderThicknessProperty,
            ThicknessTo(new Thickness(0), new Thickness(1), duration));

        storyboard.Completed += (_, _) =>
        {
            storyboard.Remove();

            CategoryColumn.MinWidth = 140;
            ChannelColumn.MinWidth = 180;
            CategoryColumn.Width = GridLength.Auto;
            ChannelColumn.Width = GridLength.Auto;
            GapColumn1.Width = new GridLength(12);
            GapColumn2.Width = new GridLength(12);

            HeaderRow.ClearValue(FrameworkElement.HeightProperty);
            SettingsExpander.ClearValue(FrameworkElement.HeightProperty);
            FooterRow.ClearValue(FrameworkElement.HeightProperty);
            PlayerSourceRow.ClearValue(FrameworkElement.HeightProperty);

            HeaderRow.Opacity = 1;
            SettingsExpander.Opacity = 1;
            FooterRow.Opacity = 1;
            PlayerSourceRow.Opacity = 1;
            CategoriesCard.Opacity = 1;
            ChannelsCard.Opacity = 1;

            PlayerSourceRow.Margin = new Thickness(16, 12, 16, 14);
            ContentGrid.Margin = new Thickness(24, 0, 24, 12);
            PlayerCard.BorderThickness = new Thickness(1);
            PlayerCard.CornerRadius = new CornerRadius(14);
            VideoHost.Margin = new Thickness(16, 0, 16, 0);
            VideoHost.BorderThickness = new Thickness(1);
            VideoHost.CornerRadius = new CornerRadius(10);
            VideoHost.Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x04, 0x07, 0x0D));

            _isTransitioning = false;
            Log($"window-fullscreen:exit source={source}");
        };

        storyboard.Begin();
    }

    private static void AddAnimation(Storyboard storyboard, DependencyObject target, DependencyProperty property, AnimationTimeline animation)
    {
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        storyboard.Children.Add(animation);
    }

    private static DoubleAnimation DoubleTo(double from, double to, Duration duration) =>
        new(from, to, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };

    private static ThicknessAnimation ThicknessTo(Thickness from, Thickness to, Duration duration) =>
        new(from, to, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };

    private static GridLengthAnimation LengthTo(double from, double to, Duration duration) =>
        new()
        {
            From = new GridLength(from),
            To = new GridLength(to),
            Duration = duration
        };

    private void UpdateWindowFullscreenButton()
    {
        if (WindowFullscreenButtonIcon == null) return;
        // E9A6 = FitPage (enter), E73F = BackToWindow (restore).
        WindowFullscreenButtonIcon.Text = _isWindowFullscreen ? "\uE73F" : "\uE9A6";
        if (_isWindowFullscreen)
            WindowFullscreenButton.Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush");
        else
            WindowFullscreenButton.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
        WindowFullscreenButton.ToolTip = _isWindowFullscreen
            ? "還原一般視窗（Esc）"
            : "視窗全螢幕：頻道畫面填滿這個視窗（Esc 還原）";
    }

    private void InstallMouseHook()
    {
        if (_mouseHook != IntPtr.Zero) return;
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseHookProc, GetModuleHandle(null), 0);
        Log($"mouse-hook installed={_mouseHook != IntPtr.Zero}");
    }

    private void UninstallMouseHook()
    {
        if (_mouseHook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
    }

    private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = wParam.ToInt32();
            if (message == WmLeftButtonDblClk)
            {
                var info = Marshal.PtrToStructure<MsllHookStruct>(lParam);
                _lastClickTick = 0;
                if (IsOverVideo(info.pt.X, info.pt.Y)) RequestFullscreenToggle();
            }
            else if (message == WmLeftButtonDown)
            {
                var info = Marshal.PtrToStructure<MsllHookStruct>(lParam);
                var now = Environment.TickCount;
                if (_lastClickTick != 0
                    && unchecked(now - _lastClickTick) <= (int)GetDoubleClickTime()
                    && Math.Abs(info.pt.X - _lastClickX) <= 4
                    && Math.Abs(info.pt.Y - _lastClickY) <= 4)
                {
                    _lastClickTick = 0;
                    if (IsOverVideo(info.pt.X, info.pt.Y)) RequestFullscreenToggle();
                }
                else
                {
                    _lastClickTick = now;
                    _lastClickX = info.pt.X;
                    _lastClickY = info.pt.Y;
                }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    /// <summary>The video is rendered in a native child window owned by libVLC, so WPF never
    /// sees these clicks; a low-level hook plus a screen-rect test is the reliable way in.</summary>
    private bool IsOverVideo(int x, int y)
    {
        if (!IsActive) return false;
        if (_isFullscreen) return true;
        if (VideoView.Visibility != Visibility.Visible) return false;
        if (CastPopup.IsOpen) return false;
        if (VideoHost.ActualWidth <= 0 || VideoHost.ActualHeight <= 0) return false;
        try
        {
            var topLeft = VideoHost.PointToScreen(new Point(0, 0));
            var bottomRight = VideoHost.PointToScreen(new Point(VideoHost.ActualWidth, VideoHost.ActualHeight));
            return new Rect(topLeft, bottomRight).Contains(x, y);
        }
        catch
        {
            return false;
        }
    }

    private void RequestFullscreenToggle()
    {
        var now = Environment.TickCount;
        if (unchecked(now - _lastToggleTick) < 400) return;
        _lastToggleTick = now;
        Dispatcher.BeginInvoke(new Action(() => ToggleFullscreen("dblclick")));
    }

    private void ToggleFullscreen(string source = "api")
    {
        if (_isTransitioning) return;
        if (_isFullscreen) ExitFullscreen(source);
        else EnterFullscreen(source);
    }

    private void EnterFullscreen(string source = "api")
    {
        if (_isFullscreen || _isTransitioning) return;
        _isWindowFullscreen = false;
        _isFullscreen = true;
        _savedWindowStyle = WindowStyle;
        _savedWindowState = WindowState;
        _savedResizeMode = ResizeMode;

        ApplyImmersiveLayout(true, hidePlayerHeader: true);
        UpdateWindowFullscreenButton();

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

        ApplyImmersiveLayout(false, hidePlayerHeader: false);

        WindowState = _savedWindowState;
        UpdateWindowFullscreenButton();
        TryApplyDarkTitleBar();
        Log($"fullscreen:exit source={source}");
    }

    /// <summary>
    /// Hides the surrounding chrome so the player fills the window. True fullscreen and
    /// window fullscreen share this layout; only the window frame differs between them.
    /// </summary>
    private void ApplyImmersiveLayout(bool immersive, bool hidePlayerHeader)
    {
        if (immersive)
        {
            HeaderRow.Visibility = Visibility.Collapsed;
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
            PlayerHeader.Visibility = hidePlayerHeader ? Visibility.Collapsed : Visibility.Visible;
            PlayerSourceRow.Visibility = Visibility.Collapsed;
            AccentLine.Visibility = Visibility.Collapsed;
            VideoHost.Margin = new Thickness(0);
            VideoHost.CornerRadius = new CornerRadius(0);
            VideoHost.BorderThickness = new Thickness(0);
            VideoHost.Background = System.Windows.Media.Brushes.Black;
            return;
        }

        HeaderRow.Visibility = Visibility.Visible;
        SettingsExpander.Visibility = Visibility.Visible;
        FooterRow.Visibility = Visibility.Visible;
        CategoryColumn.MinWidth = 140;
        CategoryColumn.Width = GridLength.Auto;
        GapColumn1.Width = new GridLength(12);
        ChannelColumn.MinWidth = 180;
        ChannelColumn.Width = GridLength.Auto;
        GapColumn2.Width = new GridLength(12);
        ContentGrid.Margin = new Thickness(24, 0, 24, 12);
        PlayerCard.CornerRadius = new CornerRadius(12);
        PlayerCard.BorderThickness = new Thickness(1);
        PlayerHeader.Visibility = Visibility.Visible;
        PlayerSourceRow.Visibility = Visibility.Visible;
        AccentLine.Visibility = Visibility.Visible;
        VideoHost.Margin = new Thickness(14, 0, 14, 0);
        VideoHost.CornerRadius = new CornerRadius(8);
        VideoHost.BorderThickness = new Thickness(1);
        VideoHost.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x04, 0x07, 0x0D));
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
        if (_isFullscreen || _isWindowFullscreen)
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
            try
            {
                var dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(_logPath, line + Environment.NewLine);
            }
            catch { }
        }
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

    private const int WhMouseLl = 14;
    private const int WmLeftButtonDown = 0x0201;
    private const int WmLeftButtonDblClk = 0x0203;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHookStruct
    {
        public Point32 pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
