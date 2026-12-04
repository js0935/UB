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
    private string _currentFfToken = "";
    private string _currentPlayToken = "";
    private string _mac;
    private string _ubCode;
    private string _brand;
    private string _model;
    private string _model2;
    private string _chipId;
    private string _deviceVDate;
    private string _channelFilter = "";
    private string _playHost = "";

    public MainViewModel()
    {
        _settings = AppSettings.Load();
        _mac = _settings.Identity.Mac;
        _ubCode = _settings.UbCode;
        _brand = _settings.Identity.Brand;
        _model = _settings.Identity.Model;
        _model2 = _settings.Identity.Model2;
        _chipId = _settings.Identity.ChipId;
        _deviceVDate = _settings.Identity.DeviceVDate;
        _api = new UpLiveApiClient(BuildIdentity());
        _api.SetSession(_settings.LastToken, _settings.LastTokenNewBase64, _settings.UbCode);

        LoginCommand = new RelayCommand(async _ => await LoginAsync());
        LoadChannelsCommand = new RelayCommand(async _ => await LoadChannelsAsync());
        PlayCommand = new RelayCommand(async _ => await PlaySelectedAsync(), _ => SelectedChannel != null);
        SaveSettingsCommand = new RelayCommand(_ => SaveSettings());
    }

    public ObservableCollection<ChannelItemResponse> Categories { get; } = new();
    public ObservableCollection<ChannelItemResponse> Channels { get; } = new();

    public string Status { get => _status; set => Set(ref _status, value); }
    public string LoginCode { get => _loginCode; set => Set(ref _loginCode, value); }
    public string PlayUrl { get => _playUrl; set => Set(ref _playUrl, value); }
    public string CurrentFfToken { get => _currentFfToken; set => Set(ref _currentFfToken, value); }
    public string CurrentPlayToken { get => _currentPlayToken; set => Set(ref _currentPlayToken, value); }
    public string Mac { get => _mac; set => Set(ref _mac, value); }
    public string UbCode { get => _ubCode; set => Set(ref _ubCode, value); }
    public string Brand { get => _brand; set => Set(ref _brand, value); }
    public string Model { get => _model; set => Set(ref _model, value); }
    public string Model2 { get => _model2; set => Set(ref _model2, value); }
    public string ChipId { get => _chipId; set => Set(ref _chipId, value); }
    public string DeviceVDate { get => _deviceVDate; set => Set(ref _deviceVDate, value); }
    public string ChannelFilter { get => _channelFilter; set { if (Set(ref _channelFilter, value)) ApplyChannelFilter(); } }

    public ChannelItemResponse? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (Set(ref _selectedCategory, value))
            {
                _allChannels.Clear();
                if (value?.Channel != null) _allChannels.AddRange(value.Channel);
                ApplyChannelFilter();
            }
        }
    }

    private void ApplyChannelFilter()
    {
        Channels.Clear();
        var f = (ChannelFilter ?? string.Empty).Trim();
        IEnumerable<ChannelItemResponse> src = _allChannels;
        if (!string.IsNullOrWhiteSpace(f))
            src = src.Where(c => (c.DisplayName?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false) || (c.NameEn?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false) || (c.Id?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false));
        foreach (var c in src) Channels.Add(c);
    }

    public ChannelItemResponse? SelectedChannel
    {
        get => _selectedChannel;
        set { if (Set(ref _selectedChannel, value)) PlayCommand.RaiseCanExecuteChanged(); }
    }

    public RelayCommand LoginCommand { get; }
    public RelayCommand LoadChannelsCommand { get; }
    public RelayCommand PlayCommand { get; }
    public RelayCommand SaveSettingsCommand { get; }

    private readonly List<ChannelItemResponse> _allChannels = new();

    public event Action<string>? PlayRequested;

    /// <summary>Optional diagnostic sink (used by --autoplay logging).</summary>
    public Action<string>? Trace { get; set; }

    private void T(string message) => Trace?.Invoke(message);

    private UpLive.Core.Identity.DeviceIdentity BuildIdentity()
    {
        var baseId = _settings.Identity ?? new UpLive.Core.Identity.DeviceIdentity();
        return new UpLive.Core.Identity.DeviceIdentity
        {
            Brand = Brand ?? baseId.Brand,
            Model = Model ?? baseId.Model,
            Model2 = Model2 ?? baseId.Model2,
            DeviceFlag = baseId.DeviceFlag,
            Mac = Mac ?? baseId.Mac,
            UbCode = UbCode ?? baseId.UbCode,
            ChipId = ChipId ?? baseId.ChipId,
            SunXiInfo = baseId.SunXiInfo,
            DeviceVDate = DeviceVDate ?? baseId.DeviceVDate,
            CpuApi = baseId.CpuApi,
            CpuApi2 = baseId.CpuApi2,
            AppLanguage = baseId.AppLanguage,
            Flavor = baseId.Flavor,
            VersionName = baseId.VersionName,
            ApplicationId = baseId.ApplicationId,
        };
    }

    private void SaveSettings()
    {
        _settings.Identity = BuildIdentity();
        _settings.UbCode = UbCode ?? "00000000";
        _settings.Save();
        _api.SetSession(_settings.LastToken, _settings.LastTokenNewBase64, _settings.UbCode);
        Status = $"Settings saved: {_settings.PathForDisplay()}";
    }

    private async Task LoginAsync()
    {
        try
        {
            T("login:start");
            SaveSettings();
            Status = "Logging in...";
            var res = await _api.LoginAsync();
            LoginCode = res.ReturnCode ?? "";
            T($"login:code={res.ReturnCode}");
            var token = res.Config?.ReturnToken ?? "";
            var tokenNew = LiveAesToken(res.Token);
            _settings.LastToken = token;
            _settings.LastTokenNewBase64 = tokenNew;
            _settings.Save();
            _api.SetSession(token, tokenNew, _settings.UbCode);
            Status = $"Login code: {res.ReturnCode} {UpLiveErrorCodes.Describe(res.ReturnCode)}";
            if (res.ReturnCode == "99" || res.ReturnCode == "0")
                await LoadChannelsAsync();
        }
        catch (Exception ex)
        {
            Status = $"Login failed: {ex.Message}";
            T($"login:error {ex.Message}");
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
            T("channels:start");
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
            T($"channels:done categories={Categories.Count}");
        }
        catch (Exception ex)
        {
            Status = $"Channel load failed: {ex.Message}";
            T($"channels:error {ex.Message}");
        }
    }

    private async Task PlaySelectedAsync()
    {
        if (SelectedChannel == null) return;
        try
        {
            T($"play:start id={SelectedChannel.Id}");
            Status = $"Getting play URL for {SelectedChannel.DisplayName}...";
            var res = await _api.GetPlayUrlAsync(SelectedChannel.Id, 0);
            T($"play:code={res.ReturnCode} type={res.ReturnType}");
            var url = res.ReturnUri;
            if (string.IsNullOrWhiteSpace(url)) { Status = $"No play URL: {res.ReturnCode} {UpLiveErrorCodes.Describe(res.ReturnCode)}"; return; }
            PlayUrl = url;
            _playHost = Uri.TryCreate(url, UriKind.Absolute, out var playUri) ? playUri.Host : "";
            if (res.ReturnType == 5)
            {
                Status = $"{SelectedChannel.DisplayName}: YouTube source not supported in MVP";
                return;
            }
            CurrentFfToken = res.ReturnFfToken ?? string.Empty;
            CurrentPlayToken = res.ReturnPlayToken ?? string.Empty;
            Status = $"Playing: {SelectedChannel.DisplayName}";
            T($"play:url={url}");
            PlayRequested?.Invoke(url);
        }
        catch (Exception ex)
        {
            Status = $"Play failed: {ex.Message}";
            T($"play:error {ex.Message}");
        }
    }

    public Dictionary<string, string> GetPlaybackHeaders()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/76.0.3809.132 Safari/537.37",
            ["FLAVOR"] = _settings.Identity.Flavor,
            ["VERSION_NAME"] = _settings.Identity.VersionName,
            ["APPLICATION_ID"] = _settings.Identity.ApplicationId,
            ["Trace_Id"] = Guid.NewGuid().ToString(),
        };
        if (!string.IsNullOrWhiteSpace(_settings.LastTokenNewBase64)) headers["Authorization"] = _settings.LastTokenNewBase64;
        if (!string.IsNullOrWhiteSpace(CurrentFfToken)) headers["fftoken"] = CurrentFfToken;
        if (!string.IsNullOrWhiteSpace(CurrentPlayToken)) headers["playtoken"] = CurrentPlayToken;
        return headers;
    }

    /// <summary>Headless/self-test flow: login, load channels, select the id, and play it.</summary>
    public async Task<bool> AutoPlayAsync(string channelId)
    {
        T($"autoplay:begin id={channelId}");
        await LoginAsync();
        T($"autoplay:login code={LoginCode}");
        if (LoginCode is not ("99" or "0")) return false;
        var channel = Categories.SelectMany(c => c.Channel)
            .FirstOrDefault(c => string.Equals(c.Id, channelId, StringComparison.OrdinalIgnoreCase));
        if (channel == null)
        {
            Status = $"Channel {channelId} not found";
            T("autoplay:channel-not-found");
            return false;
        }
        SelectedCategory = Categories.FirstOrDefault(c => c.Channel.Contains(channel)) ?? SelectedCategory;
        SelectedChannel = channel;
        T($"autoplay:selected {channel.DisplayName}");
        await PlaySelectedAsync();
        return !string.IsNullOrWhiteSpace(PlayUrl);
    }

    /// <summary>Only send auth/fftoken/playtoken to the current play host or known CDN domains.</summary>
    public bool IsSensitivePlaybackHost(Uri uri) =>
        string.Equals(uri.Host, _playHost, StringComparison.OrdinalIgnoreCase) ||
        UpLive.Core.Services.LocalHeaderProxy.IsKnownSensitiveHost(uri.Host);

    public void Dispose() => _api.Dispose();
}