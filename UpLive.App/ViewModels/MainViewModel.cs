using System.Collections.ObjectModel;
using System.Windows;
using UpLive.App.Services;
using UpLive.Core.Api;
using UpLive.Core.Models;

namespace UpLive.App.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private readonly AppSettings _settings;
    private readonly UpLiveApiClient _api;
    private string _status = "Ready";
    private string _loginCode = "";
    private ChannelItemResponse? _selectedCategory;
    private ChannelItemResponse? _selectedChannel;
    private string _playUrl = "";

    public MainViewModel()
    {
        _settings = AppSettings.Load();
        _api = new UpLiveApiClient(_settings.Identity);
        _api.SetSession(_settings.LastToken, _settings.LastTokenNewBase64, _settings.UbCode);

        LoginCommand = new RelayCommand(async _ => await LoginAsync());
        LoadChannelsCommand = new RelayCommand(async _ => await LoadChannelsAsync());
        PlayCommand = new RelayCommand(async _ => await PlaySelectedAsync(), _ => SelectedChannel != null);
    }

    public ObservableCollection<ChannelItemResponse> Categories { get; } = new();
    public ObservableCollection<ChannelItemResponse> Channels { get; } = new();

    public string Status { get => _status; set => Set(ref _status, value); }
    public string LoginCode { get => _loginCode; set => Set(ref _loginCode, value); }
    public string PlayUrl { get => _playUrl; set => Set(ref _playUrl, value); }

    public ChannelItemResponse? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (Set(ref _selectedCategory, value))
            {
                Channels.Clear();
                if (value?.Channel != null)
                    foreach (var c in value.Channel) Channels.Add(c);
            }
        }
    }

    public ChannelItemResponse? SelectedChannel
    {
        get => _selectedChannel;
        set { if (Set(ref _selectedChannel, value)) PlayCommand.RaiseCanExecuteChanged(); }
    }

    public RelayCommand LoginCommand { get; }
    public RelayCommand LoadChannelsCommand { get; }
    public RelayCommand PlayCommand { get; }

    public event Action<string>? PlayRequested;

    private async Task LoginAsync()
    {
        try
        {
            Status = "Logging in...";
            var res = await _api.LoginAsync();
            LoginCode = res.ReturnCode ?? "";
            var token = res.Config?.ReturnToken ?? "";
            var tokenNew = LiveAesToken(res.Token);
            _settings.LastToken = token;
            _settings.LastTokenNewBase64 = tokenNew;
            _settings.Save();
            _api.SetSession(token, tokenNew, _settings.UbCode);
            Status = $"Login code: {res.ReturnCode} {res.ReturnTxt}".Trim();
            if (res.ReturnCode == "99" || res.ReturnCode == "0")
                await LoadChannelsAsync();
        }
        catch (Exception ex)
        {
            Status = $"Login failed: {ex.Message}";
        }
    }

    private static string LiveAesToken(string? token)
    {
        if (string.IsNullOrEmpty(token)) return string.Empty;
        return UpLive.Core.Crypto.LiveAesUtils.EncryptToBase64(token, UpLive.Core.Crypto.LiveAesUtils.SignSalt);
    }

    private async Task LoadChannelsAsync()
    {
        try
        {
            Status = "Loading channels...";
            var list = await _api.GetChannelsAsync();
            Categories.Clear();
            Channels.Clear();
            foreach (var cat in list.ReturnLive ?? [])
            {
                Categories.Add(cat);
            }
            if (Categories.Count > 0) SelectedCategory = Categories[0];
            Status = $"Loaded {Categories.Count} categories";
        }
        catch (Exception ex)
        {
            Status = $"Channel load failed: {ex.Message}";
        }
    }

    private async Task PlaySelectedAsync()
    {
        if (SelectedChannel == null) return;
        try
        {
            Status = $"Getting play URL for {SelectedChannel.Name}...";
            var res = await _api.GetPlayUrlAsync(SelectedChannel.Id, 0);
            var url = res.ReturnUri;
            if (string.IsNullOrWhiteSpace(url)) { Status = $"No play URL: {res.ReturnCode} {res.ReturnTxt}"; return; }
            PlayUrl = url;
            Status = $"Playing: {SelectedChannel.Name}";
            PlayRequested?.Invoke(url);
        }
        catch (Exception ex)
        {
            Status = $"Play failed: {ex.Message}";
        }
    }

    public void Dispose() => _api.Dispose();
}