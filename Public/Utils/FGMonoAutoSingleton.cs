using UnityEngine;

namespace FunGlobalSDK.Utils
{
    public class FGMonoAutoSingleton<T> : MonoBehaviour where T : Component
    {
        private const string DDOL = "DDOL";

        private static T _instance;

        public static T Instance
        {
            get
            {
                if (_instance == null)
                {
                    GameObject ddol = GetOrCreateRoot();

                    string childName = typeof(T).Name;
                    Transform child = ddol.transform.Find(childName);
                    GameObject childObj;

                    if (child == null)
                    {
                        childObj = new GameObject(childName);
                        childObj.transform.SetParent(ddol.transform);
                    }
                    else
                    {
                        childObj = child.gameObject;
                    }

                    _instance = childObj.GetComponent<T>();
                    if (_instance == null)
                        _instance = childObj.AddComponent<T>();
                }

                return _instance;
            }
        }

        protected virtual void Awake()
        {
            if (_instance == null)
            {
                _instance = this as T;
            }
            else if (_instance != this)
            {
                Destroy(gameObject);
            }
        }

        private static GameObject GetOrCreateRoot()
        {
            GameObject root = GameObject.Find(DDOL);
            if (root == null)
            {
                root = new GameObject(DDOL);
                DontDestroyOnLoad(root);
            }

            return root;
        }
    }
}