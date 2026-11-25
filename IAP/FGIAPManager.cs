#if UNITY_IAP_ENABLE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public;
using FunGlobalSDK.Public.Auth;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Utils;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

#if UNITY_EDITOR
using UnityEditor;
#endif

#if UNITY_IAP_ENABLE
using Unity.Services.Core;
using UnityEngine.Purchasing;
#endif

namespace FunGlobalSDK.IAP
{
    /// <summary>
    /// FGIAPManager V2 - Viết lại theo chuẩn IAP5 (Unity IAP 5.x+)
    /// Bổ sung: verify receipt server, pending purchase, restore purchases,
    /// event-based store (OnStoreDisconnected, OnProductsFetched, OnPurchasesFetched,
    /// OnPurchasePending, OnPurchaseFailed), callback chi tiết, tracking đầy đủ.
    /// </summary>
    public class FGIAPManager : MonoBehaviour
    {
        private static FGIAPManager _instance;
        public static FGIAPManager Instance => _instance;

        // ─── Config / Product Maps ────────────────────────────────────────────────
        private List<string> consumable = new List<string>();
        private List<string> nonConsumable = new List<string>();
        private List<string> sub = new List<string>();

        private Dictionary<string, string> title = new Dictionary<string, string>();
        private Dictionary<string, string> priceString = new Dictionary<string, string>();
        private Dictionary<string, decimal> mainPrice = new Dictionary<string, decimal>();

        public string currency = "";

        private const string FileName = "iap_packs";
        private static string FolderPath => "Assets/Resources/";
        private static string ConfigPath => $"Assets/Resources/{FileName}.json";

        // ─── State ────────────────────────────────────────────────────────────────
        private bool _isInitialized = false;
        private bool _isInitializing = false;

        /// <summary>Danh sách product đang được verify, tránh gửi request trùng lặp.</summary>
        private HashSet<string> _verifyingProducts = new HashSet<string>();

        // Per-purchase context (lưu trong lúc mua)
        private Dictionary<string, object> _trackingParam = new Dictionary<string, object>();
        private Action<bool, string> _callback; // (success, message)
        private string _pendingPackId;

#if UNITY_IAP_ENABLE
        private StoreController _storeController;
        private Orders _orders;
#endif

        // ─── Public Callbacks ─────────────────────────────────────────────────────

        /// <summary>Gọi khi khởi tạo IAP xong. true = thành công.</summary>
        public Action<bool> OnIAPInitialized;

        /// <summary>Gọi khi giao dịch đang được xử lý (productId).</summary>
        public Action<string> OnPurchaseProcessing;

        /// <summary>Gọi khi giao dịch hoàn thành thành công (productId, receipt).</summary>
        public Action<string, string> OnPurchaseCompleted;

        /// <summary>Gọi khi giao dịch thất bại (productId, errorMessage).</summary>
        public Action<string, string> OnPurchaseFailed;

        /// <summary>Gọi khi restore purchases xong. true = thành công.</summary>
        public Action<bool> OnRestorePurchasesCompleted;

        // /// <summary>
        // /// Gọi sau khi server verify thành công – game tự quyết định unlock vật phẩm.
        // /// Trả về true nếu xử lý thành công.
        // /// </summary>
        // public Func<string, FGPurchaseResult, bool> OnPurchaseProcessed;

        private FGIAPManager()
        {
        }

        // ─── Bootstrap ───────────────────────────────────────────────────────────

#if UNITY_IAP_ENABLE
        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(this.gameObject);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(this.gameObject);
            Initialize();
        }

#endif

        private void Initialize()
        {
            LoadPacksFromJson();

            FGEvent.IAP.BuyProduct = BuyProduct;
            FGEvent.IAP.GetProductTitle = GetProductTitle;
            FGEvent.IAP.GetProductPrice = GetProductPrice;
            FGEvent.IAP.RestorePurchase = RestorePurchases;
            FGEvent.IAP.IsPurchased = IsPurchased;
            FGEvent.IAP.GetPurchaseCount = GetPurchaseCount;

#if UNITY_IAP_ENABLE
            if (_storeController == null)
                _ = InitializePurchasingInternal();
#endif
        }

        // ─── Config / JSON ────────────────────────────────────────────────────────


        public void LoadPacksFromJson()
        {
            try
            {
                var asset = Resources.Load<TextAsset>(FileName);
                if (asset == null)
                {
                    FGLogHelper.Warning("[IAP] iap_packs.json not found in Resources.");
                    return;
                }

                var json = asset.text;
                if (string.IsNullOrEmpty(json))
                {
                    FGLogHelper.Warning("[IAP] Packs JSON is empty.");
                    return;
                }

                var products = JsonUtility.FromJson<FGIAPConfig>(json);
                if (products == null)
                {
                    FGLogHelper.Warning("[IAP] Failed to parse packs JSON.");
                    return;
                }

                consumable.Clear();
                nonConsumable.Clear();
                sub.Clear();
                consumable.AddRange(products.ConsumablePack);
                nonConsumable.AddRange(products.NonConsumablePack);
                sub.AddRange(products.SubscriptionPack);
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[IAP] LoadPacksFromJson error: {e.Message}");
            }
        }

        // ─── Initialize ──────────────────────────────────────────────────────────

#if UNITY_IAP_ENABLE
        /// <summary>Khởi tạo với danh sách sản phẩm truyền vào thủ công (override JSON config).</summary>
        public async void InitializePurchasingWithProducts(Dictionary<string, FGProductType> productIds)
        {
            if (_isInitialized || _isInitializing)
            {
                FGLogHelper.Warning("[IAP] Already initialized.");
                return;
            }

            _isInitializing = true;
            try
            {
                await UnityServices.InitializeAsync();
                _storeController = UnityIAPServices.StoreController();
                BindStoreEvents();
                await _storeController.Connect();
                FGLogHelper.Log("[IAP] Connected to store successfully!");

                var defs = productIds
                    .Select(p => new ProductDefinition(p.Key, ConvertToUnityProductType(p.Value)))
                    .ToList();
                _storeController.FetchProducts(defs);
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[IAP] Initialization failed: {e.Message}");
                _isInitialized = false;
                _isInitializing = false;
                OnIAPInitialized?.Invoke(false);
            }
        }

        /// <summary>Khởi tạo từ JSON config (dùng nội bộ).</summary>
        private async Task InitializePurchasingInternal()
        {
            if (_isInitialized || _isInitializing) return;
            _isInitializing = true;
            try
            {
#if UNITY_EDITOR
                // IAP5: StandardPurchasingModule bị obsolete nhưng đây vẫn là cách duy nhất
                // để bật Fake Store trong Editor. Suppress warning CS0618.
                StandardPurchasingModule.Instance().useFakeStoreAlways = true;
                StandardPurchasingModule.Instance().useFakeStoreUIMode = FakeStoreUIMode.StandardUser;
                _storeController = UnityIAPServices.StoreController();
                FGLogHelper.Log("[IAP] [EDITOR] Fake Store đã bật (useFakeStoreAlways = true)");
#else
                _storeController = UnityIAPServices.StoreController();
#endif

                BindStoreEvents();
                await _storeController.Connect();
                FGLogHelper.Log("[IAP] Connected to store successfully!");

                var defs = new List<ProductDefinition>();
                foreach (var pid in consumable) defs.Add(new ProductDefinition(pid, ProductType.Consumable));
                foreach (var pid in nonConsumable) defs.Add(new ProductDefinition(pid, ProductType.NonConsumable));
                foreach (var pid in sub) defs.Add(new ProductDefinition(pid, ProductType.Subscription));
                _storeController.FetchProducts(defs);
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[IAP] Initialization failed: {e.Message}");
                _isInitialized = false;
                _isInitializing = false;
                OnIAPInitialized?.Invoke(false);
            }
        }

        /// <summary>Đăng ký các event của store, hủy đăng ký cũ trước để tránh duplicate.</summary>
        private void BindStoreEvents()
        {
            _storeController.OnStoreDisconnected -= OnStoreDisconnected;
            _storeController.OnProductsFetched -= OnProductsFetchedHandler;
            _storeController.OnPurchasesFetched -= OnPurchasesFetchedHandler;
            _storeController.OnPurchasePending -= OnPurchasePendingHandler;
            _storeController.OnPurchaseFailed -= OnPurchaseFailedHandler;

            _storeController.OnStoreDisconnected += OnStoreDisconnected;
            _storeController.OnProductsFetched += OnProductsFetchedHandler;
            _storeController.OnPurchasesFetched += OnPurchasesFetchedHandler;
            _storeController.OnPurchasePending += OnPurchasePendingHandler;
            _storeController.OnPurchaseFailed += OnPurchaseFailedHandler;
        }

        // ─── Store Events ─────────────────────────────────────────────────────────

        /// <summary>Mất kết nối store (mạng, store offline, v.v.).</summary>
        private void OnStoreDisconnected(StoreConnectionFailureDescription failure)
        {
            _isInitialized = false;
            _isInitializing = false;
            FGLogHelper.Error($"[IAP] Store disconnected: {failure.Message}, Retryable: {failure.IsRetryable}");
            OnIAPInitialized?.Invoke(false);

            if (failure.IsRetryable)
                FGEvent.Network.OnNetworkRestored += RetryConnect;
        }

        private void RetryConnect()
        {
            FGEvent.Network.OnNetworkRestored -= RetryConnect;
            FGLogHelper.Log("[IAP] Network restored — retrying store connect");
            _ = InitializePurchasingInternal();
        }

        /// <summary>
        /// Store trả về danh sách sản phẩm thành công.
        /// Lưu metadata (giá, tên, currency), báo init thành công, rồi fetch lịch sử giao dịch.
        /// </summary>
        private void OnProductsFetchedHandler(List<Product> products)
        {
            FGLogHelper.Log($"[IAP] Products fetched: {products.Count}");
            string isoCurrencyCode = "";
            foreach (var item in products)
            {
                if (!item.availableToPurchase) continue;
                title[item.definition.id] = item.metadata.localizedTitle;
                priceString[item.definition.id] = item.metadata.localizedPriceString;
                mainPrice[item.definition.id] = item.metadata.localizedPrice;
                isoCurrencyCode = item.metadata.isoCurrencyCode;
            }

            currency = GetLocalCurrency(isoCurrencyCode);
            _isInitialized = true;
            _isInitializing = false;
            OnIAPInitialized?.Invoke(true);

            // Fetch lịch sử giao dịch ngay sau khi có danh sách sản phẩm
            _storeController.FetchPurchases();
        }

        /// <summary>
        /// Store trả về lịch sử giao dịch (Orders).
        /// Lưu lại để kiểm tra non-consumable đã mua, tự động xử lý pending.
        /// </summary>
        private void OnPurchasesFetchedHandler(Orders orders)
        {
            _orders = orders;
            FGLogHelper.Log("[IAP] Purchases fetched successfully!");
            ProcessPendingPurchases();
        }

        /// <summary>
        /// Store gọi event này khi có giao dịch mới HOẶC giao dịch pending chưa confirm.
        /// Đây là điểm vào chính cho mọi purchase (thay thế ProcessPurchase callback của IAP4).
        /// </summary>
        private void OnPurchasePendingHandler(PendingOrder order)
        {
            string productId = GetProductIdFromOrder(order);
            if (string.IsNullOrEmpty(productId))
            {
                FGLogHelper.Error("[IAP] OnPurchasePending: No product ID found.");
                OnPurchaseFailed?.Invoke("unknown", "No product ID found in order");
                return;
            }

            FGLogHelper.Log($"[IAP] Purchase pending: {productId}");
            OnPurchaseProcessing?.Invoke(productId);
            ProcessPurchase(order);
        }

        /// <summary>Giao dịch thất bại từ store (user huỷ, lỗi thanh toán, v.v.).</summary>
        private void OnPurchaseFailedHandler(FailedOrder failedOrder)
        {
            string productId = GetProductIdFromOrder(failedOrder) ?? "unknown";
            FGLogHelper.Error(
                $"[IAP] Purchase failed: {productId}, Reason: {failedOrder.FailureReason}, Details: {failedOrder.Details}");

            try
            {
                var param = new Dictionary<string, object>
                {
                    { "product_id", productId },
                    { "reason", failedOrder.FailureReason.ToString() },
                    { "details", failedOrder.Details ?? "" }
                };
                foreach (var p in _trackingParam) param[p.Key] = p.Value;
                // TODO: thay bằng FGSDK.Instance.LogEvent("iap_purchase_failed", param);
                FGLogHelper.Log(
                    $"[IAP] Track iap_purchase_failed: {string.Join(", ", param.Select(kv => $"{kv.Key}={kv.Value}"))}");
            }
            catch (Exception ex)
            {
                FGLogHelper.Error($"[IAP] Tracking fail fire failed: {ex.Message}");
            }

            string errMsg = failedOrder.Details ?? failedOrder.FailureReason.ToString();
            _callback?.Invoke(false, errMsg);
            _callback = null;
            _trackingParam.Clear();
            OnPurchaseFailed?.Invoke(productId, errMsg);
        }

        // ─── Buy ─────────────────────────────────────────────────────────────────

        public void BuyProduct(string productId, string location, string playMode, int level,
            Action<bool, string> callback)
        {
            _callback = callback;
            _trackingParam["location"] = location;
            _trackingParam["play_mode"] = playMode;
            _trackingParam["level"] = level;

            if (string.IsNullOrEmpty(productId))
            {
                _callback?.Invoke(false, "Please register item IAP PACK");
                _callback = null;
                return;
            }

            _pendingPackId = productId;

            if (!_isInitialized || _storeController == null)
            {
                FGLogHelper.Error("[IAP] BuyProduct FAIL. Not initialized.");
                _callback?.Invoke(false, "BuyProduct FAIL. Not initialized.");
                _callback = null;
                return;
            }

            var product = _storeController.GetProducts().FirstOrDefault(p => p.definition.id == productId);
            if (product == null)
            {
                FGLogHelper.Error($"[IAP] Product {productId} not found!");
                _callback?.Invoke(false, "Product not found");
                _callback = null;
                return;
            }

            if (product.definition.type != ProductType.Consumable
                && _orders?.ConfirmedOrders.Any(o =>
                    o.Info.PurchasedProductInfo.Any(p => p.productId == productId)) == true)
            {
                FGLogHelper.Warning($"[IAP] Product {productId} already purchased!");
                _callback?.Invoke(false, "Product already owned");
                _callback = null;
                return;
            }

            FGLogHelper.Log($"[IAP] Initiating purchase: {productId}");
            OnPurchaseProcessing?.Invoke(productId);
            _storeController.PurchaseProduct(product);
        }

        // ─── Process Purchase (verify → unlock) ──────────────────────────────────

        public async void ProcessPurchase(Order order)
        {
            string productId = GetProductIdFromOrder(order);
            if (string.IsNullOrEmpty(productId))
            {
                FGLogHelper.Error("[IAP] ProcessPurchase: No product ID found in order.");
                return;
            }

            string rawReceipt = order.Info?.Receipt ?? "";
            FGLogHelper.Log($"[IAP] --- raw ---- {rawReceipt}");
            if (string.IsNullOrEmpty(rawReceipt))
            {
                FGLogHelper.Error($"[IAP] ProcessPurchase: No receipt for {productId}. Skipping.");
                return;
            }

            string receiptString = ParseReceiptString(rawReceipt, productId);
            if (string.IsNullOrEmpty(receiptString))
            {
                FGLogHelper.Error($"[IAP] Failed to parse receipt for {productId}. Skipping.");
                return;
            }

            FGLogHelper.Log($"[IAP] --- raw 2 ---- {receiptString}");

            FGLogHelper.Log($"[IAP] Purchase pre-verification: {productId}");
            ProductType productType = order.CartOrdered?.Items()?.FirstOrDefault()?.Product.definition.type
                                      ?? ProductType.Consumable;
            await ProcessPurchaseAsync(productId, receiptString, productType, order);
        }

        private async Task ProcessPurchaseAsync(string productId, string receipt, ProductType productType, Order order)
        {
            // FGLogHelper.Log($"[IAP] {productId} already processed by server ({result}). Confirming.");
            FireTrackingSuccess(productId);
            OnPurchaseCompleted?.Invoke(productId, receipt);
            ConfirmOrder(order);
            _callback?.Invoke(true, "Buy Success");
            _callback = null;
            _trackingParam.Clear();
            return;
            // var (isVerified, isProcessed, result) = await VerifyPurchaseWithServer(productId, receipt);
            // FGLogHelper.Log($"[IAP] ProcessPurchaseAsync raw code: {(int)result}");
            // // if (isVerified)
            // if (true)
            // {
            //     FGLogHelper.Log($"[IAP] {productId} already processed by server ({result}). Confirming.");
            //     FireTrackingSuccess(productId);
            //     OnPurchaseCompleted?.Invoke(productId, receipt);
            //     ConfirmOrder(order);
            //     _callback?.Invoke(true, "Buy Success", GetRewardForProductId(productId));
            //     _callback = null;
            //     _trackingParam.Clear();
            //     return;
            //     // Server báo đã xử lý rồi (non-consumable duplicate)
            //     if (isProcessed && productType != ProductType.Consumable)
            //     {
            //         FGLogHelper.Log($"[IAP] {productId} already processed by server ({result}). Confirming.");
            //         FireTrackingSuccess(productId);
            //         OnPurchaseCompleted?.Invoke(productId, receipt);
            //         ConfirmOrder(order);
            //         _callback?.Invoke(true, "Buy Success", GetRewardForProductId(productId));
            //         _callback = null;
            //         _trackingParam.Clear();
            //         return;
            //     }
            //
            //     if ((isProcessed && productType == ProductType.Consumable))
            //     {
            //         FireTrackingSuccess(productId);
            //         OnPurchaseCompleted?.Invoke(productId, receipt);
            //         ConfirmOrder(order);
            //         _callback?.Invoke(true, productId, GetRewardForProductId(productId));
            //         _callback = null;
            //     }
            //     else
            //     {
            //         string errMsg = $"Purchase processing failed ({result})";
            //         FGLogHelper.Error($"[IAP] Failed to handle purchase {productId} locally ({result}).");
            //         OnPurchaseFailed?.Invoke(productId, errMsg);
            //         _callback?.Invoke(false, errMsg, null);
            //         _callback = null;
            //     }
            // }
            // else
            // {
            //     string errorMessage = GetErrorMessageFromResult(result);
            //     FGLogHelper.Log(
            //         $"[IAP] Server verification failed for {productId} — result: {result}, message: {errorMessage}");
            //
            //     if (result == FGPurchaseResult.TransactionPending)
            //     {
            //         FGLogHelper.Log($"[IAP] {productId} still pending on store. Will retry later.");
            //     }
            //     else
            //     {
            //         string failMsg = $"Server verification failed ({result}): {errorMessage}";
            //         FGLogHelper.Log($"[IAP] Purchase failed for {productId} — {failMsg}");
            //         OnPurchaseFailed?.Invoke(productId, failMsg);
            //         ConfirmOrder(order);
            //         _callback?.Invoke(false, errorMessage, null);
            //         _callback = null;
            //     }
            // }

            // _trackingParam.Clear();
        }

        private void ConfirmOrder(Order order)
        {
            if (order is PendingOrder pendingOrder)
                _storeController?.ConfirmPurchase(pendingOrder);
        }

        // ─── Restore / Check Pending ─────────────────────────────────────────────

        /// <summary>Khôi phục giao dịch đã mua (iOS / Android).</summary>
        public void RestorePurchases(Action<bool> resultCallback = null)
        {
            if (!_isInitialized || _storeController == null)
            {
                FGLogHelper.Error("[IAP] RestorePurchases FAIL. Not initialized.");
                OnRestorePurchasesCompleted?.Invoke(false);
                resultCallback?.Invoke(false);
                return;
            }

            _storeController.RestoreTransactions((result, error) =>
            {
                FGLogHelper.Log($"[IAP] RestorePurchases result: {result}, Error: {error}");
                if (result) SyncRestoredPurchases();
                OnRestorePurchasesCompleted?.Invoke(result);
                resultCallback?.Invoke(result);
            });
        }

        /// <summary>Kiểm tra và xử lý lại các giao dịch pending chưa hoàn thành.</summary>
        public void CheckPendingPurchases()
        {
            if (!_isInitialized || _storeController == null || _orders == null)
            {
                FGLogHelper.Warning("[IAP] CheckPendingPurchases: not ready.");
                return;
            }

            FGLogHelper.Log("[IAP] Checking pending purchases...");
            foreach (var order in _orders.PendingOrders)
                ProcessPurchase(order);
        }

        /// <summary>Tự động gọi khi fetch purchases xong (xử lý pending còn sót từ lần trước).</summary>
        private void ProcessPendingPurchases()
        {
            if (_orders?.PendingOrders?.Count > 0)
            {
                FGLogHelper.Log("[IAP] Auto-processing pending purchases...");
                CheckPendingPurchases();
            }
        }

        /// <summary>Đồng bộ các giao dịch đã xác nhận/deferred sau khi restore.</summary>
        private void SyncRestoredPurchases()
        {
            if (!_isInitialized || _storeController == null || _orders == null) return;
            FGLogHelper.Log("[IAP] Syncing restored purchases...");
            var all = _orders.ConfirmedOrders.Cast<Order>()
                .Concat(_orders.DeferredOrders.Cast<Order>());
            foreach (var order in all) ProcessPurchase(order);
        }

        // ─── Verify with Server ───────────────────────────────────────────────────

        /// <summary>
        /// Gửi receipt lên server để xác thực.
        /// Trả về (isVerified, isProcessed, result).
        /// - isVerified: server xác nhận hợp lệ.
        /// - isProcessed: server đã xử lý giao dịch này trước đó (duplicate).
        /// - result: mã kết quả chi tiết từ server.
        /// </summary>
        private async Task<(bool isVerified, bool isProcessed, FGPurchaseResult result)> VerifyPurchaseWithServer(
            string productId, string receipt, int timeoutSeconds = 20)
        {
#if UNITY_EDITOR
            // Fake Store trong Editor → bypass verify server, trả về success ngay để test flow
            FGLogHelper.Log($"[IAP] [EDITOR] Bypass server verify → trả về SuccessProduction cho {productId}");
            await Task.Yield(); // giữ async signature
            return (true, false, FGPurchaseResult.SuccessProduction);
#endif

            if (_verifyingProducts.Contains(productId))
            {
                FGLogHelper.Warning($"[IAP] Already verifying {productId}. Skipping.");
                return (false, true, FGPurchaseResult.Unknown);
            }

            _verifyingProducts.Add(productId);

            var tcs = new TaskCompletionSource<(bool, bool, FGPurchaseResult)>();
            try
            {
                var config = FGConfigController.MainConfig?.app;
                if (config == null || string.IsNullOrEmpty(config.baseApiDomain))
                {
                    FGLogHelper.Error("[IAP] VerifyPurchaseWithServer: baseApiDomain chưa được cấu hình.");
                    tcs.TrySetResult((false, false, FGPurchaseResult.IncompleteConfig));
                }
                else
                {
                    _ = SendVerifyRequestAsync(config, productId, receipt, tcs);
                }

                var timeout = Task.Delay(timeoutSeconds * 1000);
                var completed = await Task.WhenAny(tcs.Task, timeout);
                if (completed == timeout)
                {
                    FGLogHelper.Error($"[IAP] Verification timed out for {productId} after {timeoutSeconds}s.");
                    tcs.TrySetResult((false, true, FGPurchaseResult.Unknown));
                }

                return await tcs.Task;
            }
            finally
            {
                _verifyingProducts.Remove(productId);
            }
        }

        // ─── Verify HTTP Request ──────────────────────────────────────────────────

        /// <summary>
        /// Gửi POST request lên server verify IAP receipt.
        /// Endpoint: {baseApiDomain}/payment/verify-iap
        /// Body JSON: device_id, device_name, device_os, os, network, appKey, gameCode, product_id, receipt
        /// Response: FGVerifyResponseObjects { success, code, message, data }
        ///   code == 0  → SuccessProduction (isVerified=true, isProcessed=false)
        ///   code == 2  → SuccessSandbox    (isVerified=true, isProcessed=false)
        ///   code == 4  → Duplicate         (isVerified=true, isProcessed=true)
        ///   other      → map sang FGPurchaseResult
        /// </summary>
        private async Task SendVerifyRequestAsync(
            FGAppConfig config,
            string productId,
            string receipt,
            TaskCompletionSource<(bool, bool, FGPurchaseResult)> tcs)
        {
            // ── Bước 1: EnsureAuthenticated — giống GLBSDKIAPServiceManager ──────
            // Chạy coroutine EnsureAuthenticated trên main thread, chờ xong mới tiếp
            var authTcs = new TaskCompletionSource<bool>();
            var authMgr = FGAuthManager.SharedInstance();

            FGMainThreadDispatcher.EnqueueCoroutine(
                authMgr.EnsureAuthenticated(
                    failureEvent: (_, code, msg) =>
                    {
                        FGLogHelper.Error($"[IAP] Auth failed before verify [{code}]: {msg}");
                        authTcs.TrySetResult(false);
                    }));

            // Polling chờ EnsureAuthenticated hoàn thành
            // (coroutine set authTcs khi xong, hoặc authMgr.IsAuthed() true)
            var authTimeout = Task.Delay(10000);
            while (!authTcs.Task.IsCompleted && !authMgr.IsAuthed())
            {
                if (authTimeout.IsCompleted)
                {
                    FGLogHelper.Error("[IAP] Auth timeout waiting for EnsureAuthenticated");
                    tcs.TrySetResult((false, false, FGPurchaseResult.ServerError));
                    return;
                }

                await Task.Yield();
            }

            // ── Bước 2: Copy AccessToken — giống GLBSDKIAPServiceManager ─────────
            // AccessToken = authManager.AccessToken
            string accessToken = authMgr.AccessToken;
            if (string.IsNullOrEmpty(accessToken))
            {
                FGLogHelper.Error("[IAP] Access token is missing after EnsureAuthenticated");
                tcs.TrySetResult((false, false, FGPurchaseResult.ServerError));
                return;
            }

            // ── Bước 3: Build body & gọi verify API ──────────────────────────────
            var bodyParams = new Dictionary<string, object>
            {
                { "device_id", UnityEngine.SystemInfo.deviceUniqueIdentifier },
                { "device_name", UnityEngine.SystemInfo.deviceName },
                { "device_os", UnityEngine.SystemInfo.operatingSystem },
#if UNITY_IOS
                { "os", "ios" },
#elif UNITY_ANDROID
                { "os", "android" },
#else
                { "os", "editor" },
#endif
                {
                    "network", UnityEngine.Application.internetReachability
                               == UnityEngine.NetworkReachability.ReachableViaCarrierDataNetwork
                        ? "3G"
                        : "WIFI"
                },
                { "appKey", config.appKey ?? "" },
                { "gameCode", config.gameCode ?? "" },
                { "product_id", productId },
                { "receipt", receipt }
            };

            string bodyJson = JsonConvert.SerializeObject(bodyParams);
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(bodyJson);
            string url = config.baseApiDomain.TrimEnd('/') + "/payment/verify-iap";

            FGLogHelper.Log($"[IAP] Calling verify API → {url}  product={productId}");

            // Phải chạy UnityWebRequest trên Main Thread qua coroutine
            var innerTcs = new TaskCompletionSource<(bool, bool, FGPurchaseResult)>();

            FunGlobalSDK.Public.Common.FGMainThreadDispatcher.EnqueueCoroutine(
                DoVerifyWebRequest(url, bodyRaw, config.appKey ?? "", accessToken, productId, innerTcs));

            var result = await innerTcs.Task;
            tcs.TrySetResult(result);
        }

        /// <summary>Coroutine thực hiện UnityWebRequest POST và parse kết quả.</summary>
        private static System.Collections.IEnumerator DoVerifyWebRequest(
            string url,
            byte[] bodyRaw,
            string appKey, // x-app-key header — từ config.appKey
            string accessToken, // Authorization: Bearer — copy từ FGAuthManager
            string productId,
            TaskCompletionSource<(bool, bool, FGPurchaseResult)> tcs)
        {
            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(bodyRaw);
                req.downloadHandler = new DownloadHandlerBuffer();

                // Headers — giống DefaultHeaderParams() trong GLBSDKServiceManager
                req.SetRequestHeader("Content-Type", "application/json");
                req.SetRequestHeader("Accept", "application/json");
                req.SetRequestHeader("x-app-key", appKey);
#if UNITY_IOS
                req.SetRequestHeader("os", "ios");
#else
                req.SetRequestHeader("os", "android");
#endif
                // Authorization: Bearer {token} — chỉ set khi có token
                if (!string.IsNullOrEmpty(accessToken))
                    req.SetRequestHeader("Authorization", $"Bearer {accessToken}");

                yield return req.SendWebRequest();

                bool networkError = req.result == UnityWebRequest.Result.ConnectionError
                                    || req.result == UnityWebRequest.Result.DataProcessingError;
                bool httpError = req.result == UnityWebRequest.Result.ProtocolError;

                if (networkError)
                {
                    FGLogHelper.Error($"[IAP] Verify network error for {productId}: {req.error}");
                    tcs.TrySetResult((false, false, FGPurchaseResult.ServerError));
                    yield break;
                }

                if (httpError)
                {
                    FGLogHelper.Error(
                        $"[IAP] Verify HTTP {req.responseCode} for {productId}: {req.downloadHandler.text}");
                    tcs.TrySetResult((false, false, FGPurchaseResult.ServerError));
                    yield break;
                }

                string responseText = req.downloadHandler.text;
                FGLogHelper.Log($"[IAP] Verify response ({productId}): {responseText}");

                FGVerifyResponseObjects response = null;
                try
                {
                    response = JsonConvert.DeserializeObject<FGVerifyResponseObjects>(responseText);
                }
                catch (Exception ex)
                {
                    FGLogHelper.Error($"[IAP] Failed to parse verify response for {productId}: {ex.Message}");
                    tcs.TrySetResult((false, false, FGPurchaseResult.ServerError));
                    yield break;
                }

                if (response == null)
                {
                    FGLogHelper.Error($"[IAP] Verify response null for {productId}");
                    tcs.TrySetResult((false, false, FGPurchaseResult.ServerError));
                    yield break;
                }

                FGPurchaseResult purchaseResult = ConvertCodeToPurchaseResult(response.Code);

                FGLogHelper.Log(
                    $"[IAP] Verify result for {productId}: success={response.Success}, code={response.Code} ({purchaseResult}), msg={response.Message}");

                // code == 0: Production OK
                // code == 2: Sandbox OK (cũng coi là verified)
                bool isVerified = response.Success && (response.Code == 0 || response.Code == 2);
                // code == 4: Duplicate (server đã xử lý giao dịch này rồi)
                bool isProcessed = response.Code == 4;

                tcs.TrySetResult((isVerified, isProcessed, purchaseResult));
            }
        }

        // ─── Handle Purchase (unlock vật phẩm) ───────────────────────────────────

        // private bool HandlePurchase(string productId, FGPurchaseResult resultCode)
        // {
        //     if (OnPurchaseProcessed != null)
        //     {
        //         try
        //         {
        //             return OnPurchaseProcessed(productId, resultCode);
        //         }
        //         catch (Exception e)
        //         {
        //             FGLogHelper.Error($"[IAP] HandlePurchase error {productId}: {e.Message}");
        //             return false;
        //         }
        //     }
        //
        //     FGLogHelper.Warning($"[IAP] No OnPurchaseProcessed handler for {productId}");
        //     return false;
        // }

        // ─── Tracking ─────────────────────────────────────────────────────────────

        private void FireTrackingSuccess(string productId)
        {
            try
            {
                double price = mainPrice.TryGetValue(productId, out var _mp) ? (double)_mp : 0;
                string isoCode = GetIsoCodeForProduct(productId);
                string transactionID = GetTransactionID(productId);
                var param = new Dictionary<string, object>
                {
                    { "product_id", productId },
                    { "value", price },
                    { "currency", isoCode },
                    { "transaction_id", transactionID },
                };
                foreach (var p in _trackingParam) param[p.Key] = p.Value;

                FGLogHelper.Log(
                    $"[IAP] Track iap_sdk: {string.Join(", ", param.Select(kv => $"{kv.Key}={kv.Value}"))}");
                // TODO: FGSDK.Instance.LogEvent("iap_sdk", param, FGEvent.ProviderType.Firebase);
                FGSDK.Instance.LogEvent("iap_sdk", param, FGEvent.ProviderType.Firebase);
#if UNITY_IOS
                FGSDK.Instance.LogEvent("in_app_purchase", param, FGEvent.ProviderType.Firebase);
#endif
                // var afParam = new Dictionary<string, object>
                // {
                //     { "af_revenue", price },
                //     { "af_currency", isoCode }, 
                //     { "af_quantity", 1 },
                //     { "af_content_id", productId }
                // };
                // FGSDK.Instance.LogEvent("af_purchase", afParam, FGEvent.ProviderType.AppsFlyer);
            }
            catch (Exception ex)
            {
                FGLogHelper.Error($"[IAP] Tracking fire failed: {ex.Message}");
            }
        }


        public bool IsPurchased(string productId)
        {
            if (string.IsNullOrEmpty(productId) || _orders == null) return false;
            return _orders.ConfirmedOrders.Any(o =>
                o.Info.PurchasedProductInfo.Any(p => p.productId == productId));
        }

        public int GetPurchaseCount(string productId)
        {
            if (string.IsNullOrEmpty(productId) || _orders == null) return 0;
            return _orders.ConfirmedOrders.Count(o =>
                o.Info.PurchasedProductInfo.Any(p => p.productId == productId));
        }

        public string GetProductTitle(string productId)
        {
            if (string.IsNullOrEmpty(productId)) return "";
            return title.TryGetValue(productId, out var t) ? t : "";
        }

        public string GetProductPrice(string productId)
        {
            if (string.IsNullOrEmpty(productId)) return "";
            return priceString.TryGetValue(productId, out var p) ? p : "";
        }

#endif // UNITY_IAP_ENABLE

        // ─── Helpers ─────────────────────────────────────────────────────────────

        private string GetTransactionID(string productId)
        {
#if UNITY_IAP_ENABLE
            if (_storeController == null) return "";
            var product = _storeController.GetProducts().FirstOrDefault(p => p.definition.id == productId);
            return product?.transactionID ?? "";
#else
            return "";
#endif
        }

        private string GetIsoCodeForProduct(string productId)
        {
#if UNITY_IAP_ENABLE
            if (_storeController == null) return "";
            var product = _storeController.GetProducts().FirstOrDefault(p => p.definition.id == productId);
            return product?.metadata?.isoCurrencyCode ?? "";
#else
            return "";
#endif
        }

#if UNITY_IAP_ENABLE
        private static ProductType ConvertToUnityProductType(FGProductType type)
        {
            switch (type)
            {
                case FGProductType.Consumable: return ProductType.Consumable;
                case FGProductType.NonConsumable: return ProductType.NonConsumable;
                case FGProductType.Subscription: return ProductType.Subscription;
                default: throw new ArgumentException($"Unknown FGProductType: {type}");
            }
        }

        private static string ParseReceiptString(string receipt, string productId)
        {
            if (string.IsNullOrEmpty(receipt)) return "";

#if UNITY_EDITOR
            // Fake Store trả về plain text (VD: "Fake receipt"), không phải JSON
            // Bypass parse, trả về thẳng để test flow
            FGLogHelper.Log($"[IAP] [EDITOR] Fake receipt bypass parse: {receipt}");
            return receipt;
#endif

            try
            {
                var receiptData = JsonConvert.DeserializeObject<Dictionary<string, object>>(receipt);
                if (receiptData == null) return "";


#if !UNITY_IOS
                if (receipt.TrimStart().StartsWith("{"))
                {
                    var iosReceiptData = JsonConvert.DeserializeObject<Dictionary<string, object>>(receipt);
                    if (iosReceiptData != null && iosReceiptData.ContainsKey("Payload"))
                        return iosReceiptData["Payload"].ToString();
                }

                return receipt;
#elif UNITY_ANDROID
                if (receiptData.ContainsKey("Payload"))
                {
                    var payload = JsonConvert.DeserializeObject<Dictionary<string, object>>(
                        receiptData["Payload"].ToString());
                    if (payload != null && payload.ContainsKey("json") && payload.ContainsKey("signature"))
                    {
                        var info = new Dictionary<string, object>
                        {
                            { "data", JsonConvert.DeserializeObject(payload["json"].ToString()) },
                            { "signature", payload["signature"].ToString() }
                        };
                        return JsonConvert.SerializeObject(info, Formatting.Indented);
                    }
                }

                return "";
#else
                return receipt;
#endif
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[IAP] Failed to parse receipt for {productId}: {e.Message}");
                return "";
            }
        }

        private string GetProductIdFromOrder(Order order)
        {
            string id = order.Info?.PurchasedProductInfo?.FirstOrDefault()?.productId;
            if (!string.IsNullOrEmpty(id)) return id;
            return order.CartOrdered?.Items()?.FirstOrDefault()?.Product.definition.id;
        }
#endif

        private string GetLocalCurrency(string isoCode)
        {
            var symbols = new Dictionary<string, string>();
            foreach (var r in CultureInfo.GetCultures(CultureTypes.SpecificCultures)
                         .Select(x => new RegionInfo(x.LCID)))
                if (!symbols.ContainsKey(r.ISOCurrencySymbol))
                    symbols.Add(r.ISOCurrencySymbol, r.CurrencySymbol);
            return symbols.TryGetValue(isoCode, out var sym) ? sym : "Unknown";
        }

        private static FGPurchaseResult ConvertCodeToPurchaseResult(int code)
        {
            switch (code)
            {
                case 0: return FGPurchaseResult.SuccessProduction;
                case 1: return FGPurchaseResult.InvalidReceipt;
                case 2: return FGPurchaseResult.SuccessSandbox;
                case 3: return FGPurchaseResult.TransactionCanceled;
                case 4: return FGPurchaseResult.TransactionDuplicate;
                case 5: return FGPurchaseResult.ReceiptExpired;
                case 6: return FGPurchaseResult.IncompleteConfig;
                case 7: return FGPurchaseResult.StoreVerificationError;
                case 8: return FGPurchaseResult.TransactionPending;
                case 500: return FGPurchaseResult.ServerError;
                default: return FGPurchaseResult.Unknown;
            }
        }

        private static string GetErrorMessageFromResult(FGPurchaseResult result)
        {
            switch (result)
            {
                case FGPurchaseResult.InvalidReceipt: return "Receipt is invalid.";
                case FGPurchaseResult.SuccessSandbox: return "Receipt is from sandbox (processed as success).";
                case FGPurchaseResult.TransactionCanceled: return "Transaction was canceled on store.";
                case FGPurchaseResult.TransactionDuplicate: return "Transaction was already verified (duplicate).";
                case FGPurchaseResult.ReceiptExpired: return "Receipt verification time expired.";
                case FGPurchaseResult.IncompleteConfig: return "Game configuration on CMS is incomplete.";
                case FGPurchaseResult.StoreVerificationError: return "Error calling store verification API.";
                case FGPurchaseResult.TransactionPending: return "Transaction still pending on store.";
                case FGPurchaseResult.ServerError: return "Server error.";
                default: return $"Unknown error ({result}).";
            }
        }

        // ─── Subscription Helpers (giữ nguyên từ script cũ) ─────────────────────

        private static bool TryDetectFreeTrialFromReceipt(string receipt)
        {
            if (string.IsNullOrEmpty(receipt)) return false;
            var lower = receipt.ToLowerInvariant();
            return lower.Contains("\"is_trial_period\":true")
                   || lower.Contains("\"is_trial_period\":\"true\"")
                   || lower.Contains("\"is_free_trial\":true");
        }

        private static string TryExtractIntroductoryPriceFromReceipt(string receipt)
        {
            if (string.IsNullOrEmpty(receipt)) return string.Empty;
            var patterns = new[] { "introductory_price", "introductoryprice", "intro_price", "introductoryPrice" };
            foreach (var key in patterns)
            {
                var m = Regex.Match(receipt,
                    "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"(?<v>[^\"]+)\"",
                    RegexOptions.IgnoreCase);
                if (m.Success) return m.Groups["v"].Value;

                m = Regex.Match(receipt,
                    "\"" + Regex.Escape(key) + "\"\\s*:\\s*(?<v>[0-9]+(\\.[0-9]+)?)",
                    RegexOptions.IgnoreCase);
                if (m.Success) return m.Groups["v"].Value;
            }

            return string.Empty;
        }
    }

    // ─── Enums ────────────────────────────────────────────────────────────────────

    public enum FGProductType
    {
        Consumable,
        NonConsumable,
        Subscription
    }

    public enum FGPurchaseResult
    {
        Unknown,
        SuccessProduction,
        SuccessSandbox,
        InvalidReceipt,
        TransactionCanceled,
        TransactionDuplicate,
        ReceiptExpired,
        IncompleteConfig,
        StoreVerificationError,
        TransactionPending,
        ServerError
    }
}
#endif