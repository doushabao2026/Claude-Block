using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;

namespace ClaudeBlock
{
    /// <summary>The two identity profiles. Only the values the app actually writes live here.</summary>
    internal sealed class Profile
    {
        public string Key;
        public string Label;
        public string TimeZoneId;
        public int GeoId;
        public string Culture;
        public string Lcid;        // HKCU ...\International\Locale, 8 hex digits
        public string SLanguage;   // HKCU ...\International\sLanguage
        public string UiLang;
        public string FirstLanguage;
        public string FirstDayOfWeek;
        public string AcceptLanguages;

        public static readonly Profile Cn = new Profile
        {
            Key = "cn",
            Label = "中国",
            TimeZoneId = "China Standard Time",
            GeoId = 45,
            Culture = "zh-CN",
            Lcid = "00000804",
            SLanguage = "CHS",
            UiLang = "zh-CN",
            FirstLanguage = "zh-Hans-CN",
            FirstDayOfWeek = "1",
            AcceptLanguages = "zh-CN,zh"
        };

        public static readonly Profile Us = new Profile
        {
            Key = "us",
            Label = "美国",
            TimeZoneId = "Pacific Standard Time",
            GeoId = 244,
            Culture = "en-US",
            Lcid = "00000409",
            SLanguage = "ENU",
            UiLang = "en-US",
            FirstLanguage = "en-US",
            FirstDayOfWeek = "0",
            AcceptLanguages = "en-US,en"
        };

        public static Profile FromKey(string key)
        {
            if (string.Equals(key, "cn", StringComparison.OrdinalIgnoreCase)) return Cn;
            if (string.Equals(key, "us", StringComparison.OrdinalIgnoreCase)) return Us;
            return null;
        }
    }

    /// <summary>Registry reads for the status panel. All reads, no writes.</summary>
    internal static class RegistryProbe
    {
        internal static string GetTimeZoneId()
        {
            try
            {
                TimeZoneInfo.ClearCachedData();
                return TimeZoneInfo.Local.Id;
            }
            catch { return "(unknown)"; }
        }

        internal static int GetGeoId()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\Geo"))
                {
                    if (k == null) return 0;
                    var v = k.GetValue("Nation");
                    int id;
                    if (v != null && int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out id)) return id;
                }
            }
            catch { }
            return 0;
        }

        internal static string GetLocaleName()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International"))
                {
                    if (k == null) return "";
                    return Convert.ToString(k.GetValue("LocaleName"), CultureInfo.InvariantCulture) ?? "";
                }
            }
            catch { return ""; }
        }

        internal static string[] GetLanguages()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile"))
                {
                    if (k == null) return new string[0];
                    var v = k.GetValue("Languages");
                    var multi = v as string[];
                    if (multi != null) return multi;
                    var single = v as string;
                    if (!string.IsNullOrEmpty(single)) return new[] { single };
                }
            }
            catch { }
            return new string[0];
        }

        internal static string GetLanguageOrder()
        {
            var langs = GetLanguages();
            return langs.Length == 0 ? "(none)" : string.Join(" > ", langs);
        }

        internal static string GetFirstDayOfWeek()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International"))
                {
                    if (k == null) return "";
                    return Convert.ToString(k.GetValue("iFirstDayOfWeek"), CultureInfo.InvariantCulture) ?? "";
                }
            }
            catch { return ""; }
        }

        internal static string GetAcceptLanguages(string userDataDir)
        {
            try
            {
                var path = System.IO.Path.Combine(userDataDir, "Default", "Preferences");
                if (!System.IO.File.Exists(path)) return "(no profile)";
                var text = System.IO.File.ReadAllText(path);
                var m = System.Text.RegularExpressions.Regex.Match(text, "\"accept_languages\"\\s*:\\s*\"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : "(unset)";
            }
            catch { return "(unreadable)"; }
        }
    }

    /// <summary>Friendly names for the GeoIDs this app uses, so the panel reads like a person wrote it.</summary>
    internal static class Geo
    {
        internal static string Name(int geoId)
        {
            switch (geoId)
            {
                case 45: return "中国";
                case 244: return "美国";
                case 0: return "未知";
                default: return "GeoID " + geoId.ToString(CultureInfo.InvariantCulture);
            }
        }

        internal static string TimeZoneName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "未知";
            if (string.Equals(id, "China Standard Time", StringComparison.OrdinalIgnoreCase)) return "中国标准时间 (UTC+8)";
            if (string.Equals(id, "Pacific Standard Time", StringComparison.OrdinalIgnoreCase)) return "太平洋时间 (UTC-8)";
            return id;
        }
    }
}
