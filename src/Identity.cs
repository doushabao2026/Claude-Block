using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ClaudeBlock
{
    /// <summary>
    /// Writes the region identity: timezone, GeoID, locale name, language order, week start,
    /// UI-language cache and browser accept-languages.
    ///
    /// Deliberately narrow: font-table rewriting and code page are NOT part of this app
    /// (see README "范围"). Everything here is reversible and needs no reboot to read back.
    /// </summary>
    internal sealed class IdentityApplier
    {
        private readonly Action<string> _log;
        private readonly Action<string> _warn;

        internal IdentityApplier(Action<string> log, Action<string> warn)
        {
            _log = log;
            _warn = warn;
        }

        internal void Apply(Profile p)
        {
            Run("时区", p.TimeZoneId, delegate { SetTimeZone(p.TimeZoneId); return null; });
            Run("地区 (GeoID)", Geo.Name(p.GeoId) + " / " + p.GeoId, delegate { SetGeoId(p.GeoId); return null; });
            Run("语言 (LocaleName)", p.Culture, delegate { SetLocaleName(p.Culture); return null; });
            Run("语言优先级", p.FirstLanguage + " 置顶", delegate { SetLanguageOrder(p.FirstLanguage); return null; });
            Run("每周首日", p.FirstDayOfWeek, delegate { SetFirstDayOfWeek(p.FirstDayOfWeek); return null; });
            Run("界面语言缓存", p.UiLang, delegate { SetUiLanguageCache(p.UiLang); return null; });
            Run("浏览器语言", p.AcceptLanguages, delegate { return SetBrowserLanguages(p.AcceptLanguages); });
            Win32.BroadcastSettingChange();
        }

        /// <summary>
        /// A step returns null for a clean pass, or a note when it did the safe thing but the
        /// outcome deserves a [WARN] rather than a [FAIL] (e.g. a browser was running).
        /// </summary>
        private void Run(string title, string detail, Func<string> body)
        {
            try
            {
                var note = body();
                if (string.IsNullOrEmpty(note)) _log("[OK]   " + title + "  ->  " + detail);
                else _warn("[WARN] " + title + "  ::  " + note);
            }
            catch (Exception ex)
            {
                _warn("[FAIL] " + title + "  ::  " + ex.Message);
            }
        }

        // ---------------------------------------------------------------- timezone

        private static void SetTimeZone(string id)
        {
            var psi = new ProcessStartInfo("tzutil.exe", "/s \"" + id + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardError = true;
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0)
                    throw new InvalidOperationException("tzutil exit " + p.ExitCode + " " + err.Trim());
            }

            TimeZoneInfo.ClearCachedData();
            var now = TimeZoneInfo.Local.Id;
            if (!string.Equals(now, id, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("wanted " + id + " got " + now);
        }

        // ---------------------------------------------------------------- geoid

        /// <summary>
        /// Same effect as Set-WinHomeLocation -GeoId: the value lives in
        /// HKCU\Control Panel\International\Geo : Nation as a string.
        /// </summary>
        private static void SetGeoId(int geoId)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\International\Geo"))
            {
                if (k == null) throw new InvalidOperationException("cannot open Geo key");
                k.SetValue("Nation", geoId.ToString(CultureInfo.InvariantCulture), RegistryValueKind.String);
            }
            var read = RegistryProbe.GetGeoId();
            if (read != geoId) throw new InvalidOperationException("wanted " + geoId + " got " + read);
        }

        // ---------------------------------------------------------------- locale

        private static void SetLocaleName(string culture)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\International"))
            {
                if (k == null) throw new InvalidOperationException("cannot open International key");
                k.SetValue("LocaleName", culture, RegistryValueKind.String);
            }
            var read = RegistryProbe.GetLocaleName();
            if (!string.Equals(read, culture, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("wanted " + culture + " got " + read);
        }

        /// <summary>
        /// MULTI_SZ rewrite only. Set-WinUserLanguageList is unreliable on some builds (it
        /// reports the list as one multi-valued item), so the raw value is written directly
        /// and verified the same way.
        /// </summary>
        private static void SetLanguageOrder(string first)
        {
            var cur = new List<string>(RegistryProbe.GetLanguages());
            var want = new List<string>();
            want.Add(first);
            foreach (var l in cur)
            {
                if (!string.Equals(l, first, StringComparison.OrdinalIgnoreCase)) want.Add(l);
            }

            for (int attempt = 0; attempt < 3; attempt++)
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\International\User Profile"))
                {
                    if (k == null) throw new InvalidOperationException("cannot open User Profile key");
                    k.SetValue("Languages", want.ToArray(), RegistryValueKind.MultiString);
                }
                System.Threading.Thread.Sleep(200);
                var read = string.Join(",", RegistryProbe.GetLanguages());
                if (string.Equals(read, string.Join(",", want.ToArray()), StringComparison.OrdinalIgnoreCase)) return;
            }
            throw new InvalidOperationException("wanted " + string.Join(">", want.ToArray())
                + " got " + RegistryProbe.GetLanguageOrder());
        }

        private static void SetFirstDayOfWeek(string value)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\International"))
            {
                if (k == null) throw new InvalidOperationException("cannot open International key");
                k.SetValue("iFirstDayOfWeek", value, RegistryValueKind.String);
            }
            var read = RegistryProbe.GetFirstDayOfWeek();
            if (!string.Equals(read, value, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("wanted " + value + " got " + read);
        }

        private static void SetUiLanguageCache(string uiLang)
        {
            using (var desktop = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
            {
                if (desktop != null)
                    desktop.SetValue("PreferredUILanguages", new[] { uiLang }, RegistryValueKind.MultiString);
            }
            using (var mui = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop\MuiCached"))
            {
                if (mui != null)
                    mui.SetValue("MachinePreferredUILanguages", new[] { uiLang }, RegistryValueKind.MultiString);
            }
        }

        // ---------------------------------------------------------------- browsers

        private sealed class BrowserTarget
        {
            internal string Name;
            internal string Process;
            internal string UserDataDir;
        }

        private static List<BrowserTarget> Browsers()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var list = new List<BrowserTarget>();
            list.Add(new BrowserTarget
            {
                Name = "Chrome",
                Process = "chrome",
                UserDataDir = Path.Combine(local, @"Google\Chrome\User Data")
            });
            list.Add(new BrowserTarget
            {
                Name = "Edge",
                Process = "msedge",
                UserDataDir = Path.Combine(local, @"Microsoft\Edge\User Data")
            });
            return list;
        }

        /// <summary>
        /// Field-level substitution, never a JSON round-trip: re-serialising Local State
        /// inflates the file several times over (URL-keyed integers and newline style).
        ///
        /// A running browser rewrites these files from memory when it closes, so a patch
        /// would be lost; in that case nothing is written and the caller gets a note back
        /// (WARN, not FAIL). If the value already matches, there is nothing to do at all.
        /// </summary>
        private static string SetBrowserLanguages(string accept)
        {
            var primary = accept.Split(',')[0];
            var skipped = new List<string>();

            foreach (var b in Browsers())
            {
                if (!Directory.Exists(b.UserDataDir)) continue;

                var localState = Path.Combine(b.UserDataDir, "Local State");
                var prefs = Path.Combine(b.UserDataDir, @"Default\Preferences");
                var localeNow = File.Exists(localState) ? ReadField(localState, "app_locale") : null;
                var acceptNow = File.Exists(prefs) ? ReadField(prefs, "accept_languages") : null;

                if (Process.GetProcessesByName(b.Process).Length > 0)
                {
                    // Running: only complain if the target value is not already in place.
                    if (string.Equals(localeNow, primary, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(acceptNow, accept, StringComparison.OrdinalIgnoreCase)) continue;
                    skipped.Add(b.Name);
                    continue;
                }

                if (File.Exists(localState)) PatchField(localState, "app_locale", primary);
                if (File.Exists(prefs)) PatchField(prefs, "accept_languages", accept);
            }

            if (skipped.Count > 0)
                return string.Join("/", skipped.ToArray()) + " 正在运行，已跳过；关掉浏览器后再点一次即可";
            return null;
        }

        private static string ReadField(string path, string jsonKey)
        {
            try
            {
                var text = File.ReadAllText(path, new UTF8Encoding(false));
                var m = Regex.Match(text, "\"" + Regex.Escape(jsonKey) + "\"\\s*:\\s*\"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        private static void PatchField(string path, string jsonKey, string value)
        {
            var bytes = File.ReadAllBytes(path);
            var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var text = new UTF8Encoding(false).GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));

            var pattern = "\"" + Regex.Escape(jsonKey) + "\"\\s*:\\s*\"[^\"]*\"";
            var replacement = "\"" + jsonKey + "\":\"" + value + "\"";
            var patched = Regex.Replace(text, pattern, replacement, RegexOptions.None);
            if (string.Equals(patched, text, StringComparison.Ordinal)) return;

            var outBytes = new UTF8Encoding(false).GetBytes(patched);
            if (hasBom)
            {
                var withBom = new byte[outBytes.Length + 3];
                withBom[0] = 0xEF; withBom[1] = 0xBB; withBom[2] = 0xBF;
                Array.Copy(outBytes, 0, withBom, 3, outBytes.Length);
                outBytes = withBom;
            }
            File.WriteAllBytes(path, outBytes);
        }
    }
}
