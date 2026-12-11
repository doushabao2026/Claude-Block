using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;

namespace ClaudeBlock
{
    internal sealed class StatusInfo
    {
        internal string TimeZoneId;
        internal int GeoId;
        internal string LocaleName;
        internal string LanguageOrder;
        internal string FirstDay;
        internal bool WindowsBlocked;
        internal string WslState;
    }

    internal static class Engine
    {
        internal const string Version = "1.0.3";

        internal static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }

        internal static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        // ---------------------------------------------------------------- status

        internal static StatusInfo ReadStatus()
        {
            var s = new StatusInfo();
            s.TimeZoneId = RegistryProbe.GetTimeZoneId();
            s.GeoId = RegistryProbe.GetGeoId();
            s.LocaleName = RegistryProbe.GetLocaleName();
            s.LanguageOrder = RegistryProbe.GetLanguageOrder();
            s.FirstDay = RegistryProbe.GetFirstDayOfWeek();
            s.WindowsBlocked = ClaudeGate.IsWindowsBlocked();
            s.WslState = ClaudeGate.WslState();
            return s;
        }

        internal static string[] StatusLines(StatusInfo s)
        {
            var identity = "自定义";
            if (string.Equals(s.TimeZoneId, Profile.Cn.TimeZoneId, StringComparison.OrdinalIgnoreCase)
                && s.GeoId == Profile.Cn.GeoId) identity = "中国";
            else if (string.Equals(s.TimeZoneId, Profile.Us.TimeZoneId, StringComparison.OrdinalIgnoreCase)
                && s.GeoId == Profile.Us.GeoId) identity = "美国";

            var wsl = s.WslState == "on" ? "已拦截" : (s.WslState == "off" ? "未拦截" : "未知");
            var lines = new List<string>();
            lines.Add("Claude-Block v" + Version);
            lines.Add("身份      " + identity);
            lines.Add("时区      " + Geo.TimeZoneName(s.TimeZoneId) + "   [" + s.TimeZoneId + "]");
            lines.Add("地区      " + Geo.Name(s.GeoId) + "  (" + s.GeoId + ")");
            lines.Add("语言      " + (s.LocaleName.Length == 0 ? "(未设置)" : s.LocaleName)
                + "   顺序 " + s.LanguageOrder);
            lines.Add("每周首日  " + (s.FirstDay.Length == 0 ? "(未设置)" : s.FirstDay));
            lines.Add("Claude    Windows " + (s.WindowsBlocked ? "已拦截" : "未拦截") + "  |  WSL " + wsl);
            return lines.ToArray();
        }

        // ---------------------------------------------------------------- actions

        internal sealed class Result
        {
            internal readonly List<string> Lines = new List<string>();
            internal bool Failed;
        }

        internal static Result Execute(string cmd, bool restartBrowser)
        {
            var r = new Result();
            Action<string> log = delegate(string x) { r.Lines.Add(x); };
            Action<string> bad = delegate(string x)
            {
                r.Lines.Add(x);
                if (x.StartsWith("[FAIL]")) r.Failed = true;
            };

            switch (cmd)
            {
                case "cn":
                    log("== 切到中国");
                    new IdentityApplier(log, bad).Apply(Profile.Cn, restartBrowser);
                    Gate(log, bad, true);
                    break;

                case "us":
                    log("== 切到美国");
                    new IdentityApplier(log, bad).Apply(Profile.Us, restartBrowser);
                    Gate(log, bad, false);
                    break;

                case "block":
                    log("== 封锁 Claude");
                    Gate(log, bad, true);
                    break;

                case "unblock":
                    log("== 解除 Claude 封锁");
                    Gate(log, bad, false);
                    break;

                default:
                    r.Lines.Add("[FAIL] 未知命令: " + cmd);
                    r.Failed = true;
                    break;
            }

            r.Lines.Add(r.Failed ? "—— 完成，但有失败项" : "—— 完成");
            return r;
        }

        private static void Gate(Action<string> log, Action<string> bad, bool block)
        {
            try
            {
                if (block) ClaudeGate.InstallWindows(log, bad);
                else ClaudeGate.UninstallWindows(log, bad);
            }
            catch (Exception ex)
            {
                bad("[FAIL] Windows 拦截  ::  " + ex.Message);
            }

            try
            {
                if (block) ClaudeGate.InstallWsl(log, bad);
                else ClaudeGate.UninstallWsl(log, bad);
            }
            catch (Exception ex)
            {
                bad("[FAIL] WSL 拦截  ::  " + ex.Message);
            }
        }

        // ---------------------------------------------------------------- elevation

        internal sealed class ElevatedResult
        {
            internal readonly List<string> Lines = new List<string>();
            internal int ExitCode;
        }

        /// <summary>
        /// Runs the action in a fresh elevated instance and returns the lines it logged.
        /// Child is a winexe, so its console output cannot reach us; it writes to a log file
        /// instead and we read that back.
        /// </summary>
        internal static ElevatedResult RunElevated(string action, bool restartBrowser)
        {
            var result = new ElevatedResult();
            var logPath = Path.Combine(ClaudeGate.AppDataDir, "last-run.log");
            Directory.CreateDirectory(ClaudeGate.AppDataDir);
            if (File.Exists(logPath)) File.Delete(logPath);

            var psi = new ProcessStartInfo(ExePath);
            psi.Arguments = action + (restartBrowser ? "" : " --keep-browser") + " --log \"" + logPath + "\"";
            psi.Verb = "runas";
            psi.UseShellExecute = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;

            try
            {
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit();
                    result.ExitCode = p.ExitCode;
                }
            }
            catch (Win32Exception)
            {
                result.ExitCode = 1223;
                result.Lines.Add("[FAIL] 提权被取消（UAC）");
                return result;
            }

            if (File.Exists(logPath))
                result.Lines.AddRange(File.ReadAllLines(logPath, new UTF8Encoding(false)));
            return result;
        }

        internal static void WriteLogFile(string path, IEnumerable<string> lines)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(path, new List<string>(lines).ToArray(), new UTF8Encoding(false));
        }
    }
}
