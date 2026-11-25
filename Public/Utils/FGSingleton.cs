using UnityEngine;

namespace FunGlobalSDK.Utils
{
    public class FGSingleton<T> where T : class, new()
    {
        // Thể hiện duy nhất của Singleton
        private static T instance;

        // Biến volatile để đảm bảo thread-safety khi đọc/ghi
        private static volatile bool isInitialized = false;

        // Đảm bảo thread-safe bằng cách sử dụng một object lock
        private static readonly object lockObject = new object();

        // Constructor private để ngăn không cho tạo đối tượng trực tiếp từ ngoài
        private FGSingleton()
        {
        }

        // Phương thức để lấy thể hiện duy nhất của Singleton
        public static T sharedInstance
        {
            get
            {
                // Kiểm tra lần đầu, không cần lock nếu đã khởi tạo
                if (isInitialized)
                {
                    return instance;
                }

                lock (lockObject)
                {
                    // Kiểm tra lần hai trong lock để tránh race condition
                    if (!isInitialized)
                    {
                        instance = new T();
                        isInitialized = true;
                    }

                    return instance;
                }
            }
        }

        // Phương thức để reset instance cho class T
        public static void ResetInstance()
        {
            lock (lockObject)
            {
                instance = null;
                isInitialized = false;
            }
        }
    }
}