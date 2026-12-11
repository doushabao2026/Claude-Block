using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace ClaudeBlock
{
    internal static class Program
    {
        [STAThread]
        internal static int Main(string[] args)
        {
            bool standalone = Win32.IsStandaloneConsole();

            // 1) Invoked by Windows through the IFEO entry: refuse and explain.
            if (args.Length >= 1 && string.Equals(args[0], "--ifego", StringComparison.OrdinalIgnoreCase))
                return GuardMode(args.Length > 1 ? args[1] : "claude.exe", standalone);

            string logPath = null;
            string cmd = null;
            bool restartBrowser = true;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--log", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    logPath = args[++i];
                    continue;
                }
                if (string.Equals(args[i], "--keep-browser", StringComparison.OrdinalIgnoreCase))
                {
                    restartBrowser = false;
                    continue;
                }
                if (cmd == null) cmd = args[i].ToLowerInvariant();
            }

            // Elevated child: it reports through --log, so drop the console window early.
            if (logPath != null) Win32.FreeConsole();

            // 2) No argument from Explorer -> GUI. No argument from a terminal -> status.
            if (cmd == null)
            {
                if (standalone) return RunGui();
                cmd = "status";
            }
            if (cmd == "gui") return RunGui();

            int previousCodePage = Win32.UseUtf8Console();
            try
            {
                return Dispatch(cmd, logPath, restartBrowser);
            }
            finally
            {
                Win32.RestoreConsole(previousCodePage);
            }
        }

        private static int RunGui()
        {
            Win32.FreeConsole();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static int Dispatch(string cmd, string logPath, bool restartBrowser)
        {
            switch (cmd)
            {
                case "status":
                    return PrintStatus(logPath);

                case "version":
                case "--version":
                case "-v":
                    Console.WriteLine("Claude-Block " + Engine.Version);
                    return 0;

                case "help":
                case "--help":
                case "-h":
                case "/?":
                    PrintHelp();
                    return 0;

                case "cn":
                case "us":
                case "block":
                case "unblock":
                    return RunAction(cmd, logPath, restartBrowser);

                default:
                    Console.Error.WriteLine("未知命令: " + cmd);
                    Console.Error.WriteLine();
                    PrintHelp();
                    return 2;
            }
        }

        // ---------------------------------------------------------------- guard mode

        private static int GuardMode(string target, bool standalone)
        {
            if (standalone)
            {
                Win32.FreeConsole();
                var body = "当前身份是「中国」。\r\n\r\n"
                           + "Claude Desktop 和 claude 命令在这个身份下被禁用。\r\n\r\n"
                           + "要使用时请把身份切到「美国」。\r\n\r\n"
                           + "(" + target + ")";
                Win32.MessageBoxW(IntPtr.Zero, body, "中国模式 · Claude 已被禁用",
                    Win32.MB_ICONWARNING | Win32.MB_SETFOREGROUND | Win32.MB_TOPMOST);
                return 1;
            }

            int previousCodePage = Win32.UseUtf8Console();
            try
            {
                Console.Error.WriteLine("[中国模式] Claude 已被禁用：" + target);
                Console.Error.WriteLine("要使用时请把身份切到「美国」（Claude-Block → 切到美国）。");
            }
            finally
            {
                Win32.RestoreConsole(previousCodePage);
            }
            return 1;
        }

        // ---------------------------------------------------------------- commands

        private static int PrintStatus(string logPath)
        {
            var lines = Engine.StatusLines(Engine.ReadStatus());
            foreach (var l in lines) Console.WriteLine(l);
            if (!string.IsNullOrEmpty(logPath)) Engine.WriteLogFile(logPath, lines);
            return 0;
        }

        private static int RunAction(string cmd, string logPath, bool restartBrowser)
        {
            List<string> lines;
            int exit;

            if (Engine.IsAdmin())
            {
                var r = Engine.Execute(cmd, restartBrowser);
                lines = r.Lines;
                exit = r.Failed ? 1 : 0;
            }
            else
            {
                var elevated = Engine.RunElevated(cmd, restartBrowser);
                lines = elevated.Lines;
                exit = elevated.ExitCode;
            }

            foreach (var l in lines) Console.WriteLine(l);
            if (!string.IsNullOrEmpty(logPath)) Engine.WriteLogFile(logPath, lines);
            return exit;
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Claude-Block " + Engine.Version);
            Console.WriteLine("区域身份 + Claude 封锁（Windows IFEO / WSL wrapper）");
            Console.WriteLine();
            Console.WriteLine("用法:");
            Console.WriteLine("  Claude-Block.exe              打开图形界面");
            Console.WriteLine("  Claude-Block.exe cn           切到中国身份 + 封锁 Claude");
            Console.WriteLine("  Claude-Block.exe us           切到美国身份 + 解除封锁");
            Console.WriteLine("  Claude-Block.exe block        只封锁 Claude（不动时区/地区）");
            Console.WriteLine("  Claude-Block.exe unblock      只解除封锁");
            Console.WriteLine("  Claude-Block.exe status       查看当前状态");
            Console.WriteLine("  Claude-Block.exe version      版本号");
            Console.WriteLine();
            Console.WriteLine("需要管理员的操作会自动弹 UAC。");
        }
    }
}
