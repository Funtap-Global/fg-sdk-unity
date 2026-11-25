// using System;
// using System.Collections.Generic;
// using UnityEngine;
//
// namespace FunGlobalSDK.Public.Common
// {
//     [Serializable]
//     public class IAPReward
//     {
//         [SerializeField] private List<IAPRewardValue> reward;
//         public List<IAPRewardValue> Reward => reward;
//
//         public IAPReward()
//         {
//             this.reward = new List<IAPRewardValue>()
//             {
//                 new IAPRewardValue()
//             };
//         }
//     }
//     [Serializable]
//     public class IAPRewardValue
//     {
//         [SerializeField] private string rewardName = "";
//         [SerializeField] private float value = 1;
//
//         public string RewardName => rewardName;
//         public float Value => value;
//
//         public IAPRewardValue()
//         {
//             this.rewardName = "coin";
//             this.value = 1;
//         }
//     }
// }