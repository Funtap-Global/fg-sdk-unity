# Funtap Global SDK — Unity

SDK cho game mobile Funtap: quảng cáo (AppLovin MAX + AdMob backfill), tracking (AppsFlyer, Firebase), Remote Config, Crashlytics, IAP, consent (UMP + ATT), deeplink.

Namespace gốc: `FunGlobalSDK`. Package id: `com.funtap.global.sdk`.

> **Repo này là bản phát hành, không phải nơi phát triển.** Code gốc nằm ở GitLab nội bộ (`git.mobgame.mobi/ftgames/fg-sdk`) cùng project demo để test. Repo này chỉ chứa riêng thư mục package, root là `package.json`, để Unity cài thẳng bằng git URL mà không phải kéo cả project về.

---

## Cài vào project

Mở `Packages/manifest.json`, thêm vào `dependencies`:

```json
"com.funtap.global.sdk": "https://github.com/ducta-fg-dev/fg-sdk.git#4.1.4"
```

Dùng SSH thì:

```json
"com.funtap.global.sdk": "ssh://git@github.com/ducta-fg-dev/fg-sdk.git#4.1.4"
```

Phần sau dấu `#` là **tag**. Đổi tag là đổi bản SDK.

### Ba thứ phải biết trước khi cài

**1. Repo đang private.** Unity chạy `git` ở chế độ không có terminal — git mà hỏi mật khẩu là Unity chết lặng, không có chỗ nhập. Nên credential phải nằm sẵn trên máy trước khi bấm cài:

- **SSH** — key không đặt passphrase, hoặc đã nạp vào `ssh-agent`.
- **HTTPS** — Git Credential Manager đã lưu sẵn PAT (thử `git ls-remote https://github.com/ducta-fg-dev/fg-sdk.git`, chạy im lặng là xong).

Máy CI cũng cần đúng thứ đó.

**2. Phải có `git` trong PATH**, bản 2.14 trở lên. Unity gọi git của hệ thống chứ không tự mang theo.

**3. Bỏ `#tag` là lấy HEAD của branch mặc định, KHÔNG phải bản mới nhất.** Git URL không có khái niệm "latest" như npm registry. Không ghi tag là nhận đúng commit cuối trên `main`, kể cả khi đó là code đang làm dở. **Luôn ghi tag khi cài vào project game.**

---

## Các bản đã phát hành

| Tag | Ghi chú |
|---|---|
| `4.1.4` | Bản đầu đưa lên repo này |

Tag đặt đúng bằng số trong `package.json`, không có tiền tố `v` — giống quy ước đang dùng trên GitLab.

Lịch sử thay đổi đầy đủ: [CHANGELOG.md](CHANGELOG.md).

---

## Yêu cầu

- Unity **2022.3** trở lên.
- Dependency tự kéo theo: `com.unity.nuget.newtonsoft-json` 3.2.1, `com.unity.ads.ios-support` 1.0.1.
- **8 SDK bên thứ 3** (AppLovin MAX, AdMob, AppsFlyer, Firebase Analytics / Remote Config / Crashlytics / Messaging, Unity IAP) **không nằm trong package này**. Cài qua **FGSDK > FGSDK Manager > tab General**, cài lần lượt từng gói một — làm vậy mới đúng bộ version đã test khớp nhau.

Sau khi cài package, mở **FGSDK > FGSDK Manager** rồi theo thứ tự: cài SDK bên thứ 3 → **FGSDK > Fetch Config** kéo config → **FGSDK > Setting > Android Setting** (và **iOS Setting** nếu build iOS) → **FGSDK > Create Sdk Prefab To Scene(Init Manual)** đặt prefab vào scene build index 0.

---

## Scripting Define Symbols

FGSDK tự bật/tắt theo SDK có mặt trong project, không phải đặt tay:

| Symbol | Module |
|---|---|
| `APPLOVIN_MAX_ENABLE` | AppLovin MAX |
| `ADMOB_SDK_ENABLE` | AdMob provider |
| `GOOGLE_MOBILE_ADS_ENABLE` | Google UMP consent |
| `APPSFLYER_SDK_ENABLE` | AppsFlyer |
| `FIREBASE_ANALYTIC_ENABLE` | Firebase Analytics |
| `FIREBASE_REMOTECONFIG_ENABLE` | Firebase Remote Config |
| `FIREBASE_CRASHLYTIC_ENABLE` / `FIREBASE_MESSAGING_ENABLE` | Crashlytics / FCM |
| `UNITY_IAP_ENABLE` | Unity IAP |

Ba cái đặt tay, nhớ xử lý trước khi phát hành:

| Symbol | |
|---|---|
| `DISABLE_SDK_DEBUGGER` | **bật** khi build bản phát hành — tắt toàn bộ log SDK |
| `FG_TEST_ADS` | **tắt** khi phát hành — thay mọi ad unit AdMob bằng test id của Google |
| `APPSFLYER_CONNECTOR_SANDBOX` | **tắt** khi phát hành — AF ROI360 sandbox |

---

## Báo lỗi

Mỗi lần build, SDK xuất file `*_BUILD_INFO.txt` nằm cạnh file build (hoặc chạy tay **FGSDK > Export Build Info**). File đó ghi version SDK, version từng SDK bên thứ 3 và version adapter MAX. **Gửi kèm file này khi báo lỗi** — thiếu nó thì gần như không lần ra được nguyên nhân.

Liên hệ: team SDK Funtap.
