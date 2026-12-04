# UpLive.Win (MVP)

Win11 native rewrite MVP for UPLive APK (`com.ubdata.hdtv` 3.5.7), scope:
**login + channel selection + playback**.

## Stack
- .NET 8, WPF
- LibVLCSharp.WPF + VideoLAN.LibVLC.Windows
- No emulator / no Android compatibility layer

## Projects
- `UpLive.Core` - identity, crypto, API client, models, playback proxy
- `UpLive.App` - WPF UI + LibVLC player
- `UpLive.Core.Tests` - crypto + proxy tests
- `UpLive.Cli` - scriptable login/channel/play/smoke checks

## Status (live service)
- Login, channel list (28 categories / 981 channels) and play URL: verified (`99`)
- Playback through `LocalHeaderProxy`: m3u8 + TS segments verified on 7 channels
- WPF + LibVLC: `playing`, video output active, media time advancing

## Key compatibility ports
- `LiveAESUtils`: AES/ECB/PKCS5Padding, custom key derivation, salt `*&^%google$#`
- `AESUtils + UBEDCryUtils`: AES/CBC/PKCS5Padding, key `W@ms7+2HZ34<iZz>`,
  iv obfuscation, device_info envelope
- Identity/header: brand/model/model2/mac/ubcode/chip/serial/chip_id2 +
  headers `device_info, Authorization, FLAVOR, VERSION_NAME, APPLICATION_ID, Trace_Id, IP_API_ENABLE`
- Success code `99` (`HeadCode.SUCCEED_CODE`)

## Playback header injection
LibVLC cannot set arbitrary HTTP headers, so the app routes media through
`LocalHeaderProxy` on `127.0.0.1`:
- injects `Authorization`, `fftoken`, `playtoken`, `FLAVOR`, `VERSION_NAME`,
  `APPLICATION_ID`, `Trace_Id`, `User-Agent`
- rewrites m3u8 segment/key/variant URIs to stay on the proxy
- follows redirects internally, resolves relative URIs against the final URL
- passes binary bodies through with `Range` / `Content-Range`
- sends `Authorization`/`fftoken`/`playtoken` only to the current play host or known
  UPLive/CDN domains; other hosts get only generic headers

## Run
```powershell
cd D:\UPLive\UpLive.Win
.\build.ps1 build
.\build.ps1 test
.\build.ps1 run

# scriptable checks
.\build.ps1 cli login
.\build.ps1 cli channels
.\build.ps1 cli play 333
.\build.ps1 smoke 333
.\build.ps1 cli smokeall --limit 4 --max 100
.\build.ps1 cli dump 333
.\build.ps1 cli hosts --limit 4 --max 100
.\build.ps1 cli url https://example.com/live/master.m3u8

# headless playback verification (writes VLC events to a log)
.\build.ps1 autoplay 333

# release build (win-x64 only, ~107 MB)
.\build.ps1 publish
```

`--autoplay <channelId> [--log <path>]` logs buffering/playing/vout/time so playback
can be verified without manual clicking.

## Settings
User settings are stored at `%LOCALAPPDATA%\UpLive.Win\settings.json`. Do not commit secrets.

## Known risks / TODO
- Identity is CDB3-static default; other boxes may need real chip_id/sunxi/mac/ubcode.
- Some channels may require P2P or special `return_type` handling (type 5 = YouTube).
- HTTPS playback uses normal TLS validation; the API client allows expired/untrusted
  chains only for known legacy hosts (hostname mismatch/missing cert still rejected).
- `return_type == 5` (YouTube) is detected and skipped with a status message.
- DNS/VPN/voice/WebRTC intentionally excluded in MVP.
- Legal/authorization: reverse-engineered compatibility; confirm rights to use the service.
