# UPLive 裝置身份與 MAC 綁定技術筆記

本 repo 只記錄 UPLive（`com.ubdata.hdtv`）相關的裝置身份修補、登入錯誤定位、可用 APK 建置與實測結果。

---

## 1. 結論

- 基底是已修好的 UPLive 3.5.7：
  `C:\Users\JS\Documents\uplive-mac-fix\uplive-mac-002769234947.apk`
- 該基底原本功能完整，但舊身份 `002769234947` 被後端標記為 `081`。
- 換成新 MAC 後 `081` 消失，但若 `model` 不對會變成 `094`。
- 已找到可用組合：`brand=google`、`model=model2=S900`、`ubcode=00000000`、新 MAC。
- 兩組不同 MAC 搭配 `model=S900` 都在 A71 成功登入與播放。
- 登入、分類 touch、頻道 touch、「選台」、播放都通過實測。
- APK 不能改變來源 IP，也不能避免伺服器端已生效的黑名單。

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
| 成功包 A | `D:\Rom\UPLive_MAConly_S900_0027457BCDA2.apk` |
| 成功包 A SHA256 | `113959DAC0A737586CF3EDE899E5ED557218777644CD31AD43A4A7F1CBE82CAA` |
| 成功包 B | `D:\Rom\UPLive_S900_00274578CDB3.apk` |
| 成功包 B SHA256 | `E9AC212C41B545703A6145931897F6B57EF50AEAAB558CCC0ADAEC95DF988E5F` |
| 簽章 | Android Debug |
| 簽章 SHA-256 | `7d22a30c1abf8b44e7edf90cb930f65a2895b8af923a31f5abb70966e11584b2` |

---

## 3. 成功身份

### 3.1 成功包 A

```text
mac       = 0027457BCDA2
mac colon = 00:27:45:7B:CD:B2
brand     = google
model     = S900
model2    = S900
ubcode    = 00000000
serial    = b66d37351177cbda7dbe98e000c85dcc
chip_id   = 3c7421d00146464c00003c0000000000
chip_id2  = 27c5009c05d09d8ba9bd55977c525fa0
```

### 3.2 成功包 B

```text
mac       = 00274578CDB3
mac colon = 00:27:45:78:CD:B3
brand     = google
model     = S900
model2    = S900
ubcode    = 00000000
serial    = 3e0cd0e2a5c64c0666453c2d24cf4a15
chip_id   = 3c7421d00146464c00003c0000000000
chip_id2  = 27c5009c05d09d8ba9bd55977c525fa0
```

`chip_id2` 是程式由 `chip_id` 即時計算，不是固定字串。

---

## 4. 身份演算法

`serial` 公式：

```text
MD5(
  MD5(brand + MD5(mac) + model + MD5("Gooooogle") + "201306@202106>")
  + "Ub"
)
```

`chip_id2` 公式：

```text
MD5(
  MD5("LIVE@" + MD5(chip_id) + "@usLOFJ88#9901")
)
```

加密常數：

```text
AES key     = W@ms7+2HZ34<iZz>
SignSalt    = *&^%google$#
{} 加密結果 = kZqUOh3qjpIK8B/kc6ybaw==
```

---

## 5. 請求標頭

登入相關標頭必須維持 UPLive 值：

```text
FLAVOR: UpLive
VERSION_NAME: 3.5.7
APPLICATION_ID: com.ubdata.hdtv
```

`IP_API_ENABLE` 固定送出：

```text
IP_API_ENABLE: 1
```

把它改成 `0` 後，失敗設備仍出現 `081`，代表該 flag 不是黑名單開關。

程式中沒有發現：

```text
X-Forwarded-For
X-Real-IP
```

所以 APP 沒有上報可竄改的 IP 欄位，伺服器取得的是 TCP 來源公網 IP。

---

## 6. 錯誤碼

```text
081 = 0x51  = AUTH_DEVICE_BLACKLIST_NEW
090         = AUTH_DEVICE_POLICY_DISABLED
092         = AUTH_DEVICE_POLICY_REGION
093         = AUTH_DEVICE_POLICY_THIRD_PARTY
094         = AUTH_DEVICE_POLICY_MODEL
095         = AUTH_DEVICE_POLICY_BRAND
096         = AUTH_DEVICE_INFO_INCOMPLETE
```

`-10` 是 `-10403` 被截斷後的顯示。  
`-10` 的根因是請求標頭，改回 UPLive 標頭即可。

`081` 顯示格式由 `%03d` 產生，例如：

```text
禁止使用，請您私聊客服人員(081)(XXXXXXXX)(81)
```

後面的 8 位代碼是 server trace，每次不同。

---

## 7. 關鍵實驗結果

| 身份 | 結果 |
|---|---|
| 舊 MAC `002769234947` + `model=X12` | `081` |
| 新 MAC `0027457BCDA2` + `ubcode=381710502962` + `model=X12` | `094` |
| 新 MAC + `ubcode=381710502962` + `model=UBOX4 S900 ProBT` | `094` |
| 新 MAC + `ubcode=381710502962` + `model=S900 ProBT` | `094` |
| 新 MAC + `ubcode=381710502962` + `model=UBOX4` | `094` |
| 新 MAC + `ubcode=00000000` + `model=X12` | `094` |
| 新 MAC + `ubcode=00000000` + `model=S900` | 成功 |
| 第二組 MAC + `ubcode=00000000` + `model=S900` | 成功 |

結論：

- 提供者給的 `UB: 381710502962` 是盒子序號，不是 `device_info.ubcode`。
- 寫成 `ubcode` 會造成身份不一致。
- 真正關鍵是 `model=S900`。
- 至少兩組 MAC 都能搭配 `model=S900` 成功。

---

## 8. 建置流程

工作 tree 由基底 `uplive_ref_full` 衍生。

需要修改的檔案：

```text
smali/com/liveplayer/tv/utils/DeviceConfiguration.smali
  - 無冒號 MAC，例如 0027457BCDA2
  - 有冒號 MAC，例如 00:27:45:7B:CD:B2

smali/com/liveplayer/tv/AppContext.smali
  - getAppModel()   -> S900
  - getAppModel2()  -> S900

smali/com/liveplayer/baselib/api/Networks$HeaderRequestInterceptor.smali
  - UB_CODE_KEY 預設值 -> 00000000
  - 保留 FLAVOR / VERSION_NAME / APPLICATION_ID / IP_API_ENABLE
```

建置指令流程：

```powershell
apktool b <tree> -o unsigned.apk
zipalign -f -p 4 unsigned.apk aligned.apk
apksigner sign --ks "$env:USERPROFILE\.android\debug.keystore" `
  --ks-pass pass:android --key-pass:android `
  --ks-key-alias androiddebugkey aligned.apk
```

build-tools：`35.0.1`

最終 APK 內含：

```text
classes.dex
classes2.dex
```

且不含 Frida / Gadget / jiagu / StubApp 相關項目。

---

## 9. A71 實測

測試設備：

```text
R58NA336N8H
product = a71zh
model   = SM_A715F
Android = 13
ABIs    = arm64-v8a, armeabi-v7a, armeabi
root    = no
```

兩包都通過：

- 登入成功，進入 `MainActivity`
- 沒有 `081` 或 `094`
- 沒有 `showErrorDialog`
- 「選台」按鈕可開啟分類 / 頻道面板
- 分類 touch 切到 `Movie` 成功
- 頻道 touch 後開始播放
- `DPAD_LEFT` 開啟「常看頻道」，`OK` / `DPAD_RIGHT` 重新啟動播放
- `c2.android.aac.decoder` 進入 `RUNNING`
- `AudioTrack` 進入 `started`
- `OMX.qcom.video.decoder.avc` 正常啟動

測試後已卸載 `com.ubdata.hdtv`，A71 還原：

```text
http_proxy = :0
package_verifier_enable = 1
verifier_verify_adb_installs = 1
```

---

## 10. 多人使用與黑名單風險

後端風控看的是：

```text
裝置身份（MAC / serial / model / chip_id）
+ 帳號
+ 來源公網 IP
+ 登入行為（同時在線、切換頻率）
```

把同一組身份給多人、多帳號、不同網路使用，後端會看到同一 serial 出現在不同 IP 與不同帳號，容易觸發 `081`。

APK 不能解決這點：

- APP 沒有送上可竄改的 IP 欄位
- 沒有 `X-Forwarded-For` / `X-Real-IP`
- 伺服器取得的是 TCP 來源公網 IP
- 最終 APK 不得依賴 VPN / proxy / MITM
- IP 頻繁跳動反而更可疑

降低誤判的測試方式：

1. 一機、一帳號、一網路、一身份
2. 不要多人同時登入
3. 不要短時間內頻繁清除資料 / 重裝 / 切換帳號
4. 每組身份只配一個帳號
5. 測試間隔拉開

較安全的做法：

- 向服務方申請多設備 / 多帳號授權或白名單
- 每個使用者用自己的合法設備身份
- 若有多組合法 MAC，應各生成獨立 APK，不要共用同一組身份

一旦某組身份被伺服器標成 `081`，本機 APK 無法解除。

---

## 11. 限制

- APK 無法固定或偽造來源 IP。
- 伺服器端黑名單無法靠本機修補解除。
- 最终產物不含任何分析用 hook 或診斷輸出。
- 正式版只保留錯誤碼顯示，不輸出 debug log。
