using System.Collections.Generic;
using FunGlobalSDK.Analytics.Tracking.Models;
using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Analytics.Tracking.Core
{
    internal class FGTrackingQueue
    {
        #region Fields

        private readonly Queue<object> _queue = new();

        /// <summary>
        /// Queue KHÔNG chặn trên và KHÔNG drop — mất event tracking là mất doanh thu đối soát được,
        /// tệ hơn là tốn ít bộ nhớ. Ngưỡng này chỉ để cảnh báo: từ 4.0.0 ads init song song với
        /// tracking nên event ads bắn trước lúc tracking ready là chuyện bình thường, nhưng hàng
        /// trăm event dồn lại nghĩa là tracking đã treo chứ không phải chậm.
        /// </summary>
        private const int WarnThreshold = 200;

        private bool _hasWarned;

        #endregion

        #region Enqueue

        internal void Enqueue(FGTrackingEvent trackingEvent)
        {
            if (trackingEvent == null)
                return;

            _queue.Enqueue(trackingEvent);
            WarnIfGrowing();
        }

        internal void Enqueue(FGSetUserPropertiesEvent et)
        {
            if (et == null)
                return;

            _queue.Enqueue(et);
            WarnIfGrowing();
        }

        private void WarnIfGrowing()
        {
            if (_hasWarned || _queue.Count < WarnThreshold) return;
            _hasWarned = true;
            FGLogHelper.Warning(
                $"[Tracking] Queue đã dồn {_queue.Count} event mà tracking chưa ready — " +
                "nhiều khả năng có provider treo. Không event nào bị bỏ, nhưng nên kiểm tra log init.");
        }

        #endregion

        #region Flush

        internal void Flush(FGTrackingOrchestrator orchestrator)
        {
            if (orchestrator == null)
                return;

            _hasWarned = false;

            while (_queue.Count > 0)
            {
                var item = _queue.Dequeue();

                switch (item)
                {
                    case FGTrackingEvent trackingEvent:
                        orchestrator.LogEvent(trackingEvent);
                        break;
                    case FGSetUserPropertiesEvent setUserPropertiesEvent :
                        orchestrator.SetUserProperties(setUserPropertiesEvent.UserProperties);
                        break;
                }
            }
        }

        #endregion

        #region Utility

        internal void Clear()
        {
            _queue.Clear();
        }

        internal int Count => _queue.Count;

        #endregion
    }
}

