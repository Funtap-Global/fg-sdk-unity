using System;
using System.Collections.Generic;
using UnityEngine;

namespace FunGlobalSDK.IAP
{
    [Serializable]
    public class FGIAPConfig
    {
        [SerializeField] private List<string> consumablePack = new List<string>();
        [SerializeField] private List<string> nonConsumablePack = new List<string>();
        [SerializeField] private List<string> subscriptionPack = new List<string>();

        public List<string> ConsumablePack => consumablePack;
        public List<string> NonConsumablePack => nonConsumablePack;
        public List<string> SubscriptionPack => subscriptionPack;
    }
}
