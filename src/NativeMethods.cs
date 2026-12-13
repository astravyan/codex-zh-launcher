using System;
using System.Runtime.InteropServices;
using System.Text;

namespace CodexZhLauncher
{
    internal static class NativeMethods
    {
        private const int ProcessQueryLimitedInformation = 0x1000;
        private const uint MessageBoxIconError = 0x00000010;
        private const uint MessageBoxTopmost = 0x00040000;
        private const uint MessageBoxSetForeground = 0x00010000;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GetConsoleWindow();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int access, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder buffer, ref int size);

        public static void ShowError(string text, string caption)
        {
            try
            {
                MessageBoxW(IntPtr.Zero, text ?? String.Empty, caption ?? String.Empty,
                    MessageBoxIconError | MessageBoxTopmost | MessageBoxSetForeground);
            }
            catch { }
        }

        public static string TryGetExecutablePath(int processId)
        {
            IntPtr handle = IntPtr.Zero;
            try
            {
                handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
                if (handle == IntPtr.Zero) return null;
                var buffer = new StringBuilder(2048);
                var size = buffer.Capacity;
                if (!QueryFullProcessImageNameW(handle, 0, buffer, ref size)) return null;
                return size > 0 ? buffer.ToString(0, size) : null;
            }
            catch { return null; }
            finally { if (handle != IntPtr.Zero) { try { CloseHandle(handle); } catch { } } }
        }
    }
}
