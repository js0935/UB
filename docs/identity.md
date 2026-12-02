# 身份、演算法與錯誤碼

## 1. 成功身份

### 1.1 成功包 A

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

### 1.2 成功包 B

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

## 2. 身份演算法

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

## 3. 請求標頭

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

## 4. 錯誤碼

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

## 5. 關鍵實驗結果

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
