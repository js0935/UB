using Sharpcaster;
using Sharpcaster.Models;
using Sharpcaster.Models.Media;

namespace UpLive.Core.Chromecast;

/// <summary>
/// Minimal Google Cast sender: connects to a receiver, launches the default media
/// receiver and loads a live/VOD stream. The stream URL is expected to be reachable
/// by the device (normally a LAN proxy URL that injects the UpLive playback headers).
/// </summary>
public sealed class ChromecastController : IAsyncDisposable
{
    /// <summary>Google's built-in Default Media Receiver application id.</summary>
    public const string DefaultMediaReceiverAppId = "CC1AD845";

    private ChromecastClient? _client;
    private string? _endpoint;

    /// <summary>Optional sink for connection/playback diagnostics (best effort).</summary>
    public Action<string>? Log { get; set; }

    private void Trace(string message)
    {
        try { Log?.Invoke(message); } catch { /* diagnostics must never break casting */ }
    }

    /// <summary>Connects to <paramref name="device"/> (replacing any existing connection).</summary>
    public async Task ConnectAsync(ChromecastDevice device)
    {
        await DisconnectAsync().ConfigureAwait(false);

        var receiver = new ChromecastReceiver
        {
            Name = device.Name,
            DeviceUri = device.DeviceUri,
            Port = device.Port,
            Model = device.Model ?? string.Empty,
        };

        var client = new ChromecastClient();
        Trace($"connect {device.Name} ({device.Endpoint})");
        await client.ConnectChromecast(receiver).ConfigureAwait(false);

        _client = client;
        _endpoint = device.Endpoint;
        Trace("connected");
    }

    /// <summary>
    /// Connects if needed, launches the media receiver and loads <paramref name="url"/>.
    /// Throws when the receiver reports that it cannot play the stream.
    /// </summary>
    public async Task PlayAsync(
        ChromecastDevice device,
        string url,
        string title,
        string contentType,
        bool live)
    {
        if (_client == null || !string.Equals(_endpoint, device.Endpoint, StringComparison.OrdinalIgnoreCase))
            await ConnectAsync(device).ConfigureAwait(false);

        Trace($"launch {DefaultMediaReceiverAppId}");
        await _client!.LaunchApplicationAsync(DefaultMediaReceiverAppId, true).ConfigureAwait(false);

        var media = new Media
        {
            ContentId = url,
            ContentUrl = url,
            ContentType = contentType,
            StreamType = live ? StreamType.Live : StreamType.Buffered,
            Metadata = new MediaMetadata { Title = title },
        };

        Trace($"load url={url} type={contentType} stream={(live ? "LIVE" : "BUFFERED")}");
        var status = await _client.MediaChannel.LoadAsync(media).ConfigureAwait(false);
        Trace($"load status state={status?.PlayerState} idle={status?.IdleReason ?? "-"}");

        ThrowIfIdleError(status);

        // Give the receiver a moment to actually start; a load command alone does not
        // guarantee playback. Report a real failure instead of a false "success".
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(1000).ConfigureAwait(false);

            MediaStatus? current;
            try { current = await _client.MediaChannel.GetMediaStatusAsync().ConfigureAwait(false); }
            catch (Exception ex)
            {
                Trace($"status poll failed: {ex.Message}");
                return;
            }

            if (current == null) continue;
            if (current.PlayerState is PlayerStateType.Playing or PlayerStateType.Buffering)
            {
                Trace($"playback state={current.PlayerState}");
                return;
            }

            if (current.PlayerState == PlayerStateType.Idle)
            {
                var reason = string.IsNullOrWhiteSpace(current.IdleReason) ? "IDLE" : current.IdleReason;
                Trace($"playback stopped: {reason}");
                if (string.Equals(reason, "ERROR", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("電視回報無法播放此串流（可能是格式不支援或連不到代理）");
                return;
            }
        }

        // Still loading after the grace period; leave it to the device.
        Trace("playback still loading after grace period");
    }

    private static void ThrowIfIdleError(MediaStatus? status)
    {
        if (status?.PlayerState == PlayerStateType.Idle &&
            string.Equals(status.IdleReason, "ERROR", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("電視回報無法播放此串流（可能是格式不支援或連不到代理）");
        }
    }

    /// <summary>Stops playback on the receiver but keeps the connection open.</summary>
    public async Task StopAsync()
    {
        if (_client == null) return;
        try { await _client.MediaChannel.StopAsync().ConfigureAwait(false); }
        catch { /* No active media session / device gone. */ }
    }

    /// <summary>Disconnects and releases the Cast connection.</summary>
    public async Task DisconnectAsync()
    {
        var client = _client;
        _client = null;
        _endpoint = null;
        if (client == null) return;

        try { await client.DisconnectAsync().ConfigureAwait(false); } catch { }
        try { await client.Dispose().ConfigureAwait(false); } catch { }
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync().ConfigureAwait(false);
}
