using System.Windows;
using LibVLCSharp.Shared;
using UpLive.App.ViewModels;

namespace UpLive.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private LibVLC? _libVlc;
    private MediaPlayer? _player;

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
                var media = new Media(_libVlc, url, FromType.FromLocation);
                media.AddOption(":network-caching=1500");
                // APK BaseMainActivity.setHttpHeaders: normal streams send User-Agent + fftoken + Authorization + playtoken + FLAVOR/VERSION/APPLICATION_ID/Trace_Id.
                // LibVLC has limited arbitrary header support; UA is supported. Token headers may require local proxy for full compatibility.
                media.AddOption(":http-user-agent=Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/76.0.3809.132 Safari/537.37");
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
    }
}