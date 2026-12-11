using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace ClaudeBlock
{
    /// <summary>
    /// The Claude gate itself.
    ///
    /// Windows: one Image File Execution Options entry keyed by image NAME (claude.exe), so
    /// it covers the Desktop Squirrel stub, the app-* claude.exe it launches, the CLI in
    /// %USERPROFILE%\.local\bin and anything an IDE spawns. The Debugger value points back
    /// at a stable copy of THIS executable with --ifego, which turns a Claude launch into a
    /// short refusal instead of a crash.
    ///
    /// WSL: no IFEO exists there, so a wrapper is installed ahead of /usr/local/bin in PATH
    /// and gated by /var/lib/claude-cn-gate/on. The npm symlink is never modified.
    /// </summary>
    internal static class ClaudeGate
    {
        internal const string ImageName = "claude.exe";
        internal const string IfeoPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + ImageName;
        internal const string FlagPath = "/var/lib/claude-cn-gate/on";

        internal static string AppDataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Claude-Block");
            }
        }

        internal static string GuardExe { get { return Path.Combine(AppDataDir, "claude-guard.exe"); } }
        internal static string WslWrapper { get { return Path.Combine(AppDataDir, "claude.wsl.sh"); } }
        internal static string WslInstaller { get { return Path.Combine(AppDataDir, "install-wsl.sh"); } }

        // ---------------------------------------------------------------- windows

        internal static string CurrentDebugger()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(IfeoPath))
                {
                    if (k == null) return null;
                    return Convert.ToString(k.GetValue("Debugger"), System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            catch { return null; }
        }

        /// <summary>True only when the entry is ours; another tool's Debugger counts as not ours.</summary>
        internal static bool IsWindowsBlocked()
        {
            var v = CurrentDebugger();
            return !string.IsNullOrEmpty(v) && v.IndexOf("claude-guard.exe", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static List<string> InstallWindows(Action<string> log, Action<string> warn)
        {
            var notes = new List<string>();

            if (!Directory.Exists(AppDataDir)) Directory.CreateDirectory(AppDataDir);

            // A stable copy: the IFEO entry must keep working when the project folder moves.
            var self = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(GuardExe), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(self, GuardExe, true);
                log("[OK]   守卫副本  ->  " + GuardExe);
            }
            else
            {
                log("[OK]   守卫副本  ->  已在位");
            }

            WriteWslScript();

            var value = "\"" + GuardExe + "\" --ifego";
            using (var k = Registry.LocalMachine.CreateSubKey(IfeoPath))
            {
                if (k == null) throw new InvalidOperationException("无法打开 IFEO 键（需要管理员）");
                var existing = Convert.ToString(k.GetValue("Debugger"), System.Globalization.CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(existing) && existing.IndexOf("claude-guard.exe", StringComparison.OrdinalIgnoreCase) < 0)
                    warn("[WARN] 覆盖了别的 IFEO Debugger: " + existing);
                k.SetValue("Debugger", value, RegistryValueKind.String);
            }

            if (!IsWindowsBlocked()) throw new InvalidOperationException("IFEO 写入后回读不一致");
            log("[OK]   Windows 拦截  ->  " + ImageName + " 被劫持到本程序");

            var running = Process.GetProcessesByName("claude").Length;
            if (running > 0)
                warn("[WARN] 检测到 " + running + " 个 claude 进程正在运行；拦截只对下一次启动生效");

            return notes;
        }

        internal static void UninstallWindows(Action<string> log, Action<string> warn)
        {
            var v = CurrentDebugger();
            if (string.IsNullOrEmpty(v))
            {
                log("[OK]   Windows 拦截  ->  本来就没有");
                return;
            }
            if (v.IndexOf("claude-guard.exe", StringComparison.OrdinalIgnoreCase) < 0)
            {
                warn("[WARN] IFEO 指向别的程序（" + v + "），未改动");
                return;
            }

            using (var k = Registry.LocalMachine.OpenSubKey(IfeoPath, true))
            {
                if (k == null) throw new InvalidOperationException("无法打开 IFEO 键（需要管理员）");
                k.DeleteValue("Debugger", false);
            }
            if (IsWindowsBlocked()) throw new InvalidOperationException("删除后仍读回 Debugger");
            log("[OK]   Windows 拦截  ->  已解除");
        }

        // ---------------------------------------------------------------- wsl

        private static void WriteWslScript()
        {
            ExtractResource("ClaudeBlock.wsl.sh", WslWrapper);
            ExtractResource("ClaudeBlock.install-wsl.sh", WslInstaller);
        }

        private static void ExtractResource(string name, string destination)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream(name))
            {
                if (stream == null) throw new InvalidOperationException("内嵌脚本缺失: " + name);
                using (var reader = new StreamReader(stream, new UTF8Encoding(false)))
                {
                    var text = reader.ReadToEnd().Replace("\r\n", "\n");
                    File.WriteAllText(destination, text, new UTF8Encoding(false));
                }
            }
        }

        internal static bool WslAvailable()
        {
            try
            {
                var r = RunProcess("wsl.exe", "-l -q", null, 15000);
                return r.ExitCode == 0 && !string.IsNullOrEmpty(r.Output.Trim());
            }
            catch { return false; }
        }

        internal static void InstallWsl(Action<string> log, Action<string> warn)
        {
            var linux = ToWslPath(WslInstaller);
            var r1 = RunProcess("wsl.exe", "-u root -e bash " + linux + " enable-root", "utf-8", 60000);
            if (r1.ExitCode != 0) throw new InvalidOperationException("WSL enable-root 失败: " + r1.Error.Trim());
            log("[OK]   WSL 拦截(root)  ->  " + FirstLine(r1.Output));

            var r2 = RunProcess("wsl.exe", "-e bash " + linux + " enable-user", "utf-8", 60000);
            if (r2.ExitCode != 0) throw new InvalidOperationException("WSL enable-user 失败: " + r2.Error.Trim());
            log("[OK]   WSL 拦截(user)  ->  " + FirstLine(r2.Output));
        }

        internal static void UninstallWsl(Action<string> log, Action<string> warn)
        {
            var linux = ToWslPath(WslInstaller);
            var r1 = RunProcess("wsl.exe", "-u root -e bash " + linux + " disable-root", "utf-8", 60000);
            if (r1.ExitCode != 0) throw new InvalidOperationException("WSL disable-root 失败: " + r1.Error.Trim());
            log("[OK]   WSL 拦截(root)  ->  " + FirstLine(r1.Output));

            var r2 = RunProcess("wsl.exe", "-e bash " + linux + " disable-user", "utf-8", 60000);
            if (r2.ExitCode != 0) throw new InvalidOperationException("WSL disable-user 失败: " + r2.Error.Trim());
            log("[OK]   WSL 拦截(user)  ->  " + FirstLine(r2.Output));
        }

        /// <summary>Reads the WSL side by asking the installed script; returns "on", "off" or "unknown".</summary>
        internal static string WslState()
        {
            try
            {
                if (!File.Exists(WslInstaller)) return "unknown";
                var linux = ToWslPath(WslInstaller);
                var r = RunProcess("wsl.exe", "-e bash " + linux + " status", "utf-8", 20000);
                if (r.ExitCode != 0) return "unknown";
                return r.Output.IndexOf("flag:      ON", StringComparison.Ordinal) >= 0 ? "on" : "off";
            }
            catch { return "unknown"; }
        }

        // ---------------------------------------------------------------- helpers

        internal static string ToWslPath(string winPath)
        {
            var full = Path.GetFullPath(winPath);
            if (full.Length >= 2 && full[1] == ':')
            {
                var drive = char.ToLowerInvariant(full[0]);
                var rest = full.Substring(2).Replace('\\', '/');
                return "/mnt/" + drive + rest;
            }
            return full.Replace('\\', '/');
        }

        private struct ProcResult
        {
            internal int ExitCode;
            internal string Output;
            internal string Error;
        }

        private static ProcResult RunProcess(string file, string args, string encoding, int timeoutMs)
        {
            var psi = new ProcessStartInfo(file, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            if (!string.IsNullOrEmpty(encoding)) psi.StandardOutputEncoding = Encoding.UTF8;

            using (var p = Process.Start(psi))
            {
                var outputTask = p.StandardOutput.ReadToEndAsync();
                var errorTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    throw new TimeoutException(file + " 超时（" + timeoutMs + " ms）");
                }
                return new ProcResult
                {
                    ExitCode = p.ExitCode,
                    Output = outputTask.Result ?? "",
                    Error = errorTask.Result ?? ""
                };
            }
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "(ok)";
            var line = text.Replace("\r", "").Split('\n')[0].Trim();
            return line.Length == 0 ? "(ok)" : line;
        }
    }
}
