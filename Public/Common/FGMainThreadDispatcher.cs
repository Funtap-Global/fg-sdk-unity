using System;
using System.Collections;
using System.Collections.Concurrent;
using UnityEngine;

namespace FunGlobalSDK.Public.Common
{
    public sealed class FGMainThreadDispatcher : MonoBehaviour
    {
        private static FGMainThreadDispatcher _instance;
        private static int _mainThreadId;
        private readonly ConcurrentQueue<Action> _actionPending = new ConcurrentQueue<Action>();
        private static bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;

        private static FGMainThreadDispatcher Instance
        {
            get
            {
                if (_instance == null) CreateHiddenInstance();
                return _instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap() => CreateHiddenInstance();

        private static void CreateHiddenInstance()
        {
            if (_instance != null) return;
            var go = new GameObject(nameof(FGMainThreadDispatcher));
            _instance = go.AddComponent<FGMainThreadDispatcher>();
            DontDestroyOnLoad(go);
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                DestroyImmediate(gameObject);
                return;
            }

            _instance = this;
            _mainThreadId = Environment.CurrentManagedThreadId;
            DontDestroyOnLoad(gameObject);
        }

        private void Update()
        {
            while (_actionPending.TryDequeue(out var action))
            {
                SafeAction(action);
            }
        }

        public static void EnqueueCallback(Action action)
        {
            if (action == null) return;

            if (IsMainThread)
            {
                SafeAction(action);
            }
            else
            {
                var inst = Instance;
                if (inst != null) inst._actionPending.Enqueue(action);
            }
        }

        /// <summary>
        /// Xếp hàng LUÔN LUÔN, kể cả khi đang ở main thread.
        ///
        /// <para>Khác <see cref="EnqueueCallback"/> ở đúng một điểm, và điểm đó quan trọng với
        /// callback từ native: cho một số callback đi đường tắt "gọi thẳng" là làm thứ tự event
        /// đảo so với callback đang chờ trong hàng. Ví dụ thật: <c>show()</c> lúc ad cũ đang hiện
        /// phát <c>AdClosed</c> NGAY TRONG lời gọi (đồng bộ, trên main thread) trong khi
        /// <c>AdImpression</c> của ad cũ còn nằm trong hàng ⇒ SDK thấy đóng trước khi thấy
        /// impression. Giá phải trả là trễ tối đa 1 frame.</para>
        /// </summary>
        public static void Post(Action action)
        {
            if (action == null) return;
            var inst = Instance;
            if (inst != null) inst._actionPending.Enqueue(action);
        }

        private static void SafeAction(Action action)
        {
            try
            {
                action?.Invoke();
            }
            catch (Exception ex)
            {
#if !DISABLE_SDK_DEBUGGER
                Debug.LogException(ex);
#endif
            }
        }

        public static void EnqueueCoroutine(IEnumerator routine)
        {
            if (routine == null) return;

            if (IsMainThread)
            {
                _instance?.StartCoroutine(routine);
            }
            else
            {
                var inst = Instance;
                if (inst != null) inst._actionPending.Enqueue(() => inst.StartCoroutine(routine));
            }
        }
    }
}