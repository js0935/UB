# 建置流程與腳本

## 1. 建立環境

記錄時的環境：

```text
Windows
Python 3
apktool       = C:\Users\JS\scoop\shims\apktool.bat
build-tools   = C:\Users\JS\AppData\Local\Android\Sdk\build-tools\35.0.1
keystore      = %USERPROFILE%\.android\debug.keystore
alias         = androiddebugkey
store/key pass = android
```

基底 tree 由 `uplive-mac-002769234947.apk` 以 apktool 反編譯而得，命名為 `uplive_ref_full`。  
tree 本身沒有放進本 repo，需自行用基底 APK 重新產生。

---

## 2. 需要修改的 smali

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

不要改動：

```text
FLAVOR: UpLive
VERSION_NAME: 3.5.7
APPLICATION_ID: com.ubdata.hdtv
```

---

## 3. build script

| 腳本 | 用途 |
|---|---|
| [`scripts/build_uplive_maconly_s900.py`](../scripts/build_uplive_maconly_s900.py) | 從 MAC-only tree 把 `model` / `model2` 從 `X12` 改成 `S900`，產出成功包 A |
| [`scripts/build_uplive_s900_newmac.py`](../scripts/build_uplive_s900_newmac.py) | 從成功包 A tree 把 MAC 改成 `00274578CDB3`，產出成功包 B |

腳本保留建置當下的工作流程。路徑是原機器紀錄：

- `BASE` / `BT` / `APKTOOL` 需依本機環境調整。
- 腳本內的 `D:\Rom` 是歷史輸出路徑，目前該資料夾已不存在。
- 目前成功包放在 `D:\UPLive`，重新執行前請把 `dest` 改成實際輸出目錄。

腳本不包含 hook、Frida、Gadget、診斷 Toast、暫存 log 或 stack trace 輸出。

---

## 4. 指令流程

```powershell
apktool b <tree> -o unsigned.apk
zipalign -f -p 4 unsigned.apk aligned.apk
apksigner sign --ks "$env:USERPROFILE\.android\debug.keystore" `
  --ks-pass pass:android --key-pass:android `
  --ks-key-alias androiddebugkey aligned.apk
```

---

## 5. 產物

最終 APK 內含：

```text
classes.dex
classes2.dex
```

且不含：

```text
Frida
Gadget
jiagu
StubApp
```

預期 SHA256：

```text
113959DAC0A737586CF3EDE899E5ED557218777644CD31AD43A4A7F1CBE82CAA
E9AC212C41B545703A6145931897F6B57EF50AEAAB558CCC0ADAEC95DF988E5F
```

---

## 6. 基本驗證

```powershell
Get-FileHash -Algorithm SHA256 .\UPLive_MAConly_S900_0027457BCDB2.apk
apksigner verify --print-certs .\UPLive_MAConly_S900_0027457BCDB2.apk
aapt dump badging .\UPLive_MAConly_S900_0027457BCDB2.apk
```

檢查重點：

- `package` 仍為 `com.ubdata.hdtv`
- `versionName` 仍為 `3.5.7`
- 簽章 SHA-256 與根 README 一致
- APK SHA256 與上表一致
