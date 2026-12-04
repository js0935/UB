# UPLive 裝置身份與 MAC 綁定技術筆記

本 repo 只記錄 UPLive（`com.ubdata.hdtv`）相關的裝置身份修補、登入錯誤定位、可用 APK 建置與實測結果。

---

## 1. 結論

- 基底是已修好的 UPLive 3.5.7：`uplive-mac-002769234947.apk`。
- 該基底功能完整，但舊身份 `002769234947` 被後端標記為 `081`。
- 換成新 MAC 後 `081` 消失；若 `model` 不對會變成 `094`。
- 可用組合：`brand=google`、`model=model2=S900`、`ubcode=00000000`、新 MAC。
- 兩組不同 MAC 搭配 `model=S900` 都在 A71 成功登入與播放。
- APK 不能改變來源 IP，也不能解除伺服器端已生效的黑名單。

---

## 2. 檔案與雜湊

| 項目 | 值 |
|---|---|
| 基底 UPLive | `C:\Users\JS\Documents\uplive-mac-fix\uplive-mac-002769234947.apk` |
| 基底 SHA256 | `717DE86023BD78CC4B5F50A7C63517DC3F5A1E380697B268B56DDD6CFF831019` |
| 基底 Package | `com.ubdata.hdtv` |
| 基底版本 | `versionCode=999`, `versionName=3.5.7` |
| 注入用 classes2.dex | 4,967,484 bytes |
| classes2.dex MD5 | `5213259c363e050a6355fe54221225f3` |
| 成功包 A | `D:\UPLive\UPLive_MAConly_S900_0027457BCDB2.apk` |
| 成功包 A SHA256 | `113959DAC0A737586CF3EDE899E5ED557218777644CD31AD43A4A7F1CBE82CAA` |
| 成功包 B | `D:\UPLive\UPLive_S900_00274578CDB3.apk` |
| 成功包 B SHA256 | `E9AC212C41B545703A6145931897F6B57EF50AEAAB558CCC0ADAEC95DF988E5F` |
| 簽章 | Android Debug |
| 簽章 SHA-256 | `7d22a30c1abf8b44e7edf90cb930f65a2895b8af923a31f5abb70966e11584b2` |

注意：

- 成功包 A 檔名中的 `BCDB2` 是歷史拼字錯誤；dex 內實際 MAC 為 `0027457BCDA2`。
- `D:\Rom` 目前已不存在，兩個成功包現放在 `D:\UPLive`。

---

## 3. 文件索引

- [身份、演算法與錯誤碼](docs/identity.md)
- [建置流程與腳本](docs/build.md)
- [A71 實測、風險與限制](docs/testing.md)
- [文件總覽](docs/README.md)

---

## 4. repo 內容

本 repo 只包含：

```text
README.md
docs/
scripts/
```

不包含：

- APK 本體
- dex / decompiled tree
- 除錯紀錄
- hook / Frida / diagnostic 程式

腳本是建置當下的工作流程記錄；重新執行前需依本機環境調整路徑，詳見 [建置流程](docs/build.md)。

---

## 5. Win11 原生客戶端（MVP）

`win11/` 為 C# .NET 8 + WPF + LibVLCSharp 重寫的登入/選台/播放 MVP，
不使用模擬器或 Android 相容層。已對線上服務驗證登入、頻道與播放。

### 介面
- 繁體中文、深色科技風；分類 / 頻道 / 播放器三欄，欄寬自動貼合文字
- 工具列：登入、載入頻道、播放、儲存設定，並顯示登入碼與播放狀態
- 頻道搜尋、雙擊播放
- `↑` / `↓` 切換上一台 / 下一台（全螢幕時同樣可用）
- `F11` 或播放器右上角 ⤢ 切換全螢幕；全螢幕只顯示視訊，
  以 `Esc`、`F11` 或 `Alt+Enter` 離開
- 應用程式圖示為藍色大寫 U（由 `win11/tools/make-icon.ps1` 產生）

### 播放
- 以本機 `LocalHeaderProxy` 注入 `Authorization`、`fftoken`、`playtoken`、
  `FLAVOR`、`VERSION_NAME`、`APPLICATION_ID`、`Trace_Id`、`User-Agent`
- 支援 HTTP/HTTPS、內部轉址、m3u8 重寫、Range / 206 透傳
- 敏感標頭只送往目前播放主機或已知 CDN 網域，避免外洩

### 指令
- 建置：`cd win11; .\build.ps1 build`
- 測試：`.\build.ps1 test`（目前 12/12 通過）
- 線上檢查：`.\build.ps1 cli login`、`.\build.ps1 smoke 333`、
  `.\build.ps1 cli smokeall --limit 4 --max 100`
- 播放驗證：`.\build.ps1 autoplay 333`
- 全螢幕驗證：`dotnet run --project .\UpLive.App -c Debug -- --autoplay 333 --fullscreen`
- Release：`.\build.ps1 publish`（win-x64，約 107 MB）
- 說明：[win11/README.md](win11/README.md)