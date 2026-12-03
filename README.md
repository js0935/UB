# UpLive.Win (MVP)

Win11 native rewrite MVP for UPLive APK (`com.ubdata.hdtv` 3.5.7), scope: **login + channel selection + playback**.

## Stack
- .NET 8, WPF
- LibVLCSharp.WPF + VideoLAN.LibVLC.Windows
- No emulator / no Android compatibility layer

## Projects
- `UpLive.Core` - identity, crypto, API client, models
- `UpLive.App` - WPF UI + LibVLC player
- `UpLive.Core.Tests` - crypto/unit tests

## Evidence base
- APK: `D:\UPLive\UPLive_S900_00274578CDB3.apk`
- REA evidence: `ev_31203fe0eca3647a84201a550c708818ac15e4ff277812cfb2645222bf6ab296`, `ev_3b5e67b493fffd2ec287b6756dd912ceb5a742f7e5674137e6a483a59e9c6bf5`, `ev_789d67e10da73ea178ebb998271492700454d83cf6cd932e19fb6755ee884373`
- Static jadx: `C:\Users\JS\AppData\Local\Temp\opencode\apkfix\uplive_cdb3_jadx`

## Key compatibility ports
- `LiveAESUtils`: AES/ECB/PKCS5Padding, custom key derivation, salt `*&^%google$#`
- `AESUtils + UBEDCryUtils`: AES/CBC/PKCS5Padding, key `W@ms7+2HZ34<iZz>`, iv obfuscation, device_info envelope
- Identity/header: brand/model/model2/mac/ubcode/chip/serial/chip_id2 + headers `device_info,Authorization,FLAVOR,VERSION_NAME,APPLICATION_ID,Trace_Id,IP_API_ENABLE`

## Run
```powershell
cd D:\UPLive\UpLive.Win
dotnet build
dotnet test
dotnet run --project .\UpLive.App\UpLive.App.csproj
```

## Settings
User settings are stored at `%LOCALAPPDATA%\UpLive.Win\settings.json`. Do not commit secrets.

## Known risks / TODO
- Need real endpoint validation against live service; success/error codes may vary.
- `device_info` field naming/JSON order may matter; current impl uses explicit property names.
- Playback may require P2P/token handling for some channels; MVP plays returned URI directly via LibVLC.
- DNS/VPN/voice/WebRTC intentionally excluded in MVP.