using System;
using System.Collections.Generic;

namespace FunGlobalSDK.Ads.Core
{
    internal class FGAdsQueue
    {
        private readonly Queue<Action> _queue = new Queue<Action>();

        internal void Enqueue(Action action)
        {
            if (action == null)
                return;

            _queue.Enqueue(action);
        }

        internal void Flush()
        {
            while (_queue.Count > 0)
            {
                var action = _queue.Dequeue();
                action?.Invoke();
            }
        }
    }
}