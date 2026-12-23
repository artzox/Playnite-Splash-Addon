using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;

namespace SplashAddon
{
    /// <summary>Switches between the running game and Playnite with the PS / Guide button.</summary>
    public partial class SplashAddonPlugin
    {
        // Playnite's own "Guide button focuses Playnite" option answers to the same press, so the switch has to outlast it.
        private const int HoldFocusMs = 700;

        // Nothing competes on the way to Playnite, and its menu should respond quickly.
        private const int HoldPlayniteFocusMs = 200;

        // An old game in exclusive fullscreen mode takes a few seconds to change the screen resolution back.
        private const int ReturnTimeoutMs = 5000;
        private const int ReturnRetryMs = 600;

        // Such a game also has to finish leaving fullscreen mode before it is paused.
        private const int PauseDelayMs = 1500;
        private const uint AnswerTimeoutMs = 2000;
        private const double SplashPressSeconds = 2;
        private static readonly int OwnProcessId = Process.GetCurrentProcess().Id;

        private class RunningGame
        {
            public Guid Id;
            public string Name;
            public GameWindowWatcher Finder;
            /// <summary>The game's window that was in front when Playnite was last brought up.</summary>
            public IntPtr LastWindow;
            /// <summary>Playnite considers the game closed, but a launcher may have left it running.</summary>
            public bool HasEnded;
        }

        private readonly object _runningLock = new object();
        private readonly List<RunningGame> _running = new List<RunningGame>();
        private GuideButtonReader _guideReader;
        private DispatcherTimer _controllerTimer;
        private bool _dialogLostFocus;
        private long _splashDismissedAt = DateTime.MinValue.Ticks;

        // Only used on the reader's thread.
        private bool _pressWantsPlaynite;
        private IntPtr _pressForeground;
        private IntPtr _lastOtherWindow;

        private readonly object _pauseLock = new object();
        private PausedGame _pausedGame;
        private IntPtr _windowToPause;
        private DateTime _pauseAt;

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            _controllerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _controllerTimer.Tick += (s, e) =>
            {
                ChooseController();
                KeepDialogUsable();
            };
            _controllerTimer.Start();
            if (PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Fullscreen)
            {
                TouchKeyboard.Register(() => _settings.TouchKeyboard, _screenSaverKeeper.ReportInput, message => Logger.Info(message));
            }

            if (ReadsWithoutGame)
            {
                StartGuideReader();
            }
        }

        /// <summary>
        /// Playnite can miss that a controller was reconnected, and then does without it until it restarts. So in
        /// Fullscreen mode, the controller is read all the time, to be passed on when Playnite has none.
        /// </summary>
        private bool ReadsWithoutGame =>
            _settings.SwitchWithGuideButton
            && _settings.ChooseController
            && PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Fullscreen;

        private void ChooseController()
        {
            if (!_settings.SwitchWithGuideButton || !_settings.ChooseController)
            {
                return;
            }

            try
            {
                ControllerChooser.Apply().ForEach(change => Logger.Info(change));
            }
            catch (InvalidOperationException)
            {
                // A controller was connected or removed at this moment. The next tick tries again.
            }
            catch (Exception e)
            {
                Logger.Error(e, "Choosing the controller for Playnite failed");
                _controllerTimer.Stop();
            }
        }

        private void KeepDialogUsable()
        {
            if (PlayniteApi.ApplicationInfo.Mode != ApplicationMode.Fullscreen || !IsPlayniteInFront())
            {
                _dialogLostFocus = false;
                return;
            }

            var dialog = DialogFocus.FindOpenDialog(FindPlayniteWindow(), _splashWindow);
            if (dialog == null || DialogFocus.HasFocus(dialog))
            {
                _dialogLostFocus = false;
                return;
            }

            // Wait for one more tick, because a dialog that is just opening or closing has no focus either.
            if (_dialogLostFocus)
            {
                DialogFocus.Focus(dialog);
                Logger.Info($"{dialog.GetType().Name} was open without the focus, corrected");
            }

            _dialogLostFocus = !_dialogLostFocus;
        }

        private void AddRunningGame(Game game, GameWindowWatcher finder)
        {
            lock (_runningLock)
            {
                _running.RemoveAll(g => g.Id == game.Id);
                _running.Insert(0, new RunningGame { Id = game.Id, Name = game.Name, Finder = finder });
            }

            if (_settings.SwitchWithGuideButton)
            {
                StartGuideReader();
            }
        }

        private void StartGuideReader()
        {
            if (_guideReader != null)
            {
                return;
            }

            var feeder = new PlayniteFeeder(message => Logger.Info(message));
            var guard = new ActivityGuard(Application.Current.Dispatcher, message => Logger.Info(message));
            var activity = new ControllerActivity();
            _guideReader = new GuideButtonReader(
                _settings.SwitchKey,
                OnGuideDown,
                OnGuideTap,
                state => OnControllerState(feeder, guard, activity, state),
                message => Logger.Info(message));
            _guideReader.Start();
        }

        private void RemoveRunningGame(Game game)
        {
            lock (_runningLock)
            {
                foreach (var entry in _running.Where(g => g.Id == game.Id))
                {
                    entry.HasEnded = true;
                }
            }

            StopReadingWithoutGame();
        }

        private void StopReadingWithoutGame()
        {
            if (DropClosedGames())
            {
                return;
            }

            ResumeGame();
            if (!ReadsWithoutGame)
            {
                StopGuideReader();
            }
        }

        /// <summary>Forgets games that have ended and have no window left. False when no game remains.</summary>
        private bool DropClosedGames()
        {
            lock (_runningLock)
            {
                _running.RemoveAll(g => g.HasEnded && g.Finder.FindGameWindows().Count == 0);
                return _running.Count > 0;
            }
        }

        private void StopGuideReader()
        {
            _guideReader?.Stop();
            _guideReader = null;
            ResumeGame();
        }

        private void OnControllerState(PlayniteFeeder feeder, ActivityGuard guard, ControllerActivity activity, PadState? state)
        {
            if (state.HasValue && activity.IsUsed(state.Value))
            {
                _screenSaverKeeper.ReportInput();
            }

            var isPlayniteInFront = IsPlayniteInFront();
            if (!isPlayniteInFront)
            {
                // The user went back to the game in another way, such as with the mouse or from the theme.
                ResumeGame();
            }

            PauseWhenDue();
            if (_splashWindow == null)
            {
                // Behind the splash, Playnite has to keep ignoring the controller.
                guard.Update(IsPlayniteInFront);
            }

            feeder.Update(_settings.ChooseController && _splashWindow == null ? state : null, isPlayniteInFront);
        }

        private void PauseGameSoon(IntPtr window)
        {
            if (!_settings.PauseGameInPlaynite || window == IntPtr.Zero)
            {
                return;
            }

            lock (_pauseLock)
            {
                _windowToPause = window;
                _pauseAt = DateTime.UtcNow.AddMilliseconds(PauseDelayMs);
            }
        }

        private void PauseWhenDue()
        {
            lock (_pauseLock)
            {
                var window = _windowToPause;
                if (window == IntPtr.Zero || DateTime.UtcNow < _pauseAt)
                {
                    return;
                }

                _windowToPause = IntPtr.Zero;
                if (_pausedGame != null || !NativeMethods.IsWindow(window))
                {
                    return;
                }

                if (NativeMethods.IsIconic(window))
                {
                    // A game in exclusive fullscreen mode. Stopping it can keep it from coming back.
                    Logger.Info("Game not paused, because it minimized itself");
                    return;
                }

                _pausedGame = PausedGame.Pause(GameWindowWatcher.WindowProcess(window));
                Logger.Info(_pausedGame == null ? "Windows does not allow pausing the game" : "Game paused");
            }
        }

        private void ResumeGame()
        {
            lock (_pauseLock)
            {
                _windowToPause = IntPtr.Zero;
                if (_pausedGame != null)
                {
                    _pausedGame.Dispose();
                    _pausedGame = null;
                    Logger.Info("Game resumed");
                }
            }
        }

        /// <summary>Remembers what was on screen before any program reacts to the button.</summary>
        private void OnGuideDown()
        {
            _pressForeground = GameWindowWatcher.ForegroundRoot();
            var splashShowing = _splashWindow != null
                || (DateTime.UtcNow - new DateTime(Interlocked.Read(ref _splashDismissedAt))).TotalSeconds < SplashPressSeconds;

            // During the splash, the button means the user wants Playnite.
            _pressWantsPlaynite = splashShowing || !IsPlaynite(_pressForeground);
        }

        private void OnGuideTap()
        {
            if (!DropClosedGames())
            {
                Application.Current.Dispatcher.BeginInvoke(new Action(StopReadingWithoutGame));
                return;
            }

            if (_pressWantsPlaynite)
            {
                SwitchToPlaynite();
            }
            else
            {
                SwitchToGame();
            }
        }

        private void SwitchToPlaynite()
        {
            var gameWindow = RememberWindow(_pressForeground);
            var window = IntPtr.Zero;
            Application.Current.Dispatcher.Invoke(() =>
            {
                StopWatching();
                CloseSplash();
                window = RestorePlayniteWindow();
            });

            if (window != IntPtr.Zero)
            {
                var switched = HoldFocus(IsPlaynite, () => GameWindowWatcher.Activate(window), HoldPlayniteFocusMs);
                Application.Current.Dispatcher.Invoke(FocusPlaynite);
                Logger.Info("PS / Guide button: to Playnite" + (switched ? "" : ", but Windows refused the switch"));

                // Not at once, because the game has to react to losing the focus.
                if (switched)
                {
                    PauseGameSoon(gameWindow);
                }
            }
        }

        private void SwitchToGame()
        {
            ResumeGame();
            var window = FindWindowToReturnTo();
            if (window == IntPtr.Zero)
            {
                Logger.Info("PS / Guide button: no game window found to switch to");
                return;
            }

            // A game that was paused may only now learn that it lost the focus, and would minimize itself after the switch.
            var answers = NativeMethods.Answers(window, AnswerTimeoutMs);
            var switched = ReturnTo(window);
            Logger.Info("PS / Guide button: to the game" + (switched ? "" : ", but it did not stay in front. In front: " + Describe(GameWindowWatcher.ForegroundRoot())
                + ". Game window: " + Describe(window) + (answers ? "" : ", not responding")));
        }

        /// <summary>Brings a game to the front, until it has stayed there for a moment or the time is up.</summary>
        private static bool ReturnTo(IntPtr window)
        {
            var process = GameWindowWatcher.WindowProcess(window);
            var clock = Stopwatch.StartNew();
            var inFrontSince = -1L;
            var nextTry = 0L;
            while (clock.ElapsedMilliseconds < ReturnTimeoutMs)
            {
                var foreground = GameWindowWatcher.ForegroundRoot();
                var isInFront = foreground != IntPtr.Zero
                    && (foreground == window || GameWindowWatcher.WindowProcess(foreground) == process);
                if (isInFront)
                {
                    inFrontSince = inFrontSince < 0 ? clock.ElapsedMilliseconds : inFrontSince;
                    if (clock.ElapsedMilliseconds - inFrontSince >= HoldFocusMs)
                    {
                        return true;
                    }
                }
                else
                {
                    inFrontSince = -1;
                    if (!NativeMethods.IsWindow(window))
                    {
                        return false;
                    }

                    if (clock.ElapsedMilliseconds >= nextTry)
                    {
                        GameWindowWatcher.Activate(window);
                        nextTry = clock.ElapsedMilliseconds + ReturnRetryMs;
                    }
                }

                Thread.Sleep(50);
            }

            return false;
        }

        private static string Describe(IntPtr window)
        {
            if (!NativeMethods.IsWindow(window))
            {
                return "none";
            }

            var path = NativeMethods.ProcessPath(GameWindowWatcher.WindowProcess(window));
            return System.IO.Path.GetFileName(path) + (NativeMethods.IsIconic(window) ? " (minimized)" : "");
        }

        /// <summary>Returns the window when it belongs to a running game, otherwise zero.</summary>
        private IntPtr RememberWindow(IntPtr window)
        {
            if (window == IntPtr.Zero || IsPlaynite(window))
            {
                return IntPtr.Zero;
            }

            lock (_runningLock)
            {
                var game = _running.FirstOrDefault(g => g.Finder.FindGameWindows().Contains(window));
                if (game != null)
                {
                    game.LastWindow = window;
                    _running.Remove(game);
                    _running.Insert(0, game);
                    return window;
                }

                if (!NativeMethods.IsShellWindow(window))
                {
                    _lastOtherWindow = window;
                }

                return IntPtr.Zero;
            }
        }

        private IntPtr FindWindowToReturnTo()
        {
            lock (_runningLock)
            {
                foreach (var game in _running)
                {
                    var windows = game.Finder.FindGameWindows();
                    if (windows.Count > 0)
                    {
                        return windows.Contains(game.LastWindow) ? game.LastWindow : windows[0];
                    }
                }
            }

            // The game cannot be recognised, so go back to where the user came from.
            return NativeMethods.IsWindow(_lastOtherWindow) && NativeMethods.IsWindowVisible(_lastOtherWindow)
                ? _lastOtherWindow
                : IntPtr.Zero;
        }

        /// <summary>Activates a window and does so again when another program takes the focus back right away.</summary>
        private static bool HoldFocus(Func<IntPtr, bool> isInFront, Func<bool> activate, int holdMs)
        {
            var clock = Stopwatch.StartNew();
            activate();
            while (clock.ElapsedMilliseconds < holdMs)
            {
                Thread.Sleep(50);
                if (!isInFront(GameWindowWatcher.ForegroundRoot()))
                {
                    activate();
                }
            }

            return isInFront(GameWindowWatcher.ForegroundRoot());
        }

        private static bool IsPlayniteInFront()
        {
            return IsPlaynite(GameWindowWatcher.ForegroundRoot());
        }

        private static bool IsPlaynite(IntPtr window)
        {
            return window != IntPtr.Zero && GameWindowWatcher.WindowProcess(window) == OwnProcessId;
        }

        /// <summary>Playnite ignores the controller while none of its windows has the keyboard focus.</summary>
        private void FocusPlaynite()
        {
            var dialog = DialogFocus.FindOpenDialog(FindPlayniteWindow(), _splashWindow);
            if (dialog != null)
            {
                if (!DialogFocus.HasFocus(dialog) && IsPlayniteInFront())
                {
                    DialogFocus.Focus(dialog);
                }

                return;
            }

            if (Keyboard.PrimaryDevice.ActiveSource == null && IsPlaynite(GameWindowWatcher.ForegroundRoot()))
            {
                var window = FindPlayniteWindow();
                window?.Activate();
                window?.Focus();
            }
        }

        private static Window FindPlayniteWindow()
        {
            return Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.GetType().Name == "MainWindow")
                ?? Application.Current.MainWindow;
        }

        /// <summary>Makes Playnite's window visible, the way Playnite does it itself.</summary>
        private IntPtr RestorePlayniteWindow()
        {
            var window = FindPlayniteWindow();
            if (window == null)
            {
                return IntPtr.Zero;
            }

            // An open menu has to get the focus instead of the window it blocks.
            var dialog = DialogFocus.FindOpenDialog(window, _splashWindow);
            if (dialog != null && window.WindowState != WindowState.Minimized && window.IsVisible)
            {
                return new WindowInteropHelper(dialog).Handle;
            }

            var isFullscreen = window.GetType().FullName.Contains("Fullscreen");
            if (window.WindowState == WindowState.Minimized || !window.IsVisible)
            {
                // Without this, a minimized fullscreen window comes back black.
                window.Show();
                window.WindowState = WindowState.Normal;
            }
            else if (isFullscreen)
            {
                window.WindowState = WindowState.Normal;
            }

            return new WindowInteropHelper(dialog ?? window).Handle;
        }
    }
}
