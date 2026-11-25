using System;
using UnityEngine;

namespace FunGlobalSDK.Utils
{
    [Serializable]
    public class FGSerializedWrapper<T>  : ScriptableObject
    {
        public T value;

        public void SetValue(T value)
        {
            this.value = value;
        }
    }
}