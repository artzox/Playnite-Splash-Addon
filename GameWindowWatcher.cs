using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SplashAddon
{
    public class WatchOptions
    {
        public int ProcessId;
        public string InstallDirectory;
        /// <summary>Extra program names whose windows are never the game.</summary>
        public IEnumerable<string> IgnoredProcesses;
        /// <summary>How long to wait for the game's window.</summary>
        public int TimeoutSeconds = 120;
        /// <summary>How long a window has to exist before it is brought forward.</summary>
        public int SettleMs = 700;
        /// <summary>For this long after the switch, focus that falls back to Playnite is returned to the game.</summary>
        public int GuardSeconds = 8;
    }

    /// <summary>
    /// Waits for the window of a started game and gives it focus. Runs inside Playnite, whose splash
    /// screen is the foreground window, so Windows allows this process to hand the foreground over.
    /// </summary>
    public class GameWindowWatcher
    {
        private const int PollMs = 200;
        private const int MinWidth = 320;
        private const int MinHeight = 200;

        // Store clients can be children of the started process, but are never the game.
        private readonly HashSet<string> ignoredProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "GalaxyClient",
            "GalaxyClient Helper", "EADesktop", "Origin", "upc", "UbisoftConnect", "UplayWebCore", "Battle.net",
            "RiotClientServices", "RiotClientUx", "XboxPcApp", "explorer", "conhost", "cmd", "powershell",
            "UnityCrashHandler64", "UnityCrashHandler32", "CrashReportClient"
        };

        private readonly int ownProcessId = Process.GetCurrentProcess().Id;
        private readonly WatchOptions options;
        private readonly string installPrefix;
        private readonly Action<string> log;
        private readonly Action onSwitched;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly Dictionary<int, string> pathCache = new Dictionary<int, string>();
        private readonly HashSet<int> tree = new HashSet<int>();

        public GameWindowWatcher(WatchOptions options, Action<string> log, Action onSwitched)
        {
            this.options = options;
            ignoredProcesses.UnionWith(options.IgnoredProcesses ?? new string[0]);
            this.log = log;
            this.onSwitched = onSwitched;
            installPrefix = NormalizeDirectory(options.InstallDirectory);
            if (options.ProcessId > 0)
            {
                tree.Add(options.ProcessId);
            }
        }

        public Task Start()
        {
            return Task.Run(() =>
            {
                try
                {
                    Run(cancellation.Token);
                }
                catch (Exception e)
                {
                    log("Watcher failed: " + e);
                }
            });
        }

        public void Cancel()
        {
            cancellation.Cancel();
        }

        private void Run(CancellationToken token)
        {
            var clock = Stopwatch.StartNew();
            var firstSeen = new Dictionary<IntPtr, long>();
            var handled = new HashSet<IntPtr>();
            long lastSwitch = -1;
            var failures = 0;

            while (!token.IsCancellationRequested && clock.ElapsedMilliseconds < options.TimeoutSeconds * 1000L)
            {
                var windows = FindGameWindows();
                foreach (var window in windows)
                {
                    if (!firstSeen.ContainsKey(window))
                    {
                        firstSeen[window] = clock.ElapsedMilliseconds;
                    }
                }

                var foreground = ForegroundRoot();
                var target = windows.Find(w => clock.ElapsedMilliseconds - firstSeen[w] >= options.SettleMs);
                var gameInFront = foreground != IntPtr.Zero && windows.Contains(foreground);

                // The game's own launcher can stay open in front of the larger window it just started.
                var hiddenByLauncher = gameInFront && target != IntPtr.Zero && !handled.Contains(target)
                    && handled.Contains(foreground) && Area(target) > Area(foreground);

                if (gameInFront && !hiddenByLauncher)
                {
                    // The game has focus, either from us or on its own.
                    if (handled.Add(foreground))
                    {
                        log("Game window has focus after " + clock.ElapsedMilliseconds + " ms");
                        lastSwitch = clock.ElapsedMilliseconds;
                        failures = 0;
                        onSwitched();
                    }
                }
                else
                {
                    if (target != IntPtr.Zero
                        && (hiddenByLauncher || ShouldSwitch(target, foreground, handled, lastSwitch, clock.ElapsedMilliseconds)))
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        if (!Activate(target) && ++failures % 10 == 1)
                        {
                            log("Windows refused the switch, retrying");
                        }
                    }
                }

                token.WaitHandle.WaitOne(PollMs);
            }

            if (lastSwitch < 0 && !token.IsCancellationRequested)
            {
                log("No game window found within " + options.TimeoutSeconds + " s");
            }
        }

        private bool ShouldSwitch(IntPtr target, IntPtr foreground, HashSet<IntPtr> handled, long lastSwitch, long now)
        {
            if (lastSwitch < 0)
            {
                return true;
            }

            // After the first switch, only take focus from Playnite. Another program in front is the user's choice.
            if (foreground != IntPtr.Zero && WindowProcess(foreground) != ownProcessId)
            {
                return false;
            }

            // A window not seen in front before is the real game following its own launcher.
            return !handled.Contains(target) || now - lastSwitch < options.GuardSeconds * 1000L;
        }

        /// <summary>Windows of the game, largest first.</summary>
        public List<IntPtr> FindGameWindows()
        {
            // Called from the watcher's thread and, for the PS / Guide button, from others.
            lock (tree)
            {
                return FindGameWindowsLocked();
            }
        }

        private List<IntPtr> FindGameWindowsLocked()
        {
            var parents = NativeMethods.ParentMap();
            ExtendTree(parents);

            var found = new List<KeyValuePair<IntPtr, long>>();
            NativeMethods.EnumWindows((hWnd, _) =>
            {
                if (IsCandidate(hWnd, out var area) && IsGameProcess(WindowProcess(hWnd)))
                {
                    found.Add(new KeyValuePair<IntPtr, long>(hWnd, area));
                }

                return true;
            }, IntPtr.Zero);

            found.Sort((a, b) => b.Value.CompareTo(a.Value));
            return found.ConvertAll(a => a.Key);
        }

        private void ExtendTree(Dictionary<int, int> parents)
        {
            // Ids are kept after a process exits, so a game stays matched when its starter closes itself.
            var added = tree.Count > 0;
            while (added)
            {
                added = false;
                foreach (var pair in parents)
                {
                    if (pair.Key != ownProcessId && tree.Contains(pair.Value) && tree.Add(pair.Key))
                    {
                        added = true;
                    }
                }
            }
        }

        private static bool IsCandidate(IntPtr hWnd, out long area)
        {
            area = 0;
            if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.GetWindow(hWnd, NativeMethods.GW_OWNER) != IntPtr.Zero)
            {
                return false;
            }

            var style = NativeMethods.GetWindowLong(hWnd, NativeMethods.GWL_EXSTYLE);
            if ((style & (NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE)) != 0 || NativeMethods.IsCloaked(hWnd))
            {
                return false;
            }

            if (NativeMethods.IsIconic(hWnd))
            {
                return true;
            }

            NativeMethods.GetWindowRect(hWnd, out var rect);
            area = Area(rect);
            return rect.Right - rect.Left >= MinWidth && rect.Bottom - rect.Top >= MinHeight;
        }

        private static long Area(IntPtr hWnd)
        {
            return !NativeMethods.IsIconic(hWnd) && NativeMethods.GetWindowRect(hWnd, out var rect) ? Area(rect) : 0;
        }

        private static long Area(NativeMethods.RECT rect)
        {
            return (long)(rect.Right - rect.Left) * (rect.Bottom - rect.Top);
        }

        private bool IsGameProcess(int pid)
        {
            if (pid <= 0 || pid == ownProcessId)
            {
                return false;
            }

            if (!pathCache.TryGetValue(pid, out var path))
            {
                path = NativeMethods.ProcessPath(pid);
                pathCache[pid] = path;
            }

            if (path.Length > 0 && ignoredProcesses.Contains(Path.GetFileNameWithoutExtension(path)))
            {
                return false;
            }

            return tree.Contains(pid)
                || (installPrefix != null && path.StartsWith(installPrefix, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Store games are drawn inside a frame owned by ApplicationFrameHost; the game owns the inner window.</summary>
        internal static int WindowProcess(IntPtr hWnd)
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (NativeMethods.ClassName(hWnd) == "ApplicationFrameWindow")
            {
                var framePid = pid;
                NativeMethods.EnumChildWindows(hWnd, (child, _) =>
                {
                    NativeMethods.GetWindowThreadProcessId(child, out var childPid);
                    if (childPid == framePid)
                    {
                        return true;
                    }

                    pid = childPid;
                    return false;
                }, IntPtr.Zero);
            }

            return (int)pid;
        }

        internal static IntPtr ForegroundRoot()
        {
            var foreground = NativeMethods.GetForegroundWindow();
            return foreground == IntPtr.Zero ? foreground : NativeMethods.GetAncestor(foreground, NativeMethods.GA_ROOT);
        }

        internal static bool Activate(IntPtr hWnd)
        {
            if (NativeMethods.IsIconic(hWnd))
            {
                NativeMethods.ShowWindowAsync(hWnd, NativeMethods.SW_RESTORE);
            }

            NativeMethods.SetForegroundWindow(hWnd);
            if (GotFocus(hWnd))
            {
                return true;
            }

            // Windows only lets the program that got the last input change the foreground, so send an input that does nothing.
            NativeMethods.SendEmptyInput();
            NativeMethods.SetForegroundWindow(hWnd);
            if (GotFocus(hWnd))
            {
                return true;
            }

            // Another program holds the foreground: borrow its input state. Never attach to a hung
            // window, that would freeze this thread along with it.
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero || NativeMethods.IsHungAppWindow(foreground) || NativeMethods.IsHungAppWindow(hWnd))
            {
                return false;
            }

            var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
            var ownThread = NativeMethods.GetCurrentThreadId();
            var attached = foregroundThread != ownThread && NativeMethods.AttachThreadInput(ownThread, foregroundThread, true);
            try
            {
                NativeMethods.BringWindowToTop(hWnd);
                NativeMethods.SetForegroundWindow(hWnd);
            }
            finally
            {
                if (attached)
                {
                    NativeMethods.AttachThreadInput(ownThread, foregroundThread, false);
                }
            }

            return GotFocus(hWnd);
        }

        /// <summary>The game processes its activation itself, so the change shows up with a short delay.</summary>
        private static bool GotFocus(IntPtr hWnd)
        {
            for (var i = 0; i < 10; i++)
            {
                if (ForegroundRoot() == hWnd)
                {
                    return true;
                }

                Thread.Sleep(20);
            }

            return false;
        }

        /// <summary>Null when the folder is missing or is a whole drive, which would match unrelated programs.</summary>
        private static string NormalizeDirectory(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                return null;
            }

            try
            {
                var full = Path.GetFullPath(directory).TrimEnd('\\', '/');
                return full.Length <= 3 ? null : full + "\\";
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
