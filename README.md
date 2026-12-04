# UpLive.Win（MVP）

UPLive APK（`com.ubdata.hdtv` 3.5.7）的 Win11 原生重寫 MVP，範圍只有
**登入 + 選台 + 播放**。

## 技術堆疊
- .NET 8 + WPF
- LibVLCSharp.WPF + VideoLAN.LibVLC.Windows
- 不使用模擬器、不含 Android 相容層

## 專案結構
- `UpLive.Core` - 身份、加解密、API 客戶端、資料模型、播放代理
- `UpLive.App` - WPF 介面 + LibVLC 播放器
- `UpLive.Core.Tests` - 加解密與代理測試
- `UpLive.Cli` - 可腳本化的登入／頻道／播放／smoke 檢查

## 目前狀態（對線上服務實測）
- 登入、頻道清單（28 分類 / 約 980 台）、播放網址：皆回 `99`
- 透過 `LocalHeaderProxy` 播放：m3u8 與 TS 片段已於多台頻道驗證
- WPF + LibVLC：`playing`、有視訊輸出、媒體時間持續前進
- 每分類抽 4 台、共 100 台 smoke：全數通過

## 相容移植重點
- `LiveAESUtils`：AES/ECB/PKCS5Padding、自訂金鑰推導、salt `*&^%google$#`
- `AESUtils + UBEDCryUtils`：AES/CBC/PKCS5Padding、金鑰 `W@ms7+2HZ34<iZz>`、
  iv 混淆、device_info 封裝
- 身份／標頭：brand/model/model2/mac/ubcode/chip/serial/chip_id2，
  標頭 `device_info, Authorization, FLAVOR, VERSION_NAME, APPLICATION_ID, Trace_Id, IP_API_ENABLE`
- 成功碼 `99`（`HeadCode.SUCCEED_CODE`）

## 播放標頭注入
LibVLC 無法自訂任意 HTTP 標頭，因此播放改走本機 `LocalHeaderProxy`（`127.0.0.1`）：
- 注入 `Authorization`、`fftoken`、`playtoken`、`FLAVOR`、`VERSION_NAME`、
  `APPLICATION_ID`、`Trace_Id`、`User-Agent`
- 改寫 m3u8 內的片段／金鑰／變體 URI，讓後續請求也走代理
- 代理內部跟隨轉址，相對路徑以最終 URL 為基準解析
- 非播放清單內容原樣透傳，保留 `Range` / `Content-Range`
- `Authorization` / `fftoken` / `playtoken` 只送往目前播放主機或已知
  UPLive/CDN 網域；其他主機只收到一般標頭

## 介面
- 繁體中文、深色科技風（Segoe UI Variable / Microsoft JhengHei UI）
- 分類 / 頻道 / 播放器三欄；欄寬自動貼合文字，不浪費空間
- 工具列：登入、載入頻道、播放、儲存設定，另有登入碼與播放狀態
- 頻道搜尋、雙擊播放、`↑` / `↓` 切換上一台／下一台
- `F11` 或播放器右上角 ⤢ 切換全螢幕；全螢幕只顯示視訊，
  以 `Esc`、`F11` 或 `Alt+Enter` 離開
- 身分／進階設定收在可展開區塊
- 應用程式圖示為藍色大寫 U（`tools/make-icon.ps1` 產生）

## 執行
```powershell
cd D:\UPLive\UpLive.Win
.\build.ps1 build
.\build.ps1 test
.\build.ps1 run

# 可腳本化檢查
.\build.ps1 cli login
.\build.ps1 cli channels
.\build.ps1 cli play 333
.\build.ps1 smoke 333
.\build.ps1 cli smokeall --limit 4 --max 100
.\build.ps1 cli dump 333
.\build.ps1 cli hosts --limit 4 --max 100
.\build.ps1 cli url https://example.com/live/master.m3u8

# 無人操作播放驗證（VLC 事件寫入 log）
.\build.ps1 autoplay 333

# 全螢幕自動播放
dotnet run --project .\UpLive.App -c Debug -- --autoplay 333 --fullscreen --log D:\UPLive\uplive-fs.log

# Release（win-x64，約 107 MB）
.\build.ps1 publish
```

`--autoplay <channelId> [--log <path>]` 會記錄 buffering / playing / vout / time，
可不點擊即驗證播放；`--fullscreen` 於啟動時直接進入無邊框全螢幕。

## 設定
使用者設定存於 `%LOCALAPPDATA%\UpLive.Win\settings.json`，請勿提交機密資料。

## 已知風險 / 待辦
- 身份沿用 CDB3 靜態預設；其他盒子可能需要真實的 chip_id / sunxi / mac / ubcode
- 部分頻道可能需要 P2P 或特殊 `return_type` 處理（type 5 = YouTube）
- HTTPS 播放走正常 TLS 驗證；API 客戶端僅對已知舊主機允許過期／不受信任鏈，
  主機名不符或缺少憑證仍會拒絕
- `return_type == 5`（YouTube）會偵測並跳過，狀態列顯示原因
- DNS / VPN / 語音 / WebRTC 在 MVP 中刻意排除
- 法務／授權：本專案為逆向相容實作，使用前請確認服務授權
