using System;
using System.Runtime.InteropServices;

namespace SplashAddon
{
    /// <summary>A game process that is stopped until this object is disposed.</summary>
    internal class PausedGame : IDisposable
    {
        private const uint PROCESS_SUSPEND_RESUME = 0x0800;

        private IntPtr process;

        private PausedGame(IntPtr process)
        {
            this.process = process;
        }

        /// <summary>Null when Windows does not allow it, such as for a game with anti-cheat protection.</summary>
        public static PausedGame Pause(int processId)
        {
            var handle = OpenProcess(PROCESS_SUSPEND_RESUME, false, processId);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            if (NtSuspendProcess(handle) >= 0)
            {
                return new PausedGame(handle);
            }

            CloseHandle(handle);
            return null;
        }

        public void Dispose()
        {
            if (process != IntPtr.Zero)
            {
                NtResumeProcess(process);
                CloseHandle(process);
                process = IntPtr.Zero;
            }
        }

        [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr process);
        [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr process);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
