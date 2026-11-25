# Changelog — Funtap Global SDK

All notable changes to this package will be documented in this file.  
Format: [Semantic Versioning](https://semver.org/)

---
## [4.1.4] - 2026-10-27

**Rollback: code runtime trả về đúng 4.1.1-beta.1**, chỉ cộng thêm fix build iOS. Số liệu init / funnel của 4.1.1-beta.1 đang tốt nên dùng lại nguyên bản đó.

### Removed (so với 4.1.2)

- **IAP về như 4.1.1-beta.1**: bỏ giao-đồ-trước-confirm-sau và giữ đơn chưa ai nhận (beta.2), bỏ `FGSDK.Instance.Purchase` / `FGPurchaseStatus` / `SetPurchaseHandler` (beta.3). ⚠️ Game đã gọi các API này sẽ lỗi compile. Đơn về ngoài lượt `BuyProduct` (out app ngay sau khi trả tiền, nạp chậm) lại có thể không được cộng đồ.
- **Funnel**: bỏ `setUserId` native trước `sdk_init_start` (beta.4) — Total users của `sdk_init_start` lại cao hơn các bước sau ở lần mở app đầu; đọc funnel bằng Event count.
- **Banner**: bỏ `FGBannerRequest` (4.1.2) — `ShowBanner` / `HideBanner` gọi lúc ads chưa init xong lại bị bỏ qua.

### Fixed

- **Build iOS lỗi compile `CS0246: The type or namespace name 'FGPlatformConfig' could not be found`** (`Public/Editor/FGIOSPostProcessBuild.cs`) — có từ 4.0.0-beta, mọi bản 4.x trước đây đều không build được iOS. Post-process iOS nay đọc config theo schema mới:

  | Info.plist | Trước (schema cũ) | Nay |
  |---|---|---|
  | `NSUserTrackingUsageDescription` | `ios.privacy.trackingUsageDescription` | `privacy.trackingUsageDescription` |
  | URL scheme / query scheme `gl<appKey>` | `ios.appKey` | `app.appKey` |
  | `FacebookAppID` / `FacebookClientToken` / `FacebookDisplayName` | `ios.facebook.app_id` / `clientToken` / `appName` | `facebook.appId` / `clientToken` / `appName` |

---
## [4.1.2] - 2026-10-15

### Fixed

- **Banner: game gọi `ShowBanner` lúc ads chưa init xong thì banner không tự lên nữa.** Ads chỉ init sau consent (form UMP, popup ATT), nên màn đầu game gọi `ShowBanner` rất hay rơi vào khoảng này. Orchestrator bỏ lệnh đó (`CanProcessRequest` trả `false` khi đang init), còn trước khi ads dựng xong thì `FGEvent.Ads.ShowBanner` chưa được gán nên lệnh không đi tới đâu. Banner load xong không biết game từng muốn hiện, phải đợi game gọi `ShowBanner` lần nữa.
- **`HideBanner` gọi lúc ads chưa init xong cũng bị bỏ** — remote bật `IsBannerAutoShow` thì banner vẫn tự hiện ở màn game đã bảo ẩn.

### Changed

- Game gọi `ShowBanner` / `HideBanner` lúc nào cũng được — kể cả trước khi SDK ready hay khi banner chưa load xong. SDK nhớ **lần gọi cuối** (`FGBannerRequest`) và tự áp dụng khi banner có hàng. Lần gọi cuối của game luôn thắng `IsBannerAutoShow` (remote config): auto-show chỉ có tác dụng khi game **chưa** gọi `ShowBanner` / `HideBanner` lần nào trong phiên — đã `HideBanner` thì phải `ShowBanner` lại mới hiện.
- Thêm `FGBannerRequest` / `FGBannerIntent` (`FunGlobalSDK.Public.Common`): trạng thái Show/Hide mới nhất của game, `FGSDK.ShowBanner` / `HideBanner` ghi vào ngay lúc gọi. Game không cần dùng trực tiếp.

---
## [4.1.1] - 2026-10-13

Bản stable, nội dung = 4.1.1-beta.1 → 4.1.1-beta.4. Build từ commit `4944aa7`, chỉ đổi `package.json`: `FGEvent.SdkVersion` trong bản này vẫn ghi `4.1.1-beta.4`, nên event từ game dùng 4.1.1 mang `sdk_version = 4.1.1-beta.4`.

---
## [4.1.1-beta.4] - 2026-10-12

### Fixed

- **Funnel init: Total users của `sdk_init_start` cao hơn các bước sau ~16% dù không ai rơi.** Android log `sdk_init_start` qua Firebase native ngay trong `Awake`, trước khi `FirebaseAnalytics.SetUserId` chạy (chỉ chạy sau `CheckAndFixDependencies`). Ở lần mở app đầu tiên, `sdk_init_start` không mang `user_id` còn các bước sau thì có, nên GA4 tính một máy thành hai user. Nay `user_id` được set native ngay trước khi log `sdk_init_start`. Event count không đổi — số liệu cũ đọc theo Event count vẫn đúng.

---
## [4.1.1-beta.3] - 2026-10-09

### Added

- **`FGSDK.Instance.Purchase(productId, location, playMode, level, Action<FGPurchaseStatus, string> result)`** — mua gói, kết quả trả về dạng enum `FGPurchaseStatus` (game tự map sang câu chữ đã localize; `string` chỉ là chi tiết tiếng Anh để log):

  | `FGPurchaseStatus` | Nghĩa |
  |---|---|
  | `Success` | Đã trả tiền — cộng đồ |
  | `Pending` | Chờ thanh toán (thẻ / tiền mặt xử lý chậm, Ask to Buy, hoặc đơn trước của gói này còn đang chờ). **Callback được gọi lại** với `Success` khi tiền về trong cùng phiên |
  | `Cancelled` | User huỷ |
  | `PaymentDeclined` | Thanh toán bị từ chối |
  | `AlreadyOwned` | Gói non-consumable đã mua |
  | `ProductNotFound` | Product id không có trên store / chưa khai |
  | `StoreUnavailable` | Store không kết nối được |
  | `NotInitialized` | IAP chưa init xong / không có module IAP |
  | `Failed` | Lỗi khác |

  Khác `BuyProduct` đúng một điểm: đơn chờ thanh toán thì `Purchase` báo `Pending`, còn `BuyProduct` im lặng chờ. Cả hai đều **giữ callback**, tiền về trong phiên thì cùng callback đó nhận `Success` / `true`. Tiền về sau khi app đã tắt thì đơn đi qua `SetPurchaseHandler`.

### Changed

- **`BuyProduct(..., Action<bool, string>)` trả lại hành vi như bản 4.1.0 khi đơn chờ thanh toán** (thẻ / tiền mặt xử lý chậm, Ask to Buy): không gọi `callback(false, PurchaseDeferredMessage)` nữa mà giữ callback, tiền về trong phiên thì nhận `callback(true)`. Trước đó game đang dùng `BuyProduct` sẽ báo "mua thất bại", rồi tiền về cũng không cộng đồ vì game chưa gọi `SetPurchaseHandler`. Game cũ không phải sửa code. Đơn trước của gói còn đang chờ (`ExistingPurchasePending`) vẫn trả `false` như cũ.

---
## [4.1.1-beta.2] - 2026-10-07

Port bản sửa IAP của 3.4.0 sang nhánh 4.x.

### Fixed

- **IAP: user trả tiền mà không nhận được gói.** Đơn về ngoài lượt `BuyProduct` — app bị tắt ngay sau khi thanh toán, thẻ / tiền mặt thanh toán chậm, đơn còn treo từ lần mở trước — trước đây SDK confirm với store rồi báo qua callback của lượt mua hiện tại, mà lúc đó không có lượt mua nào ⇒ game không biết để cộng đồ, store cũng không trả lại đơn.
  - Giao đồ trước, confirm sau. Đơn chưa có ai nhận thì SDK **giữ lại, chưa confirm** (store trả lại mỗi lần mở app) cho tới khi game nhận.
  - Mã giao dịch đã giao lưu ở PlayerPrefs `fg_iap_granted` (50 mã gần nhất) — store trả lại đơn đã giao thì chỉ confirm, không giao lần hai.
  - Bỏ lượt quét `PendingOrders` trong `OnPurchasesFetched`: Unity IAP 5 đã tự đẩy đơn treo vào `OnPurchasePending`, quét thêm là xử lý một đơn hai lần (`iap_sdk` bắn 2 lần).
  - Callback giữ theo từng product — đơn cũ về giữa lúc user đang mua gói khác không còn báo nhầm gói.
- **IAP: đơn chờ thanh toán (deferred)** — trả tiền mặt, thẻ xử lý chậm, Ask to Buy — giờ trả callback `false` với message `FGIAPManager.PurchaseDeferredMessage` thay vì treo. Tiền về thì đơn đi đường giao đồ ở trên.
- `ProductIsPurchased` / `GetProductPurchaseCount` thấy ngay đơn vừa confirm trong phiên, không phải chờ mở lại app.
- Restore không còn chạy lại luồng mua cho đơn đã confirm và đơn chưa thanh toán (bắn `iap_sdk` sai) — chỉ tải lại danh sách đơn.
- `iap_sdk.transaction_id` = mã đơn của chính đơn đó (Google: `GPA...`, khớp `af_order_id` của AppsFlyer) thay vì `transactionID` mới nhất của product.
- `FGSDK.BuyProduct` khi không có module IAP gọi callback `false` thay vì im lặng.
- `tools/publish-upm.bat`: version có major thấp hơn `latest` thì publish với dist-tag `latest-<major>` thay vì đè `latest`.

### Added

- **`FGSDK.Instance.SetPurchaseHandler(Func<string, string, bool> handler)`** — nhận đơn về ngoài lượt `BuyProduct`. Game gọi một lần lúc khởi động, sau khi load save:

  ```csharp
  FGSDK.Instance.SetPurchaseHandler((productId, orderId) =>
  {
      GrantPack(productId);   // cộng đồ như khi BuyProduct thành công
      return true;            // true = đã giao ⇒ SDK confirm với store
  });
  ```

  Đơn về trước khi game gọi hàm này được giữ lại và giao ngay khi gọi. Trả `false` hoặc ném exception ⇒ SDK không confirm, store trả lại đơn ở lần mở sau. Không gọi hàm này thì đơn chỉ được giao khi user bấm mua lại đúng gói đó (giao luôn, không trừ tiền lần nữa).

---
## [4.1.1-beta.1] - 2026-10-06

### Added

- **Funnel init SDK** — mỗi lần mở app SDK tự log 8 event Firebase theo đúng thứ tự, đủ để vẽ đường đi xuống từ 100% (`sdk_init_start`) tới lúc init xong (`sdk_init_done`):

  | Event | Log khi | Param riêng |
  |---|---|---|
  | `sdk_init_start` | SDK bắt đầu chạy | `sdk_version` |
  | `sdk_init_firebase` | Firebase init xong | — |
  | `sdk_init_consent` | UMP có kết quả | `result`: `not_required` \| `obtained` \| `form_done` \| `error` \| `timeout` \| `skip` |
  | `sdk_init_att` | iOS: user trả lời ATT. Android: ngay sau consent | `att_status`, `prompt_shown` |
  | `sdk_init_ads` | Mạng ads đầu tiên sẵn sàng, hoặc hết 10s | `result`: `success` \| `timeout` \| `fail` \| `disabled`; `ad_network`: `max` \| `admob` \| `native` \| `none` |
  | `sdk_init_remote_config` | Fetch + activate xong, lỗi, hoặc hết 10s | `result`: `success` \| `fail` \| `timeout` \| `skip` |
  | `sdk_init_appsflyer` | Có conversion data, lỗi, hoặc hết 10s | `result`: `success` \| `fail` \| `timeout` \| `skip`; `af_status` |
  | `sdk_init_done` | SDK ready và 7 event trên đã log | `issues` |

  Param chung: `launch_index`, `net_type`; từ `sdk_init_firebase` trở đi có `elapsed_ms`; 6 bước giữa có `step_ms`.
  - Một bước chỉ log sau khi bước ngay trước đã log. SDK nào xong sớm hơn lượt của mình thì giữ kết quả lại, `step_ms` vẫn là thời gian thật của nó. User thoát giữa chừng rơi vào bước đầu tiên chưa xong.
  - Gửi thẳng vào Firebase, không qua hàng đợi tracking chung. Android: `sdk_init_start` gửi qua Firebase native ngay lúc mở app, không chờ Firebase phía C#.
  - Số lần mở app lưu ở PlayerPrefs `fg_launch_index`.

### Changed

- **Firebase init ngay khi app mở, trước consent** — trước đây chờ consent xong. Remote config fetch từ lúc đó. Consent mode của Firebase và các provider tracking khác vẫn chờ consent như cũ.
- **Consent: timeout 5s chỉ áp cho phần gọi mạng** (UMP update, tải form). Lúc form đang hiện SDK chờ user — trước đây quá 5s là ads/tracking init với `isConsent = true` trong khi form vẫn còn trên màn hình.
- **iOS chờ user trả lời ATT** rồi mới init ads/tracking. `isATTAuthorized` đúng theo lựa chọn của user — trước đây luôn `true`, nên Facebook `SetAdvertiserTrackingEnabled` và consent quảng cáo của Firebase luôn bật.
- **Lưới an toàn 20s của `OnSDKReady` tính từ lúc consent xong** — thời gian user đọc form consent và trả lời ATT không còn bị tính vào.

---
## [4.1.0] - 2026-09-24

### Added

- **Native full màn: 2 layout mới** — cần `com.funtap.global.sdk.unity.nativeadvance` **0.0.19** (AAR `0.11.0-dev`).
  - **`fg_fs_2`** (Native_Full_2): CTA dạng pill ở dải trên cạnh nút X, không có số đếm. Field mới **`closeOnClick`** trên entry `native.fullscreen[]`: bấm ad là native tự đóng — SDK nhận `AdClicked` rồi `AdClosed`, `onClosed` của game chạy như thường.
  - **`fg_fs_double`** (Native_Full_Double): chuỗi 2 ad full màn trong **một** lượt `ShowNativeInter`. Field mới:

    | Field | Nghĩa |
    |---|---|
    | `nextIds` | ad unit của các ad sau ad đầu (`id`). SDK tách mỗi id thành một placement nội bộ `<group>#1`, `#2`… |
    | `autoNextSeconds` | `> 0` = tự sang ad kế sau chừng ấy giây. `0` = tắt |
    | `dimCloseButton` | `true` = nút →/X hiện **mờ** trong `closeDelaySeconds` thay vì ẩn. **Bắt buộc** với `fg_fs_double` |

    Chỉ load được một số ad trong chuỗi thì **show những ad đang có** (1 ad thì nút là X ngay), ad thiếu tiếp tục load cho lượt sau. Không ad nào sẵn sàng thì như cũ: `ad_display` fail `not_ready` + `onClosed` ngay.
    Pause game, chặn AppOpen và `onClosed` gắn với **cả chuỗi**: nhả khi ad **cuối** đóng, không phải khi ad đầu nhường chỗ cho ad sau. Mỗi ad tự bắn `ad_request`/`ad_display`/`ad_impression`/`ad_completed` với `unit_id` của chính nó và **cùng** `location`.
  - `IsNativeAdReady(group)` của entry có chuỗi = **ít nhất một** ad trong chuỗi sẵn sàng.

### Changed

- **Tên layout native theo tên product**: `fg_fs_universal_01` → `fg_fs`, `fg_mrec_02` → `fg_mrec`. Tên cũ **vẫn chạy** (AAR `0.11.0-dev` giữ alias) — config đang chạy không phải sửa. ⚠️ Đổi config sang tên **mới** thì chỉ làm **sau** khi game đã nâng `nativeadvance` lên `0.0.19`: AAR cũ không biết tên mới, trả `-2` và mất ad ở vị trí đó.
- Watchdog pause của native tính từ lúc **pause**, không từ lúc slot đó show — chuỗi bắt đầu từ ad sau (ad đầu chưa load) thì slot đầu chuỗi giữ pause mà chưa từng show.
- Demo: `native_test_fs` → `fg_fs_double`, `native_test_fs_2` → `fg_fs_2`, `native_test_mrec` → `fg_mrec`; pin `nativeadvance` `0.0.16` → `0.0.19`.

---
## [4.0.2] - 2026-09-23

> Bản trên registry build từ commit `a4d9889`, chỉ đổi `package.json`: `FGEvent.SdkVersion` trong bản này vẫn ghi `4.1.0`, nên event từ game dùng 4.0.2 mang `sdk_version = 4.1.0`.

### Added

- **Một `user_id` chung cho Firebase + AppsFlyer + MAX** — trước đây ba hệ chỉ nối được với nhau qua `advertising_id` (GAID/IDFA), mà cái đó bị ATT/LAT chặn, và mất hẳn khi người dùng reset ad id. Nay SDK tự sinh UUID v4 chữ thường ở lần mở app đầu tiên và set cùng một giá trị vào cả ba.

  | Nơi | API | Mốc gọi |
  |---|---|---|
  | AppsFlyer | `setCustomerUserId` | **trước** `startSDK()` |
  | Firebase | `SetUserId` + user property `fg_user_id` | sau `CheckAndFixDependencies` |
  | MAX | `MaxSdk.SetUserId` | **trước** `InitializeSdk()` |

  Tuổi thọ khác nhau theo nền tảng, **có chủ đích**: Android gỡ app là mất id (file nằm trong `getNoBackupFilesDir()` — Android tự loại thư mục này khỏi auto-backup, nên không cần sửa manifest và khôi phục máy mới cũng không kéo id cũ sang); iOS sống qua gỡ/cài lại (Keychain, non-synchronizable + `ThisDeviceOnly` để không tràn sang thiết bị khác qua iCloud).

  User property `fg_user_id` **không** đặt tên `user_id` — Firebase giữ riêng tên đó, set vào là bị từ chối im lặng.

- **`Plugins/iOS/FGKeychain.mm`** — artifact native đầu tiên của package. Viết bằng CoreFoundation thuần, không dùng object Objective-C, nên compile được cả khi bật lẫn tắt ARC. `Security.framework` đã được `FGIOSPostProcessBuild` link sẵn từ trước.

### Changed

- **Giá trị `Customer User ID` gửi cho AppsFlyer đổi từ `SystemInfo.deviceUniqueIdentifier` sang `user_id` mới** — áp dụng cho **mọi** user, cả cũ lẫn mới, kể từ bản này. Kèm theo, giá trị cũ vẫn được gửi làm user property `legacy_device_id` để bên báo cáo bắc cầu qua mốc chuyển đổi.

  Cân nhắc phương án "user cũ giữ id cũ" nhưng bỏ: tại lần chạy đầu sau khi nâng SDK, máy của user cũ và máy vừa cài mới **không phân biệt được** — cả hai đều chưa có id nào do bản mới ghi. Ngoài ra giá trị cũ trên iOS dựa vào IDFV nên vốn đã không ổn định, giữ lại là giữ nguyên đúng điểm yếu mà tính năng này sinh ra để xoá.

### Fixed

- **`setCustomerUserId` gọi SAU `startSDK()`** — nên dòng install trong AF raw data **không** mang Customer User ID, chỉ các in-app event về sau mới có. Lỗi có sẵn từ lâu, độc lập với phần trên.

### Notes

- `first_open` sẽ **không** có `user_id`: Firebase tự bắn event đó ngay lúc init, mà `SetUserId` chỉ gọi được sau đó, và GA4 **không hồi tố**. Funnel nào chạm `first_open` vẫn phải join bằng `user_pseudo_id`.
- Đối chiếu doanh thu GA4 ↔ MAX phải lọc `ad_platform = 'applovin_max_sdk'`. Event `ad_impression` còn do AdMob backfill và native bắn với `ad_platform = 'admob_sdk'`; cộng hết rồi so với MAX là luôn lệch.
- Mục **User-Level Ad Revenue** phải được bật ở tài khoản AppLovin thì `MaxSdk.SetUserId` mới có báo cáo để đối chiếu.

---

## [4.0.1] - 2026-09-15

### Fixed

- **Cài SDK vào project chưa có Google Mobile Ads là project không compile được** — `ADMOB_SDK_ENABLE` được bật **chỉ dựa vào `providers` trong `fg_ads_config.json`**, không hỏi xem plugin có trong project hay chưa. Khai `"AdMob"` hoặc `"Native"` là symbol bật, `FGAdmobAdsProvider.cs` mở khoá và compile thật, rồi trượt 13 lỗi `CS0246` vì không có `GoogleMobileAds.Api`.

  Tệ hơn: đó là lỗi compile, mà cửa sổ cài SDK của FGSDK lại là editor script — không compile được thì không mở được cửa sổ để cài AdMob. Kẹt vòng tròn.

  Đây là symbol duy nhất đi theo config. Mọi symbol khác (`GOOGLE_MOBILE_ADS_ENABLE`, `APPSFLYER_SDK_ENABLE`…) đều do `FGSDKDefineSymbolSync` bật theo **phát hiện file/type thật**. Nay `ADMOB_SDK_ENABLE` cần **cả hai**: config khai AdMob/Native **và** plugin có thật.

  Chưa cài thì log `LogWarning` chỉ rõ phải làm gì, thay vì đổ 13 dòng `CS0246`. Việc phát hiện hỏi **hai** nguồn (`FGSDKDependencyDetector` theo catalog + probe type trực tiếp) và chỉ kết luận "chưa cài" khi cả hai cùng im — kết luận nhầm sẽ làm `FGAdmobAdsProvider` compile rỗng và ads AdMob chết không một dòng log, tệ hơn hẳn lỗi compile.

- **`FGEvent.SdkVersion` lệch `package.json`** — kẹt ở `4.0.0-beta.17` trong khi package đã là `4.0.0`, nên mọi event tracking báo sai version. `FGVersionSync` tự sửa lúc domain reload nhưng chỉ khi mở Unity; nay đặt thẳng cho khớp.

---

## [4.0.0-beta.17] - 2026-09-11

### Removed

- **`FGDebugReporter`** — service debug bên server đã tắt, nhánh 3.x đã xoá từ `372a5da` (3.2.14) nhưng 4.x còn sót. Nó chạy ở `RuntimeInitializeOnLoadMethod(BeforeSceneLoad)` cho **mọi user production**, chỉ chặn bằng `#if UNITY_EDITOR`, và mỗi lần gọi `Task.Run` → `AndroidJNI.AttachCurrentThread()` → `getAdvertisingIdInfo()` → `DetachCurrentThread()`. Đây là nghi phạm chính trong đợt điều tra rate `init_sdk` tụt, và giờ nó gửi về một endpoint không còn tồn tại.

  Xoá kèm: `FGEvent.Debugger.SendDebugger`, `FGConstValue.Event`, `FGConstValue.Status` — cả ba chỉ có `FGDebugReporter` dùng. 10 lời gọi `SendDebugEvent` ở `FGRemoteConfigFirebase`, `FGAppsFlyerTrackingService`, `FGFacebookTrackingService`, `FGFirebaseTrackingService` bỏ hết. Không có event analytics nào mất — kênh này là debug nội bộ, không phải Firebase/AppsFlyer.

---

## [4.0.0-beta.16] - 2026-09-10

### Added

- **`FGSDK.Instance.IsFromUACampaign()`** — người chơi có đến từ campaign UA hay không. Logic show ads do game tự quyết, SDK chỉ trả lời câu hỏi này.

  | API | Trả về |
  |---|---|
  | `IsFromUACampaign()` | `true` khi **chắc chắn** non-organic |
  | `GetUserSource()` | `Unknown` / `Organic` / `Campaign` |
  | `GetMediaSource()` / `GetCampaignName()` | để game lọc kỹ hơn (chỉ tính traffic mua, bỏ cross-promo…) |
  | `FGPublicEvent.Attribution.OnUserSourceResolved` | bắn khi AppsFlyer trả kết quả |

  Dữ liệu vốn đã chảy qua `onConversionDataSuccess` từ trước, nhưng `af_status` **không được đọc**, `ConversionData` là `private static` nên game không lấy được, và không có gì lưu lại ⇒ từ lần mở app thứ hai là mất trắng. Nay đọc `af_status` và lưu vào `PlayerPrefs`.

  **Phải xử lý `Unknown`.** Lần cài đầu tiên, AppsFlyer trả kết quả vài giây **sau** khi SDK init xong — gọi sớm sẽ ra `Unknown` chứ không phải `Organic`. Coi `Unknown` là `false` nghĩa là mọi user UA đều bị tính nhầm ở phiên đầu, đúng phiên quan trọng nhất. Hoặc chờ `OnUserSourceResolved`, hoặc chọn hành vi mặc định có chủ đích cho `Unknown`.

  Quy tắc ghi: chỉ chốt ở `is_first_launch = true` (mốc duy nhất `af_status` đáng tin). Lần mở sau chỉ ghi khi chưa có gì và kết quả là non-organic — AppsFlyer có thể trả nhầm `Organic` ở các lần mở sau, nên không cho phép hạ cấp theo chiều đó.

---

## [4.0.0-beta.15] - 2026-09-10

### Fixed

- **Một lỗi UMP làm mất toàn bộ ads + analytics + remote config của cả phiên, im lặng** — callback của `ConsentInformation.Update` không về Unity main thread (`AndroidJavaProxy`), nên `Time.timeScale` trong đó ném `UnityException`. Khối `catch` bắt được rồi gọi lại đúng dòng vừa ném ⇒ ném tiếp, không ai bắt, `onResult` không bao giờ chạy. Hệ quả: `await` treo → Firebase/AppsFlyer không init → ads không init → `OnSDKReady | success=False | reason=mediation_fail,analytic_fail`. Không crash, không ANR, chỉ thấy qua rate `init_sdk`.

  Gốc là GMA plugin: từ 10.7.0 Google bỏ `RaiseAdEventsOnUnityMainThread`, giao việc marshal lại cho publisher. Game còn ở GMA cũ chưa dính, game đã nâng thì dính. Nay SDK tự marshal cả hai callback UMP qua `FGMainThreadDispatcher`, và thân callback gom về một đường ra duy nhất (trả `timeScale` trước, gọi `onResult` đúng một lần, `catch` không còn lệnh có thể ném).

  Fail-open 5s sẵn có ở `RequestConsent` đã che phần lớn thiệt hại trên 4.x — init vẫn xong, nhưng trả giá 5s chậm và 5s game đứng hình mỗi phiên dính lỗi. Nay không còn phải dùng tới nó cho ca này.

---

## [4.0.0-beta.13] - 2026-09-08

### Fixed

- **`ad_impression` của `native_inline` / `native_fullscreen` không có `value`** — hai định dạng native bắn `ad_impression` ngay trong `onAdImpression`, còn doanh thu thì tới ở `onAdRevenue` sau đó, nên event chỉ mang `ad_format`/`location`/`ad_network` mà **không** có `value` + `currency`. Firebase dựng biểu đồ doanh thu ads từ chính `value` của `ad_impression` ⇒ native đóng góp **0đ** trong khi inter/reward/banner vẫn đủ. `ad_revenue_sdk` thì luôn đúng, nên lỗi chỉ lộ ra khi so hai event với nhau.

  Nay `ad_impression` gửi ở **mốc muộn hơn trong hai callback**: `onAdImpression` cho mốc đếm (đúng mốc AdMob tính tiền), `onAdRevenue` cho `value`. Bên nào tới sau thì bên đó gửi, vì AdMob **không** đảm bảo thứ tự hai callback này — chốt cứng một chỗ là mất event ở nửa số trường hợp. Provider MAX/AdMob gửi thẳng từ callback revenue được vì ở đó revenue và impression là **cùng một** callback; native tách làm hai.

  Param mới của `ad_impression` native: `value`, `currency`, `precision_type`. `ad_network` giờ là **adapter thật sự fill** (lấy từ `mediationAdapterName`) thay vì `"google_admob"` chung chung, khớp với `ad_revenue_sdk`. Chống đếm dư khi Hide→Show vẫn giữ nguyên.

  Kèm cảnh báo lúc ad đóng nếu impression đã tới mà paid event thì không: trường hợp đó `ad_impression` bị bỏ, và im lặng ở đó là native tụt impression mà không ai biết vì sao.

---
## [4.0.0-beta.12] - 2026-09-07

### Added

- **Tracking — mirror bộ event dựng sẵn của AppLovin** — SDK tự dịch các event tracking đã có sang bộ event AppLovin nhận (`MaxSdk.TrackEvent`), game **không phải gọi thêm gì** ngoài đúng một hàm mới. Xem được ở Mediation Debugger → View Events.

  | AppLovin | Suy ra từ | Điều kiện | Param |
  |---|---|---|---|
  | `level_start` | `level_start` | — | `value` = `level` |
  | `level_complete` | `level_end` | `success == "true"` | `value` = `level` |
  | `virtual_resource_transaction` | `resource_source` / `resource_sink` | — | `value` = **+**/**−**`amount`, `resource_type` = `name` |
  | `use_prop` | `resource_sink` | `item_type == "booster"` | — |
  | `tutorial_complete` | `tut_action` | `name == "success"` | — |
  | `ad_view` | `ad_revenue_sdk` | — | — |
  | `rewarded_ad_opportunity` | `ad_revenue_sdk` | `ad_format == "reward"` | — |
  | `ad_click` | `ad_click` + 5 event click công khai | — | — |
  | `app_open` | `ApplovinInitComplete` | một lần / phiên | — |
  | `game_shop_enter` | **`FGSDK.LogShopEnter()`** | dev gọi | — |

  `FGAppLovinEventService` **không** phải `IFGTrackingService`, và đó là chủ ý: AppLovin chỉ nhận một danh sách event đóng nên nó không phải nơi đổ event tuỳ ý, mà đăng ký làm provider thì nó lọt vào bộ đếm ready + `SetConsent` + `SetUserProperties` — ba thứ nó không giữ (MAX tự lo consent qua UMP), và một provider không bao giờ báo ready sẽ kéo cả `FGInitState.Analystic` chờ hết 10s timeout. Nó cắm thẳng ở `FGTrackingOrchestrator.LogEvent`, **sau** router và không đi qua router: nhờ vậy nó thấy MỌI event bất kể danh sách `Providers` — cần đúng như thế, vì `ad_revenue_sdk` chỉ được gửi cho Firebase nhưng AppLovin vẫn phải nhìn thấy để suy ra `ad_view`.

- **`FGSDK.LogShopEnter()`** — event AppLovin duy nhất SDK **không** suy ra được: không event FGSDK nào mang nghĩa "người chơi mở shop". Chỉ đi AppLovin, **không** sinh thêm event Firebase — thêm event lạ vào báo cáo mà bên data không khai báo trước là gây nhiễu nhiều hơn giúp.

### Fixed

- **`ad_click` trước đây chỉ có native mới bắn** — MAX và AdMob khi user click chỉ bắn `FGPublicEvent.*.OnAd*ClickedEvent` cho game, **không** vào đường tracking, nên event `ad_click` thực tế chỉ đại diện cho native. Mirror nghe **cả 5 event click công khai** thay vì chỉ event `ad_click`, không thì AppLovin mất gần hết click thật. Không đụng vào provider ⇒ dữ liệu Firebase giữ nguyên, không thêm event nào.

- **Không build được: `CS0234` ở `FGSDK.cs` và `CS0103` ở `FGAdsOrchestrator.cs`** — hai lỗi assembly, sửa trong cùng bản này.

  `FGSDK.LogShopEnter()` gọi thẳng `FGAppLovinEventService.ShopEnter()`, nhưng `FGSDK` nằm ở assembly `com.funtap.global.sdk` còn service ở `com.funtap.global.sdk.analytic` — chiều tham chiếu asmdef là **analytic → sdk**, không có chiều ngược, thêm vào là circular. Nay đi qua `FGEvent.Tracking.LogShopEnter` (delegate mới, service tự gán trong `Start()` và xoá trong `Stop()`), đúng pattern event bus của SDK. Kèm theo: asmdef `...analytic` thêm tham chiếu `MaxSdk.Scripts` để thấy `MaxSdk.TrackEvent` (assembly `...ads` đã có sẵn từ trước).

  `FGAdsOrchestrator.BannerWanted()` gọi `FGSDK.Instance` nhưng file thiếu `using FunGlobalSDK.Public;` — chỉ import `FunGlobalSDK.Public.Common`, hai namespace khác nhau. Lỗi có sẵn từ trước bản này, không phải do phần AppLovin; hai file còn lại trong `Ads/` có dùng `FGSDK.` đều đã import đúng.

### Notes

- `resource_type` chuẩn hoá về hoa và **rơi về `OTHER`** khi `name` không nằm trong 10 giá trị AppLovin công bố (`COINS, GEMS, ENERGY, HEARTS, XP, TOKENS, KEYS, MATERIALS, TICKETS, OTHER`). Gửi thẳng chuỗi tự do thì AppLovin **bỏ nguyên param** — mất luôn phân loại; rơi về `OTHER` thì vẫn còn giao dịch, chỉ mất nhãn.
- Số được ép chuỗi theo `InvariantCulture`: máy đặt locale VN sẽ ra `4,5` thay vì `4.5` và AppLovin không parse được.
- `app_open` đợi `ApplovinInitComplete` chứ không bắn lúc tracking ready — tracking ready **sớm hơn** ads ready, bắn sớm là `MaxSdk` chưa lên và `TrackEvent` bị nuốt im lặng. Có cờ chống bắn lại, và xử lý cả trường hợp MAX đã init xong trước khi service khởi động.

---
## [4.0.0-beta.8] - 2026-08-25

### Added

- **Ads (MAX) — interstitial / rewarded chạy waterfall theo tầng giá sàn** — Hai format này nhận được nhiều ad unit xếp theo tầng thay vì một unit duy nhất. Khai trong `fg_ads_config.json` ở `max.interstitialFloors` / `max.rewardedFloors` — mảng có thứ tự, **thứ tự trong mảng chính là thứ tự load**, mỗi entry gồm `floor` (tên tầng) + `android` + `ios`.

  ```json
  "max": {
    "interstitialFloors": [
      { "floor": "high",   "android": "xxx_high",   "ios": "yyy_high" },
      { "floor": "medium", "android": "xxx_medium", "ios": "yyy_medium" },
      { "floor": "low",    "android": "xxx_low",    "ios": "yyy_low" }
    ]
  }
  ```

  Luật chạy: nạp từ tầng cao xuống thấp, **thành công ở tầng nào thì dừng ở tầng đó**. Fail thì xuống tầng dưới **ngay lập tức, không chờ** — cả waterfall phải xong trong một nhịp. Chỉ khi rơi hết tầng mới bắt đầu đếm giờ backoff (`BaseRetryDelay * 2^n` như cũ), và nhịp retry đó **quay lại từ tầng cao nhất**. Show thì lấy tầng cao nhất đang có hàng — nạp được medium thì show medium. Ad đóng xong, cơ chế tự nạp lại cũng **bắt đầu lại từ tầng đầu**.

  `LoadInterstitial()` / `LoadRewarded()` là **điểm vào duy nhất** của waterfall và luôn đặt lại con trỏ tầng về 0 — auto-load lúc init, nạp lại sau khi ad đóng, và retry sau khi rơi hết tầng dùng chung đúng một đường, nên không có nhánh nào lệch đi được. Tầng thiếu id ở nền tảng hiện tại bị bỏ qua ngay tại chỗ, không gửi request rỗng rồi chờ MAX trả lỗi.

  **Không khai tầng = không đổi gì.** `max.interstitial` / `max.rewarded` phẳng vẫn chạy y như cũ; bên trong nó được chuẩn hoá thành một danh sách một tầng tên `"all"` để provider chỉ có một đường chạy. Config cũ không phải sửa. Ngược lại, **khi đã khai tầng thì unit phẳng bị bỏ qua hoàn toàn** — hai nguồn id cho cùng một format là cách chắc chắn nhất để một hôm nào đó chạy nhầm id mà không ai biết.

  Chạm: `FGMaxFloorUnit` + `FGMaxUnits.interstitialFloors`/`rewardedFloors` + `FGAdsRuntimeConfig.MaxFloorsOf` (config), `FGMaxFloor` + `FGMaxAdUnit.Floors` + `FGMaxAdUnits.FloorOf` (ads), `FGAdsController.MaxUnit`, `FGMaxAdsProvider`. **Không đụng `IFGAdsProvider`, `FGAdsOrchestrator` hay AdMob** — MAX vốn đã bỏ qua `adUnitId` orchestrator đưa xuống (xem khối explicit interface ở cuối `FGMaxAdsProvider`), nên tầng giá sàn nằm gọn trong provider.

- **Ads (MAX) — param `floor` cho mọi event tracking** — `ad_request`, `ad_display`, `ad_completed`, `ad_impression`, `ad_revenue_sdk` phát ra từ MAX đều mang thêm `floor`, lấy từ tên tầng của ad unit trong event. Format không chia tầng — banner, appOpen, mrec, và cả inter/rewarded khi chưa khai tầng — ghi `"all"`, nên param này **luôn có giá trị, không bao giờ rỗng** và báo cáo lọc được theo tầng mà không phải map ngược từ ad unit id.

  Tên tầng được phân giải từ `adUnitId` của chính event chứ không từ biến trạng thái, nên nó đúng kể cả khi event tới trễ sau lúc waterfall đã chuyển tầng. Hằng số: `FGConstValue.Floor`, giá trị mặc định `FGMaxFloors.All`.

### Changed

- **Config validator — luật cho tầng giá sàn** — Trùng tên tầng trong cùng một format là **[Blocking]**: hai tầng cùng tên thì param `floor` gộp chúng làm một và báo cáo doanh thu theo tầng — thứ duy nhất khiến tính năng này tồn tại — thành vô nghĩa, mà log runtime không hề có gì bất thường. Cảnh báo (không chặn) cho: entry thiếu tên tầng, đặt tên `"all"` khi có nhiều tầng, tầng không có id ở cả hai nền tảng, và format bật nhưng không tầng nào có id. Format đã khai tầng thì **không** còn bị cảnh báo "thiếu ad unit" ở unit phẳng nữa.

- **FGSDK Manager → tab Ads Config** — interstitial / rewarded hiện **từng tầng một hàng** (`interstitial · high`, `interstitial · medium`, …) kèm số thứ tự tầng, tô đỏ tầng trùng tên hoặc thiếu id. Khai tầng thì hàng unit phẳng không được vẽ — lúc chạy nó không được đọc, hiện lên chỉ làm người mở tab sửa nhầm chỗ.

---

## [3.2.5] - 2026-07-02

### Changed

- **Ads (Custom) — MAX-only theo country, tắt AdMob backfill ở nước AdMob bị chặn** — Trong Custom mediation + Max-primary, ở các nước AdMob bị chặn hoàn toàn (vd Nga), **mọi** AdMob backfill (Interstitial/Rewarded/Banner/MRec) đều fill 0% và AppOpen cũng vậy — chỉ tốn request/timeout vô ích. Thêm danh sách `maxOnlyCountries` (JSON **top-level, cross-platform** — không nằm trong per-platform `main_ads_config`, vì chặn theo nước không phụ thuộc iOS/Android; vd `["RU"]`): nước trong list sẽ **tắt sạch AdMob backfill** cho mọi format + route AppOpen thẳng qua **MAX**; nước khác giữ nguyên hành vi cũ (MAX primary + AdMob backfill). Danh sách dựa trên **country code lấy trực tiếp từ MAX SDK** (`MaxSdk.CountryCode`, geo-detect qua IP/carrier, bất biến sau init) — đọc live an toàn, không cần network. Đây cũng là bản thay thế cho cơ chế Remote Config `isAOAMaxEnable` cũ (đã **xóa** vì bug: race đọc remote chưa ready → 0 provider load AOA; đánh giá lại mỗi call → load bên này show bên kia; global không per-country). Thêm `FGMaxAdsProvider.CountryCode`, `FGMainConfig.maxOnlyCountries` (top-level, default rỗng/null = không breaking), `IsMaxOnlyCountry` (điều khiển cả `HasAdmobBackfill` lẫn AppOpen routing), preload AOA race-safe (chờ MAX init xong mới quyết route, không giả định thứ tự init 2 provider). Xóa `UseMaxAoa` + `WaitForRemoteInit`.

- **Editor (FGConfigFetcher) — ẩn Server URL + toggle Test Local** — Bỏ ô nhập Server URL khỏi window (luôn dùng host cố định `fgtool.funtapglobal.com`), tránh nhập sai + tự khỏi vấn đề URL cũ kẹt trong `EditorPrefs`. Thêm checkbox **Test Local**: khi tick, nút Fetch dùng `http://localhost:5173` và bỏ qua cooldown 3 phút để dễ iterate khi dev server chạy local.

### Fixed

- **Editor (FGSetupConfig) — Android/iOS Setting apply config cũ (stale static cache)** — `FGSetupConfig` cache config vào static field `config` với guard `if (config == null)` → chỉ load 1 lần, không bao giờ reload. `FGConfigController.InvalidateCache()` (gọi sau Fetch Config) không đụng tới cache riêng này. Hậu quả: Fetch Config / sửa JSON xong rồi chạy **Android Setting / iOS Setting** vẫn ghi giá trị CŨ (SDK key, AdMob App ID...) vào AppLovin/GoogleMobileAds settings. Đã bỏ static cache, `LoadOrCreate()` đọc thẳng disk mỗi lần → luôn lấy config mới nhất; kèm null-check báo lỗi rõ.

- **Editor (FGSDKPrefabInstantiator) — tạo prefab vào scene không mark dirty** — Menu `FGSDK/Create Sdk Prefab To Scene` (và `GameObject/FGSDK/Sdk Prefab`) instantiate prefab vào scene nhưng không đánh dấu scene dirty → save scene không lưu instance vừa tạo (mất công tạo lại). Nay thêm `Undo.RegisterCreatedObjectUndo` + `EditorSceneManager.MarkSceneDirty`, kèm null-check báo lỗi rõ khi không tìm thấy prefab.

- **Editor (FGConfigFetcher) — sai host base URL** — `DefaultBaseUrl` trỏ tới `https://tool.funtapglobal.com` (domain không tồn tại → DNS NXDOMAIN) khiến Fetch Config báo `HTTP 0: Cannot resolve destination host`. Đã sửa thành `https://fgtool.funtapglobal.com` (đúng host, trùng với `FGDebugReporter`). Lưu ý: nếu URL sai đã bị lưu vào `EditorPrefs` (`FGSDK.ConfigFetch.BaseUrl`), cần sửa tay field Base URL trong window hoặc reset key đó.

---
## [3.2.4] - 2026-06-29

### Added
- **Ads (MRec) — API định vị MRec theo GameObject** — Bổ sung toàn bộ public API MRec (trước đây chưa expose ra `FGSDK`): `ShowMRec`/`UpdateMRecPosition` bám theo **world object + Camera** hoặc **UI object**, theo **AdViewPosition (int)**, hoặc vị trí mặc định; cùng `LoadMRec`, `HideMRec`, `DestroyMRec`, `IsMRecReady`, `GetMRecSize`. Hỗ trợ cả MAX (toạ độ dp, có trừ safe-area) lẫn AdMob (toạ độ dp qua `BannerView.SetPosition`), và route qua Custom provider. Quy đổi toạ độ + density gom trong `FGUtils`.
- **AppsFlyer — Uninstall Measurement (Android)** — Subscribe `FirebaseMessaging.TokenReceived` sau khi AF SDK start, tự động gọi `AppsFlyer.updateServerUninstallToken`. Guard `#if APPSFLYER_SDK_ENABLE && UNITY_ANDROID && FIREBASE_ANALYTIC_ENABLE`.
- **Analytics — `sdk_version`** — Thêm param `sdk_version` vào event `init_sdk`. Giá trị lấy từ `FGConstValue.SdkVersion`.
- **Editor — FGVersionSync** — Tự động sync `FGConstValue.SdkVersion` theo `package.json`: chạy khi save/import package.json (`AssetPostprocessor`) **và** mỗi lần editor load/domain reload (`InitializeOnLoad`) để bắt cả trường hợp đổi version qua git pull / sửa ngoài Unity. Idempotent (chỉ ghi khi lệch). Không cần update tay khi tăng version.
- **Analytics — `init_sdk` tự kèm `sdk_version`** — Param `sdk_version` (trước bị comment) nay luôn được gửi kèm event `init_sdk`, giá trị lấy từ `FGConstValue.SdkVersion` đã auto-sync ở trên → version trong event luôn chuẩn mà không phải sửa tay.
- **Build Info — ROI360** — Thêm dòng `ROI360 (Connector)` vào section AppsFlyer của cả manual export và build export.
- **Build Info — Backfill (AdMob)** — Thêm section liệt kê backfill đang bật cho từng format (Interstitial/Rewarded/Banner/AppOpen/MRec) theo Android & iOS: in `<AdType> | <AdUnitID>` nếu bật, in `tắt` nếu không bật. AppOpen coi là bật khi có AdUnitID (đúng logic routing AOA của Custom). Áp dụng cho cả manual export lẫn build export.

- **Editor — FGConfigFetcher** — Tool fetch toàn bộ config từ web server bằng `GET /api/sdk/bundle` + `X-API-Key`. Tự động ghi:
  - `fg_main_config.json`, `google-services.json`, `GoogleService-Info.plist` → `Assets/Resources/` (chỉ ghi đè khi nội dung thay đổi)
  - Keystore (`.keystore`) + `keystore_info.json` → `<Project>/Config/` (ignored by git)
  - Tự động điền keystore path, alias, password vào Android Player Settings sau mỗi lần fetch
  - `[InitializeOnLoad]` — tự apply keystore mỗi lần mở project nếu `Config/keystore_info.json` tồn tại
  - Cooldown 3 phút giữa các lần fetch, hiển thị đếm ngược `mm:ss`
  - API key lưu trong `EditorPrefs` (per-machine, không commit git)
- **Ads (MAX) — Revenue không bắn sang AppsFlyer ở vùng GDPR** — SDK chưa truyền trạng thái consent vào MAX trước khi init, nên ở các quốc gia yêu cầu quyền (EEA/GDPR) MAX coi như chưa có consent và không chia sẻ impression-level ad revenue cho attribution partner → AppsFlyer không nhận được revenue. Nay `FGMaxAdsProvider` gọi `MaxSdk.SetHasUserConsent(...)` (lấy từ kết quả Google UMP qua `FGConsentManager.HasConsentForAds()`) và `MaxSdk.SetDoNotSell(false)` **trước** `MaxSdk.InitializeSdk()`. Áp dụng cho cả MediationType = Max và Custom.
- **Ads (MAX MRec) — chưa gọi `CreateMRec`** → MRec MAX không thực sự được tạo trước khi `ShowMRec`. Nay `LoadMRec` gọi `MaxSdk.CreateMRec(...)` (1 lần, ẩn ngay) để MRec sẵn sàng.
- **Ads (MRec) — tự phát sinh revenue ngay sau `LoadMRec` dù chưa `Show`** — `CreateMRec` (MAX) / `BannerView` (AdMob) mặc định tự hiển thị + auto-refresh khi load → bị đếm impression/revenue dù game chưa gọi Show. Fix: MAX `LoadMRec` thêm `StopMRecAutoRefresh` (ẩn + dừng refresh), `Show` mới `StartMRecAutoRefresh`, `HideMRec` dừng lại refresh; AdMob `LoadMRec` gọi `_mrecView.Hide()` ngay sau khi tạo. → Không còn revenue trước khi Show.
- **Ads (AdMob AppOpen) — Double event `ad_request` / `ad_display`** — Khi game gọi `ShowAppOpen` trong `OnApplicationPause(false)`, lúc AppOpen ad đóng (Activity riêng) sẽ tự sinh thêm một `OnApplicationPause(false)` → game gọi `ShowAppOpen` lần 2. Vì ad vừa bị tiêu thụ (đang reload) nên `IsAppOpenReady()=false`, code rẽ vào nhánh not-ready **trước** guard `openAppAction` → bắn `ad_request` + `ad_display` (not_ready) giả lên Firebase. Đã chuyển guard `openAppAction != NONE` lên **trước** check `!IsAppOpenReady()` trong `FGAdmobAdsProvider.ShowAppOpen` để bỏ qua sạch các call re-entrant.
- **Editor (FGSDK/Setting) — "iOS Setting" ghi nhầm AdMob/AppLovin ID của Android** — `ConfigApplovin` và `ConfigGoogleMobileAds` trong `FGSetupConfig` đọc `FGConfigController.MainConfig.MainPlatform.main_ads_config` (Editor → luôn = `android`) thay vì `platformConfig` của target đang setup → chạy menu "iOS Setting" vẫn set AdMob iOS App ID = giá trị Android, "id không đổi" theo config iOS. Đã đổi sang `platformConfig.main_ads_config`.
- **Editor (FGSDK Manager) — tab iOS hiển thị nhầm Ad config của Android** — Phần "AppLovin MAX / Ad Units" trong `FGPlatformConfigTab` đọc từ `FGConfigController.MainConfig.MainPlatform` (trong Editor `MainPlatform` luôn = `android`) thay vì `config` của tab đang xem → SDK Key / AdMob App ID / Ad Unit IDs ở tab iOS bị hiển thị y hệt Android. Đã đổi sang đọc `config.main_ads_config` của đúng platform.
- **Firebase — lỗi "Don't call Firebase function before CheckAndFixDependencies"** — Feature Uninstall Measurement (3.2.4) subscribe `FirebaseMessaging.TokenReceived` ngay trong init AppsFlyer; do AppsFlyer & Firebase provider init song song nên có thể đụng FirebaseMessaging **trước khi** Firebase check xong dependency → ném lỗi (race, tùy máy). Fix: (1) `FGFirebaseTrackingService` chỉ gọi `SetConsent` + fire `FirebaseInitComplete` khi `DependencyStatus.Available` (fail thì chỉ fire `OnProviderReady`, không đụng Firebase function nào); (2) `FGAppsFlyerTrackingService` hoãn subscribe `FirebaseMessaging.TokenReceived` đến khi nhận `FirebaseInitComplete`.

---
## [3.2.3] - 2026-06-25

### Fixed

- **Ads (Appopen)** — Block AppOpen after ads`
---
## [3.2.2] - 2026-06-25

### Fixed

- **Ads (Admob)** — Fix AF revenue tracking`.

---
## [3.2.1] - 2026-06-17

### Fixed

- **Ads (MAX)** — `using FunGlobalSDK.Public` bị đặt nhầm bên trong `#if APPLOVIN_MAX_ENABLE` trong `FGMaxAdsProvider.cs`. Khi game project chưa bật symbol này, compiler không tìm thấy `FGSDK` → `CS0103`. Đã chuyển `using` ra ngoài guard.

---
## [3.2.0] - 2026-06-17

### Changed

- **IAP — API overhaul** — Toàn bộ public API chuyển sang `string productId`. Các phương thức dùng `int id` đã bị xóa khỏi `FGEvent.IAP`, `FGIAPManager`, `FGSDK`, và `SDKCustom`.
- **IAP — `BuyProduct` callback** — Signature đơn giản hóa từ `Action<bool, string, IAPReward>` → `Action<bool, string>`. Reward không còn được trả về qua callback mua hàng.
- **IAP — `ActivateRemoveAds`** — Đổi tên từ `ConfirmRemoveAds` sang `ActivateRemoveAds` cho rõ nghĩa hơn.
- **IAP — Config model** — `FGIAPConfig` dùng trực tiếp `List<string>` cho từng loại pack (consumable / nonConsumable / subscription). Class `FGIAPPackItem` và `IAPPackObject` đã bị xóa.
- **IAP — Editor tool** — `FGIAPConfigTab` cập nhật theo config model mới: mỗi pack chỉ cần nhập Product ID.

### Removed

- **IAP — Reward system** — `IAPReward`, `FGEvent.IAP.GetIapReward`, `FGSDK.GetIapReward`, `SDKCustom.GetIapReward` đã bị xóa. Game tự quản lý reward sau khi nhận callback mua thành công.
- **IAP — Int-based API** — Xóa toàn bộ các hàm nhận `int id`: `BuyProduct(int)`, `IsPurchased(int)`, `GetPurchaseCount(int)`, `GetProductTitle(int)`, `GetProductPrice(int)`, `GetIapRewardById(int)`.

---
## [3.1.5] - 2026-06-12

### Added

- **Firebase user property `connection`** — Firebase automatically tracks whether the player is currently online or offline. The value (`online` / `offline`) is set when Firebase initializes and updates on every connectivity change.

---
## [3.1.4] - 2026-06-12

### Added

- **Offline / Online handling** — The SDK now correctly handles the case where a player opens the game without internet and turns it on later. Ads, Remote Config, and IAP all recover automatically when the connection is restored — no restart required.
- **`FGInternetChecker`** — New utility to monitor network state. Subscribe to `FGEvent.Network.OnNetworkRestored` / `FGEvent.Network.OnNetworkLost` to react to connectivity changes anywhere in your game. Includes an Editor-only `fakeInternet` toggle for testing offline scenarios in Play Mode.

---
## [3.1.1] - 2026-06-10

### Added

- **Debug Reporter** — Remote web debug tool: sends SDK events (ads, analytics, init) to `fgtool.funtapglobal.com` for real-time monitoring on registered devices. Activated automatically when the device ID is in the `listDevice` config.
- **Custom Mediation Backfill** — AdMob acts as a secondary ads provider when `MediationType = Custom`. Interstitial, Rewarded, Banner, AppOpen, and MRec formats fall back to AdMob ad units when the primary MAX ad fails to load. `ADMOB_SDK_ENABLE` scripting define is auto-synced in the Editor based on the config.

### Changed

- **Ads (AdMob)** — Normalized Firebase ad event params to match MAX provider: `success` is now a string `"true"/"false"`, `value` is in seconds (double), `reason` is lowercased, and `request_count` is included in `ad_request` for Interstitial, Rewarded, and AppOpen.
- **Ads (Custom)** — AppOpen in Custom/MAX-primary mode no longer requires `backfillConfig.AppOpen.Enable = true`. Setting a non-empty `AdUnitID` is sufficient to route AppOpen to AdMob.

## [3.0.47] - 2026-05-29

### Fixed

- **Ads (MAX)** — `ShowInterstitial`, `ShowRewarded`, `ShowAppOpen`: khi retry count exhausted (>= 8 lần), reset về 0 và load lại thay vì chỉ fire callback.
- **Ads (MAX)** — `reason` trong `ad_request` và `ad_display` luôn là `"success"` khi thành công (trước đó là `null`).

## [3.0.46] - 2026-05-29

### Changed

- **Ads (MAX)** — Normalize Firebase ad event params: `success` từ `bool` → string `"true"/"false"`, `value` từ milliseconds → seconds (double), `reason` lowercase.
- **Ads (MAX)** — Thêm `request_count` vào `ad_request` event cho Interstitial, Rewarded, AppOpen — đếm tổng số lần load trong session.
- **Ads (MAX)** — Thay `MapMaxErrorToReason(int)` bằng `ClassifyAdError(ErrorInfo)` và `ClassifyDisplayError(ErrorInfo)` dùng `MaxSdkBase.ErrorCode` enum — phân loại lỗi chính xác và type-safe hơn.

## [3.0.45] - 2026-05-28

### Fixed

- **Remote Config** — Fix incorrect default values for remote config keys.

## [3.0.42] - 2026-05-25

### Fixed

- **IAP** — Fix tracking event iOS
## [3.0.40] - 2026-05-19

### Fixed

- **IAP** — Fix tracking value
## [3.0.39] - 2026-05-18

### Fixed

- **IAP** — Fix IAP iOS
## [3.0.35] - 2026-05-14

### Added

- **Build Info** — Added Ad Unit IDs (Interstitial, Rewarded, Banner, AppOpen, MRec) from config for both Android and iOS, with ENABLED/DISABLED status per ad type.
- **Build Info** — Added Scripting Define Symbols section listing all active symbols at build time.

### Fixed

- **Build Info** — File is now placed alongside the Xcode output folder on iOS (instead of inside it).
- **Build Info** — `Package Name` now reads from the correct platform (iOS/Android) instead of being hardcoded to Android.
- **Build Info** — File name on iOS now uses `{Initials}_{version}_BUILD_INFO.txt` instead of being empty.

### Removed

- **Debug** — Removed runtime Ad info debug log (added in 3.0.32).

## [3.0.34] - 2026-05-14

### Added

- **Debug** — Log Ads info

## [3.0.33] - 2026-05-08

### Fixed

- **Appsflyer** — Tracking ads displayed

## [3.0.32] - 2026-05-05

### Added

- **Build** — Display warning dialog when building (APK/AAB/iOS) with `APPSFLYER_CONNECTOR_SANDBOX` symbol enabled, allowing developers to cancel the build immediately.
- **Build Info** — Sandbox mode status is now included in the build info output.

### Fixed

- **AppsFlyer** — Fixed incorrect Sandbox configuration when initializing AppsFlyer Connector.

## [3.0.30] - 2026-05-04

### Newest

- **FG Tool** — IAP Editor Tool: Add IAP Item, Edit IAP Item, Remove IAP Item, Export IAP Config to JSON file.

## [3.0.29] - 2026-05-04

### Newest

- **AppsFlyer** — Tracking event af_inters_displayed / af_rewarded_displayed

## [3.0.28] - 2026-05-04

### Newest

- **Applovin** — Banner auto show

## [3.0.25] - 2026-04-28

### Fixed

- **Applovin** — Banner bug fixing

## [3.0.24] - 2026-04-28

### Fixed

- **iOS** — Fixed ATT prompt not showing when user has not given consent yet.

## [3.0.23] - 2026-04-28

### Newest

- **Applovin** — Add public ads events

## [3.0.22] - 2026-04-24

### Fixed

- **AppsFlyer** — Fixed ad revenue trackingsdk
- **AppsFlyer** — Fixed IAP revenue tracking
- **AppsFlyer** — Fixed AppsFlyer connector integration
- **Applovin** — Fixed rewarded ads showing after removing ads
- **Applovin** — Fixed banner display issues
- **Build** — Build Info.

## [3.0.5] — 2026-04-20

### Add

- **Build** — Build Info.

### Fixed

- **AppsFlyer** — `initSDK` thiếu tham số `Instance` → `onConversionDataSuccess` không bao giờ được gọi.
- **AppsFlyer** — `SetUserProperties` bị comment toàn bộ → không sync `media_source`, `campaign`, `ad_group` sau
  conversion.
- **AppsFlyer** — `setAdditionalData` nhận sai kiểu `Dictionary<string, object>` thay vì `Dictionary<string, string>`.
- **AppsFlyer** — Symbol `APPSFLYER_CONNECTOR_SDK` không tồn tại → `AF_Revenue` luôn bị gửi thủ công dù Connector đang
  bật → double count revenue.
- **AppsFlyer** — Logic IAP5 gửi thủ công là sai: Connector hoạt động ở tầng native, không phụ thuộc Unity IAP version.
  Cả IAP4 và IAP5 đều SKIP khi Connector ON.
- **AppsFlyer** — `AppId` để trống trong `fg_main_config.json` → server trả 404 → `onConversionDataFail`.
- **Ads (MAX)** — `currency` bị để trống trong revenue params của tất cả ad types (Interstitial, Rewarded, Banner,
  AppOpen, MRec).
- **Ads (MAX)** — `adInfo.Revenue` không được round → Firebase hiển thị dạng scientific notation (`4.13E-05`). Đã round
  về 6 decimal places.
- **LogEvent** — Log block nằm ngoài `#if APPSFLYER_SDK_ENABLE` → crash khi SDK disabled hoặc `Parameters` null.

### Changed

- **AppsFlyer** — `onConversionDataSuccess` log từng key rõ ràng hơn để QA dễ đọc.
- **AppsFlyer** — Thêm `DEV MODE ON` khi build `DEVELOPMENT_BUILD` → `onConversionDataSuccess` fire mỗi lần mở app (
  không cần reinstall).
- **Ads (MAX)** — Revenue log bổ sung `revenue(raw)` và `revenue(rounded)` để QA phân biệt "event không fire" vs "
  revenue quá nhỏ".
- **FGLogHelper** — Bổ sung hệ thống QA log: `QAStart`, `QASuccess`, `QAFail`, `QASkip`, `PrintQAReport`,
  `ExportQALogToFile` với timestamp và timing.

---

## [3.0.4] — 2026-04-10

### Added

- Deeplink Manager: xử lý normal deep link và deferred deep link qua AppsFlyer.
- Editor tool: tự động thêm intent-filter vào AndroidManifest cho deeplink scheme `gl{app_key}`.

### Fixed

- Banner transparent trên thiết bị thật.
- `AdViewConfiguration` position fix cho banner.

---

## [3.0.3] — 2026-03-25

### Added

- IAP v5 support (`UNITY_IAP_5`).
- `FGIAPManager` không dùng Mono, pack config từ JSON.
- `FGIAPReceiptValidator` xử lý verify receipt phía client.
- Auth module: `FGAuthServiceManager`, `FGBaseServiceManager` với AccessToken auto-sync.

### Changed

- Remote Config: `FGEvent.RemoteConfig.Get<T>` hỗ trợ int, float, bool, string, object.
- `FGLogHelper`: thêm màu cho Warning (cam), Error (đỏ), TrackingLog (xanh).

---

## [3.0.0] — 2026-03-13

### Added

- Khởi tạo SDK hoàn chỉnh: AppsFlyer → FGSDK Init → Consent → Tracking → Ads.
- AppLovin MAX Ads: Banner, Interstitial, Rewarded, AppOpen, MRec.
- AppsFlyer tracking + Connector (ROI360).
- Firebase Analytics, RemoteConfig, Crashlytics, Messaging.
- Facebook SDK tracking.
- Unity IAP (v4 & v5).
- FGEvent system: event bus tập trung.
- FGMainThreadDispatcher: dispatch callback về main thread an toàn.

### Third-party SDKs

| SDK                                                     | Version |
|---------------------------------------------------------|---------|
| AppLovin MAX                                            | 8.6.0   |
| Google AdMob                                            | 11.0.0  |
| AppsFlyer                                               | 6.17.81 |
| Facebook SDK                                            | 18.0.0  |
| Firebase (Analytics/RemoteConfig/Crashlytics/Messaging) | 13.9.0  |
| Unity IAP                                               | ≥ 5.0.0 |

