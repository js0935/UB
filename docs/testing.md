# A71 實測、風險與限制

## 1. 測試設備

```text
serial  = R58NA336N8H
product = a71zh
model   = SM_A715F
Android = 13
ABIs    = arm64-v8a, armeabi-v7a, armeabi
root    = no
```

---

## 2. 兩包共同實測結果

兩個成功包都通過：

- 登入成功，進入 `MainActivity`
- 沒有 `081` 或 `094`
- 沒有 `showErrorDialog`
- 「選台」按鈕可開啟分類 / 頻道面板
- 分類 touch 切到 `Movie` 成功
- 頻道 touch 後開始播放
- `DPAD_LEFT` 開啟「常看頻道」
- `OK` / `DPAD_RIGHT` 重新啟動播放
- `c2.android.aac.decoder` 進入 `RUNNING`
- `AudioTrack` 進入 `started`
- `OMX.qcom.video.decoder.avc` 正常啟動

測試後已卸載候選包，A71 還原至測試前狀態：

```text
http_proxy = :0
package_verifier_enable = 1
verifier_verify_adb_installs = 1
```

---

## 3. 歷史分析資料判斷

`D:\UPLive\analysis` 內的資料是較早的探測分支，不應作為正式包：

| 檔案 | 內容 | 判斷 |
|---|---|---|
| `uplive-mac-only-v2.apk` | MAC `002850C8AB6A`，無 `S900` | 早期 MAC-only 試驗 |
| `uplive-mac-sn-v3.apk` | MAC `002850C8AB6A` + serial `992306203020` | 早期 serial 試驗 |
| `uplive-v9-probe-backup.apk` | `X12` + serial `992306203020` + chip `3C4E0C8A5957` | probe / diagnostic 分支，`X12` 已知會 `094` |
| `real-classes-PATCHED.dex` | 與 `uplive-v9-probe-backup.apk` 的 `classes.dex` 相同 | 同上，探測用 dex |
| `real-classes.dex` | 未修補 dex | 僅供参考 |
| `real-classes2.dex` | 不是成功包使用的 `classes2.dex` | 不需要 |
| `app-running.png` | 執行截圖 | 僅供證據保留 |

這些檔案都沒有成功身份 `0027457BCDA2` / `00274578CDB3` / `S900`，不能取代兩個成功包。

---

## 4. 多人使用與黑名單風險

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

## 5. 限制

- APK 無法固定或偽造來源 IP。
- 伺服器端黑名單無法靠本機修補解除。
- 最終產物不含任何分析用 hook 或診斷輸出。
- 正式版只保留錯誤碼顯示，不輸出 debug log。
