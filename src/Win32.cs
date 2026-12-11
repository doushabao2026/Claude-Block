using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ClaudeBlock
{
    /// <summary>
    /// Thin P/Invoke layer: console plumbing plus the two Win32 calls the guard needs.
    ///
    /// The exe is a console-subsystem binary so that `Claude-Block.exe status` from cmd or
    /// pwsh writes straight to that terminal. Started by Explorer (double click) Windows
    /// hands it a brand new console instead, which is detected by counting the processes
    /// attached to it, and that console is released before the window appears.
    /// </summary>
    internal static class Win32
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetConsoleProcessList(IntPtr lpdwProcessList, uint dwProcessCount);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool FreeConsole();

        [DllImport("kernel32.dll")]
        private static extern uint GetConsoleOutputCP();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam,
            string lParam, uint flags, uint timeout, out IntPtr result);

        internal const uint WM_SETTINGCHANGE = 0x001A;
        internal const uint SMTO_ABORTIFHUNG = 0x0002;
        internal const uint MB_ICONWARNING = 0x00000030u;
        internal const uint MB_SETFOREGROUND = 0x00010000u;
        internal const uint MB_TOPMOST = 0x00040000u;

        /// <summary>
        /// True when Windows created this console for us alone, i.e. nobody typed the command
        /// (Explorer double click). A shell-hosted run shares the console with at least the
        /// shell itself, so the count is 2 or more.
        /// </summary>
        internal static bool IsStandaloneConsole()
        {
            var buffer = Marshal.AllocHGlobal(sizeof(uint) * 16);
            uint attached;
            try
            {
                attached = GetConsoleProcessList(buffer, 16);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return attached <= 1;
        }

        /// <summary>Switches the console to UTF-8 for the duration of the run; returns the old code page.</summary>
        internal static int UseUtf8Console()
        {
            int previous = 0;
            try { previous = unchecked((int)GetConsoleOutputCP()); } catch { }
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
            return previous;
        }

        internal static void RestoreConsole(int codePage)
        {
            if (codePage <= 0) return;
            try { Console.OutputEncoding = Encoding.GetEncoding(codePage); } catch { }
        }

        /// <summary>Tells running shells/apps that the environment block changed.</summary>
        internal static void BroadcastSettingChange()
        {
            IntPtr unused;
            SendMessageTimeout(new IntPtr(0xffff), WM_SETTINGCHANGE, IntPtr.Zero, "Environment",
                SMTO_ABORTIFHUNG, 5000, out unused);
        }
    }
}
