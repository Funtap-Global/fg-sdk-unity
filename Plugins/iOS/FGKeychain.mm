// Keychain cho FGIdentity — user_id song qua go/cai lai app tren iOS.
//
// Viet bang CoreFoundation THUAN, khong dung object Objective-C: tranh moi bridged-cast, nen
// compile duoc ca khi Unity bat lan tat CLANG_ENABLE_OBJC_ARC.
//
// Security.framework da duoc FGIOSPostProcessBuild link san.

#include <CoreFoundation/CoreFoundation.h>
#include <Security/Security.h>
#include <stdlib.h>
#include <string.h>

static CFMutableDictionaryRef FGKeychainQuery(const char *key)
{
    CFStringRef account = CFStringCreateWithCString(NULL, key, kCFStringEncodingUTF8);
    if (account == NULL) return NULL;

    CFStringRef service = CFBundleGetIdentifier(CFBundleGetMainBundle());
    if (service == NULL) service = CFSTR("com.funtap.global.sdk");

    CFMutableDictionaryRef query = CFDictionaryCreateMutable(
        NULL, 0, &kCFTypeDictionaryKeyCallBacks, &kCFTypeDictionaryValueCallBacks);

    CFDictionarySetValue(query, kSecClass, kSecClassGenericPassword);
    CFDictionarySetValue(query, kSecAttrService, service);
    CFDictionarySetValue(query, kSecAttrAccount, account);

    // Khong dong bo iCloud: mot user_id gan voi MOT thiet bi. Bat dong bo la id tran sang may
    // khac cung Apple ID, hai may thanh mot user.
    CFDictionarySetValue(query, kSecAttrSynchronizable, kCFBooleanFalse);

    CFRelease(account);
    return query;
}

extern "C" const char *_fgKeychainLoad(const char *key)
{
    if (key == NULL) return NULL;

    CFMutableDictionaryRef query = FGKeychainQuery(key);
    if (query == NULL) return NULL;

    CFDictionarySetValue(query, kSecReturnData, kCFBooleanTrue);
    CFDictionarySetValue(query, kSecMatchLimit, kSecMatchLimitOne);

    CFTypeRef found = NULL;
    OSStatus status = SecItemCopyMatching(query, &found);
    CFRelease(query);

    if (status != errSecSuccess || found == NULL) return NULL;

    CFDataRef data = (CFDataRef)found;
    CFIndex length = CFDataGetLength(data);

    // strdup-style: Mono doc xong bang Marshal.PtrToStringAnsi va KHONG giai phong. Ro ri dung
    // mot lan moi phien, doi lay viec khong phai quan ly vong doi qua bien gioi P/Invoke.
    char *buffer = (char *)malloc((size_t)length + 1);
    if (buffer != NULL)
    {
        memcpy(buffer, CFDataGetBytePtr(data), (size_t)length);
        buffer[length] = '\0';
    }

    CFRelease(found);
    return buffer;
}

extern "C" void _fgKeychainSave(const char *key, const char *value)
{
    if (key == NULL || value == NULL) return;

    CFMutableDictionaryRef query = FGKeychainQuery(key);
    if (query == NULL) return;

    // Xoa truoc roi them: SecItemAdd tra errSecDuplicateItem neu key da ton tai.
    SecItemDelete(query);

    CFDataRef data = CFDataCreate(NULL, (const UInt8 *)value, (CFIndex)strlen(value));
    if (data != NULL)
    {
        CFDictionarySetValue(query, kSecValueData, data);

        // ThisDeviceOnly: khong di theo ban sao luu iTunes/Finder sang thiet bi khac.
        CFDictionarySetValue(query, kSecAttrAccessible,
                             kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly);

        SecItemAdd(query, NULL);
        CFRelease(data);
    }

    CFRelease(query);
}
