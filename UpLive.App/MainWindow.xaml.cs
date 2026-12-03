using System.Windows;
using LibVLCSharp.Shared;
using UpLive.App.Services;
using UpLive.App.ViewModels;

namespace UpLive.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private LibVLC? _libVlc;
    private MediaPlayer? _player;
    private LocalHeaderProxy? _proxy;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.PlayRequested += OnPlayRequested;
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => { _vm.PlayRequested -= OnPlayRequested; _vm.Dispose(); DisposePlayer(); };
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            _libVlc = new LibVLC(enableDebugLogs: false);
            _player = new MediaPlayer(_libVlc);
            VideoView.MediaPlayer = _player;
            _proxy = new LocalHeaderProxy(() => _vm.GetPlaybackHeaders());
            _vm.Status += $" | proxy:{_proxy.Port}";
        }
        catch (Exception ex)
        {
            _vm.Status = $"VLC init failed: {ex.Message}";
        }
    }

    private void OnPlayRequested(string url)
    {
        Dispatcher.Invoke(() =>
        {
            try
            {
                if (_libVlc == null || _player == null) { _vm.Status = "Player not ready"; return; }
                var playUrl = url;
                if (_proxy != null && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
                    playUrl = _proxy.Wrap(url);
                var media = new Media(_libVlc, playUrl, FromType.FromLocation);
                media.AddOption(":network-caching=1500");
                _player.Play(media);
                media.Dispose();
            }
            catch (Exception ex)
            {
                _vm.Status = $"Play error: {ex.Message}";
            }
        });
    }

    private void DisposePlayer()
    {
        try { _player?.Stop(); } catch { }
        _player?.Dispose(); _player = null;
        _libVlc?.Dispose(); _libVlc = null;
        _proxy?.Dispose(); _proxy = null;
    }
}