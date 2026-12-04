using System.IO;
using System.Windows;
using LibVLCSharp.Shared;
using UpLive.App.ViewModels;
using UpLive.Core.Services;

namespace UpLive.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private LibVLC? _libVlc;
    private MediaPlayer? _player;
    private LocalHeaderProxy? _proxy;
    private readonly object _logLock = new();
    private string? _logPath;
    private long _lastLoggedTime = -5000;

    public MainWindow()
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.PlayRequested += OnPlayRequested;
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => { _vm.PlayRequested -= OnPlayRequested; _vm.Dispose(); DisposePlayer(); };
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
            _proxy = new LocalHeaderProxy(() => _vm.GetPlaybackHeaders(), uri => _vm.IsSensitivePlaybackHost(uri));
            _vm.Status += $" | proxy:{_proxy.Port}";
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
        }
        catch (Exception ex)
        {
            _vm.Status = $"VLC init failed: {ex.Message}";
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
            Dispatcher.Invoke(() => _vm.Status = "Playback error (stream unavailable)");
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
                if (_libVlc == null || _player == null) { _vm.Status = "Player not ready"; return; }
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
                _vm.Status = $"Play error: {ex.Message}";
                Log($"play error: {ex}");
            }
        });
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

    private void DisposePlayer()
    {
        try { _player?.Stop(); } catch { }
        _player?.Dispose(); _player = null;
        _libVlc?.Dispose(); _libVlc = null;
        _proxy?.Dispose(); _proxy = null;
    }
}
