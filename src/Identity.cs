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

        internal void Apply(Profile p, bool restartBrowser)
        {
            Run("时区", p.TimeZoneId, delegate { SetTimeZone(p.TimeZoneId); return null; });
            Run("地区 (GeoID)", Geo.Name(p.GeoId) + " / " + p.GeoId, delegate { SetGeoId(p.GeoId); return null; });
            Run("语言 (Locale)", p.Culture + "  LCID " + p.Lcid + "  " + p.SLanguage,
                delegate { SetLocale(p); return null; });
            Run("语言优先级", p.FirstLanguage + " 置顶", delegate { SetLanguageOrder(p.FirstLanguage); return null; });
            Run("每周首日", p.FirstDayOfWeek, delegate { SetFirstDayOfWeek(p.FirstDayOfWeek); return null; });
            Run("界面语言缓存", p.UiLang, delegate { SetUiLanguageCache(p.UiLang); return null; });
            Run("浏览器语言", p.AcceptLanguages, delegate { return SetBrowserLanguages(p.AcceptLanguages, restartBrowser); });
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

        /// <summary>
        /// LocaleName alone is not an identity switch. Non-Unicode software asks the OS for
        /// the default LCID (HKCU ...\International\Locale) and for sLanguage, and an
        /// installer that reads en-US there while the profile says zh-CN ends up decoding
        /// GBK resources as CP1252. All three values have to move together.
        /// </summary>
        private static void SetLocale(Profile p)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\International"))
            {
                if (k == null) throw new InvalidOperationException("cannot open International key");
                k.SetValue("LocaleName", p.Culture, RegistryValueKind.String);
                k.SetValue("Locale", p.Lcid, RegistryValueKind.String);
                k.SetValue("sLanguage", p.SLanguage, RegistryValueKind.String);
            }

            var name = RegistryProbe.GetLocaleName();
            var lcid = ReadIntl("Locale");
            var lang = ReadIntl("sLanguage");
            if (!string.Equals(name, p.Culture, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(lcid, p.Lcid, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(lang, p.SLanguage, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "wanted " + p.Culture + "/" + p.Lcid + "/" + p.SLanguage
                    + " got " + name + "/" + lcid + "/" + lang);
        }

        private static string ReadIntl(string valueName)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International"))
                {
                    if (k == null) return "";
                    return Convert.ToString(k.GetValue(valueName), CultureInfo.InvariantCulture) ?? "";
                }
            }
            catch { return ""; }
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
            internal string Exe;
        }

        private static List<BrowserTarget> Browsers()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var list = new List<BrowserTarget>();
            list.Add(new BrowserTarget
            {
                Name = "Chrome",
                Process = "chrome",
                UserDataDir = Path.Combine(local, @"Google\Chrome\User Data"),
                Exe = Path.Combine(programFiles, @"Google\Chrome\Application\chrome.exe")
            });
            list.Add(new BrowserTarget
            {
                Name = "Edge",
                Process = "msedge",
                UserDataDir = Path.Combine(local, @"Microsoft\Edge\User Data"),
                Exe = Path.Combine(programFilesX86, @"Microsoft\Edge\Application\msedge.exe")
            });
            return list;
        }

        /// <summary>
        /// Browser identity in three layers, same order as the PowerShell script this
        /// replaces:
        ///
        ///   1. close the browser gracefully (it flushes Preferences itself; a hard kill
        ///      leaves them locked or half-written and our patch gets overwritten);
        ///   2. patch the profile files — never a JSON round-trip, see PatchField;
        ///   3. write the HKLM policy values, which survive the browser rewriting its own
        ///      profile, and relaunch with --lang so the UI language takes on first start.
        ///
        /// With restart = false the browser is left alone and the caller gets a note.
        /// </summary>
        private static string SetBrowserLanguages(string accept, bool restart)
        {
            var primary = accept.Split(',')[0];
            var skipped = new List<string>();
            var relaunch = new List<BrowserTarget>();

            foreach (var b in Browsers())
            {
                if (!Directory.Exists(b.UserDataDir)) continue;

                var localState = Path.Combine(b.UserDataDir, "Local State");
                var prefs = Path.Combine(b.UserDataDir, @"Default\Preferences");
                var localeNow = File.Exists(localState) ? ReadField(localState, "app_locale") : null;
                var acceptNow = File.Exists(prefs) ? ReadField(prefs, "accept_languages") : null;
                var running = Process.GetProcessesByName(b.Process);

                if (running.Length > 0)
                {
                    if (string.Equals(localeNow, primary, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(acceptNow, accept, StringComparison.OrdinalIgnoreCase))
                        continue;   // already what we want, leave it alone

                    if (!restart)
                    {
                        skipped.Add(b.Name);
                        continue;
                    }
                    if (!CloseBrowser(b, running))
                    {
                        skipped.Add(b.Name + "(没关掉，可能有对话框)");
                        continue;
                    }
                    relaunch.Add(b);
                }

                PatchFieldIfPresent(localState, "app_locale", primary);
                PatchFieldIfPresent(prefs, "accept_languages", accept);
                PatchFieldIfPresent(prefs, "selected_languages", accept);
            }

            SetBrowserPolicy(accept, primary);

            foreach (var b in relaunch) StartBrowser(b, accept);

            if (skipped.Count > 0)
                return string.Join("/", skipped.ToArray()) + " 正在运行，已跳过；关掉浏览器后再点一次即可";
            return null;
        }

        /// <summary>
        /// Graceful close only: the real browser process owns the window, children follow it.
        /// Waits up to 20 s, matching the behaviour of the PowerShell original.
        /// </summary>
        private static bool CloseBrowser(BrowserTarget b, Process[] running)
        {
            foreach (var p in running)
            {
                if (p.MainWindowHandle == IntPtr.Zero) continue;
                try { p.CloseMainWindow(); } catch { }
            }

            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline)
            {
                if (Process.GetProcessesByName(b.Process).Length == 0) return true;
                System.Threading.Thread.Sleep(400);
            }
            return Process.GetProcessesByName(b.Process).Length == 0;
        }

        /// <summary>
        /// --lang binds the UI language at process start; --accept-lang seeds the request
        /// headers before the patched profile is read. --restore-last-session because we are
        /// the ones who closed the user's windows.
        /// </summary>
        private static void StartBrowser(BrowserTarget b, string accept)
        {
            if (!File.Exists(b.Exe)) return;
            var psi = new ProcessStartInfo(b.Exe);
            psi.Arguments = "--lang=" + accept.Split(',')[0]
                          + " --accept-lang=" + accept
                          + " --restore-last-session";
            psi.UseShellExecute = true;
            try { Process.Start(psi); } catch { }
        }

        /// <summary>Policy keys live under HKLM and win over a self-rewritten profile.</summary>
        private static void SetBrowserPolicy(string accept, string primary)
        {
            foreach (var sub in new[] { @"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge" })
            {
                using (var k = Registry.LocalMachine.CreateSubKey(sub))
                {
                    if (k == null) continue;
                    k.SetValue("AcceptLanguages", accept, RegistryValueKind.String);
                    k.SetValue("ApplicationLocaleValue", primary, RegistryValueKind.String);
                }
            }
        }

        private static void PatchFieldIfPresent(string path, string jsonKey, string value)
        {
            if (!File.Exists(path)) return;
            PatchField(path, jsonKey, value);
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
