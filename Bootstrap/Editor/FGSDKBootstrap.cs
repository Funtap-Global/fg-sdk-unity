using FunGlobalSDK.Config;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace FunGlobalSDK.Bootstrap
{
    public class FGSDKBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        public static void InstallAndCreateSDK()
        {
        //    GameObject sdkGo = Resources.Load<GameObject>(FGSDKBootstapConst.SDK_PREFAB_NAME);
        //    if (sdkGo != null)
        //    {
        //        GameObject.Instantiate(sdkGo);
        //    } 
                
        }
    }
}