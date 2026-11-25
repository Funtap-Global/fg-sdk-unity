using System;

namespace FunGlobalSDK.Public.Define.Editor
{
    public enum FGSDKDependencyKind
    {
        ThirdParty,
        Module
    }

    public enum FGSDKInstallSource
    {
        None,
        UPM,
        UnityPackage
    }

    [Serializable]
    public sealed class FGSDKDependencyDefinition
    {
        public string Id;
        public string DisplayName;
        public string Description;
        public FGSDKDependencyKind Kind;
        public string DefineSymbol;

        public FGSDKInstallSource InstallSource;

        /// <summary>
        /// UPM package identifier. May include a version pin: "com.example.pkg@1.2.3".
        /// Use <see cref="UpmPackageName"/> (strips the @version) when a bare name is needed
        /// (e.g. for <c>Client.Remove</c> or <c>PackageInfo.FindForAssetPath</c>).
        /// </summary>
        public string UpmPackageId;

        /// <summary>Package name without version pin (part before '@').</summary>
        public string UpmPackageName =>
            string.IsNullOrWhiteSpace(UpmPackageId) ? UpmPackageId
            : UpmPackageId.Split('@')[0].Trim();

        /// <summary>
        /// <see cref="UpmPackageId"/> đã cắt khoảng trắng, giữ nguyên phần <c>@version</c>.
        ///
        /// <para>Dùng cái này ở mọi lời gọi <c>Client.Add</c>. Id nhập tay trong Inspector rất dễ
        /// dính một dấu cách ở cuối, và UPM gửi thẳng lên registry rồi trả về "package not found" —
        /// thông báo không hề nhắc tới khoảng trắng nên gần như không ai soi ra.</para>
        /// </summary>
        public string UpmPackageIdSafe =>
            string.IsNullOrWhiteSpace(UpmPackageId) ? UpmPackageId : UpmPackageId.Trim();

        public string DownloadUrl;

        /// <summary>
        /// Root folder to delete when removing this SDK (UnityPackage only).
        /// Not used for installation detection — use <see cref="FilePaths"/> for that.
        /// </summary>
        public string RemoveFolder;
        /// <summary>
        /// Specific file paths whose existence indicates this SDK is installed.
        /// </summary>
        public string[] FilePaths;
        public string[] TypeNames;

        /// <summary>
        /// Required version constraint for this SDK.
        /// Supported formats: "1.2.3" (exact), ">= 1.2.3" (minimum).
        /// Leave null to skip version checking (Install/Remove buttons only).
        /// </summary>
        public string RequiredVersion;

        /// <summary>
        /// Optional path to a version file inside the project (e.g. a plain text file
        /// whose first line is the version string, or a package.json with a "version" field).
        /// Used as a fallback to detect the installed version.
        /// </summary>
        public string VersionFilePath;

        /// <summary>
        /// "TypeFullName:MemberName" — a public static field, property, or constant whose
        /// string value is the installed SDK version. Detected via reflection after domain reload.
        /// Example: "MaxSdkBase:Version" or "AppsFlyerSDK.AppsFlyer:kAppsFlyerPluginVersion".
        /// </summary>
        public string VersionMember;

        public FGSDKDependencyDefinition(
            string id,
            string displayName,
            string description,
            FGSDKDependencyKind kind,
            string defineSymbol,
            FGSDKInstallSource installSource,
            string upmPackageId,
            string downloadUrl,
            string removeFolder,
            string[] typeNames,
            string requiredVersion = null,
            string versionFilePath = null,
            string versionMember   = null,
            string[] filePaths     = null)
        {
            Id            = id;
            DisplayName   = displayName;
            Description   = description;
            Kind          = kind;
            DefineSymbol  = defineSymbol;
            InstallSource = installSource;
            UpmPackageId  = upmPackageId;
            DownloadUrl   = downloadUrl;
            RemoveFolder  = removeFolder ?? string.Empty;
            FilePaths     = filePaths    ?? Array.Empty<string>();
            TypeNames     = typeNames    ?? Array.Empty<string>();
            RequiredVersion = requiredVersion;
            VersionFilePath = versionFilePath;
            VersionMember   = versionMember;
        }
    }
}