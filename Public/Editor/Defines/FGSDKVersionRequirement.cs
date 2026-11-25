using System;
using System.Text.RegularExpressions;

namespace FunGlobalSDK.Public.Define.Editor
{
    /// <summary>
    /// Represents a version constraint. Supported formats:
    ///   "1.2.3"     — exact version match required
    ///   ">= 1.2.3"  — installed version must be at least this version
    ///   "> 1.2.3"   — installed version must be strictly newer
    ///   "<= 1.2.3"  — installed version must be at most this version
    ///   "< 1.2.3"   — installed version must be strictly older
    /// </summary>
    [Serializable]
    public sealed class FGSDKVersionRequirement
    {
        public enum Op { Exact, GTE, GT, LTE, LT }

        public readonly Op     Operator;
        public readonly string VersionString;

        private Version _parsed;

        /// <summary>The parsed <see cref="Version"/> from <see cref="VersionString"/>.</summary>
        public Version Required => _parsed ?? (_parsed = FGSDKVersionParser.Parse(VersionString));

        private FGSDKVersionRequirement(Op op, string versionStr)
        {
            Operator      = op;
            VersionString = versionStr;
        }

        /// <summary>Returns true if the given installed version satisfies this requirement.</summary>
        public bool IsSatisfiedBy(Version installed)
        {
            if (installed == null || Required == null) return false;
            int cmp = installed.CompareTo(Required);
            switch (Operator)
            {
                case Op.Exact: return cmp == 0;
                case Op.GTE:   return cmp >= 0;
                case Op.GT:    return cmp > 0;
                case Op.LTE:   return cmp <= 0;
                case Op.LT:    return cmp < 0;
                default:       return false;
            }
        }

        /// <summary>
        /// Returns true when the installed version is strictly below the required version
        /// (upgrade needed). Applicable for Exact, GTE, and GT constraints.
        /// </summary>
        public bool NeedsUpdate(Version installed)
        {
            if (installed == null || Required == null) return false;
            if (Operator == Op.Exact || Operator == Op.GTE || Operator == Op.GT)
                return installed.CompareTo(Required) < 0;
            return false;
        }

        /// <summary>
        /// Returns true when the installed version is strictly above the required version
        /// and the constraint is exact or upper-bounded (downgrade/sync needed).
        /// </summary>
        public bool NeedsSync(Version installed)
        {
            if (installed == null || Required == null) return false;
            if (Operator == Op.Exact || Operator == Op.LTE || Operator == Op.LT)
                return installed.CompareTo(Required) > 0;
            return false;
        }

        /// <summary>
        /// Attempts to parse a version constraint string into a
        /// <see cref="FGSDKVersionRequirement"/>. Returns false if the string is invalid.
        /// </summary>
        public static bool TryParse(string str, out FGSDKVersionRequirement req)
        {
            req = null;
            if (string.IsNullOrWhiteSpace(str)) return false;
            str = str.Trim();

            Op     op;
            string ver;

            if (str.StartsWith(">=", StringComparison.Ordinal))
            {
                op  = Op.GTE;
                ver = str.Substring(2).Trim();
            }
            else if (str.StartsWith(">", StringComparison.Ordinal))
            {
                op  = Op.GT;
                ver = str.Substring(1).Trim();
            }
            else if (str.StartsWith("<=", StringComparison.Ordinal))
            {
                op  = Op.LTE;
                ver = str.Substring(2).Trim();
            }
            else if (str.StartsWith("<", StringComparison.Ordinal))
            {
                op  = Op.LT;
                ver = str.Substring(1).Trim();
            }
            else
            {
                op  = Op.Exact;
                ver = str;
            }

            if (FGSDKVersionParser.Parse(ver) == null) return false;
            req = new FGSDKVersionRequirement(op, ver);
            return true;
        }

        public override string ToString()
        {
            switch (Operator)
            {
                case Op.GTE: return $">= {VersionString}";
                case Op.GT:  return $"> {VersionString}";
                case Op.LTE: return $"<= {VersionString}";
                case Op.LT:  return $"< {VersionString}";
                default:     return VersionString;
            }
        }
    }

    /// <summary>
    /// Utility for parsing semantic version strings (major[.minor[.patch]]).
    /// Accepts an optional leading 'v' or 'V' (e.g., "v1.2.3").
    /// </summary>
    public static class FGSDKVersionParser
    {
        private static readonly Regex Pattern = new Regex(
            @"^[vV]?(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.(\d+))?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static Version Parse(string str)
        {
            if (string.IsNullOrWhiteSpace(str)) return null;
            var m = Pattern.Match(str.Trim());
            if (!m.Success) return null;
            try
            {
                int major = int.Parse(m.Groups[1].Value);
                int minor = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
                int patch = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
                return new Version(major, minor, patch);
            }
            catch
            {
                return null;
            }
        }
    }
}
