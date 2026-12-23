// SplashAddon.cs
// Author: Artzox

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace SplashAddon
{
    public partial class SplashAddonPlugin : GenericPlugin
    {
        private const ulong MinSessionSecondsForCloseSplash = 15;
        private const double InputGraceSeconds = 0.75;
        private static readonly ILogger Logger = LogManager.GetLogger();
        private SplashAddonSettings _settings;
        private DateTime _gameStartTimestamp;

        // State of the current launch. Only used on the UI thread.
        private Window _splashWindow;
        private DispatcherTimer _splashTimer;
        private GameWindowWatcher _watcher;
        private Guid _launchedGameId;
        private bool _durationElapsed;
        private bool _gameReady;
        private DispatcherTimer _readyTimer;
        private DispatcherTimer _inputTimer;

        private readonly ScreenSaverKeeper _screenSaverKeeper;

        public override Guid Id { get; } = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");

        public SplashAddonPlugin(IPlayniteAPI api) : base(api)
        {
            _settings = LoadPluginSettings<SplashAddonSettings>() ?? new SplashAddonSettings();
            _screenSaverKeeper = new ScreenSaverKeeper(() => PlayniteApi.Addons.Plugins, message => Logger.Info(message));
            Properties = new GenericPluginProperties
            {
                HasSettings = true
            };
        }

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return _settings;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            var settingsView = new SplashAddonSettingsView();
            settingsView.DataContext = _settings;
            return settingsView;
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            StopWatching();
            StopGuideReader();
            _controllerTimer?.Stop();
            SavePluginSettings(_settings);
            base.OnApplicationStopped(args);
        }

        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            // Another game is being launched: the previous one must not take focus any more, and has to run to be closed.
            ResumeGame();
            StopWatching();
            CloseSplash();
            _launchedGameId = args.Game.Id;
            _durationElapsed = false;
            _gameReady = false;
            _gameStartTimestamp = DateTime.Now;

            // With UseGameStartedTimer, OnGameStarted starts the timer
            if (ShowSplashScreen(args.Game, true) && !_settings.UseGameStartedTimer)
            {
                StartDurationTimer(TimeSpan.FromSeconds(GetDuration(args.Game)));
            }
        }

        public override void OnGameStarted(OnGameStartedEventArgs args)
        {
            if (_settings.UseGameStartedTimer)
            {
                TimeSpan elapsed = DateTime.Now - _gameStartTimestamp;
                StartDurationTimer(TimeSpan.FromSeconds(GetDuration(args.Game)) - elapsed);
            }

            StartWatching(args.Game, args.StartedProcessId);
        }

        public override void OnGameStartupCancelled(OnGameStartupCancelledEventArgs args)
        {
            EndLaunch(args.Game);
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            EndLaunch(args.Game);
            RemoveRunningGame(args.Game);

            // Some launchers end at once while the real game keeps running, so a very short session is not a closed game.
            if (_settings.ShowSplashOnGameClose
                && args.ElapsedSeconds >= MinSessionSecondsForCloseSplash
                && !PlayniteApi.Database.Games.Any(g => g.Id != args.Game.Id && (g.IsLaunching || g.IsRunning))
                && ShowSplashScreen(args.Game, false))
            {
                StartTimer(TimeSpan.FromSeconds(Math.Max(_settings.CloseSplashDuration, 1)), CloseSplash);
            }
        }

        public override void OnControllerButtonStateChanged(OnControllerButtonStateChangedArgs args)
        {
            if (args.Button == ControllerInput.Guide && _guideReader != null)
            {
                _guideReader.PlayniteGuide = args.State == ControllerInputState.Pressed;
            }

            if (args.State != ControllerInputState.Pressed)
            {
                return;
            }

            _screenSaverKeeper.ReportInput();

            // The PS / Guide button means the user wants Playnite, so stop bringing the game to the front.
            if (args.Button == ControllerInput.Guide)
            {
                if (_splashWindow != null)
                {
                    Interlocked.Exchange(ref _splashDismissedAt, DateTime.UtcNow.Ticks);
                }

                StopWatching();
                CloseSplash();
            }
            else if (args.Button == ControllerInput.B)
            {
                CloseSplash();
            }
        }

        private void EndLaunch(Game game)
        {
            // When one game replaces another, the old one stops while the new splash is already showing.
            if (game.Id == _launchedGameId)
            {
                StopWatching();
                CloseSplash();
            }
        }

        private void StartWatching(Game game, int processId)
        {
            StopWatching();
            var options = new WatchOptions
            {
                ProcessId = processId,
                InstallDirectory = GetOwnFolder(game),
                IgnoredProcesses = _settings.IgnoredProcesses
            };

            GameWindowWatcher watcher = null;
            watcher = new GameWindowWatcher(
                options,
                message => Logger.Info(message),
                () => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (watcher == _watcher)
                    {
                        OnGameInFront();
                    }
                })));
            AddRunningGame(game, watcher);
            if (!IsAutoSwitchEnabled(game))
            {
                return;
            }

            Logger.Info($"Waiting for the window of {game.Name}, process {options.ProcessId}, folder {options.InstallDirectory}");
            _watcher = watcher;
            watcher.Start();
        }

        /// <summary>The game's install folder, or null when it also holds other games and so cannot identify this one.</summary>
        private string GetOwnFolder(Game game)
        {
            var folder = ExpandFolder(game);
            if (folder == null)
            {
                return null;
            }

            var isShared = PlayniteApi.Database.Games.Any(other =>
                other.Id != game.Id
                && !string.IsNullOrEmpty(other.InstallDirectory)
                && ExpandFolder(other)?.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase) == true);
            if (isShared)
            {
                Logger.Info($"{folder} also holds other games, so it is not used to find the window of {game.Name}");
            }

            return isShared ? null : folder;
        }

        private string ExpandFolder(Game game)
        {
            if (string.IsNullOrEmpty(game.InstallDirectory))
            {
                return null;
            }

            // Expanding variables is slow for a whole library, and most folders have none.
            var folder = game.InstallDirectory.Contains("{")
                ? PlayniteApi.ExpandGameVariables(game, game.InstallDirectory)
                : game.InstallDirectory;
            return string.IsNullOrWhiteSpace(folder) ? null : folder.Trim().Replace('/', '\\').TrimEnd('\\');
        }

        private void StopWatching()
        {
            _watcher?.Cancel();
            _watcher = null;
        }

        private bool IsAutoSwitchEnabled(Game game)
        {
            return _settings.AutoSwitchToGame
                && !_settings.NoAutoSwitchGameIds.Any(id => id.Trim() == game.Id.ToString());
        }

        /// <summary>
        /// The game has focus. The splash is topmost, so it still covers the game until it fades.
        /// Runs again for a later window, such as the real game following its launcher, which restarts the delay.
        /// </summary>
        private void OnGameInFront()
        {
            if (_splashWindow == null)
            {
                return;
            }

            if (_durationElapsed)
            {
                // The game arrived, so the limit on waiting for it no longer applies.
                _splashTimer?.Stop();
            }

            _gameReady = false;
            _readyTimer?.Stop();
            var game = PlayniteApi.Database.Games.Get(_launchedGameId);
            var delay = game == null ? 0 : _settings.GetGameReadyDelay(game.Id.ToString());
            if (delay <= 0)
            {
                OnGameReady();
                return;
            }

            _readyTimer = CreateTimer(TimeSpan.FromSeconds(delay), OnGameReady);
        }

        private void OnGameReady()
        {
            _gameReady = true;
            if (_durationElapsed || _settings.CloseSplashWhenGameReady)
            {
                CloseSplash();
            }
        }

        private void OnDurationElapsed(bool canWait)
        {
            _durationElapsed = true;
            if (_readyTimer?.IsEnabled == true)
            {
                // The game is in front and its delay is still running.
                return;
            }

            // Closing the splash before the game has focus makes Windows activate Playnite instead.
            if (canWait && !_gameReady && _settings.WaitForGameWindow && _settings.MaxExtraWaitSeconds > 0)
            {
                StartTimer(TimeSpan.FromSeconds(_settings.MaxExtraWaitSeconds), CloseSplash);
            }
            else
            {
                CloseSplash();
            }
        }

        private void StartDurationTimer(TimeSpan duration)
        {
            if (_splashWindow == null)
            {
                return;
            }

            var game = PlayniteApi.Database.Games.Get(_launchedGameId);
            var canWait = game != null && IsAutoSwitchEnabled(game);
            if (duration <= TimeSpan.Zero)
            {
                OnDurationElapsed(canWait);
            }
            else
            {
                StartTimer(duration, () => OnDurationElapsed(canWait));
            }
        }

        private void StartTimer(TimeSpan interval, Action action)
        {
            _splashTimer?.Stop();
            _splashTimer = CreateTimer(interval, action);
        }

        private static DispatcherTimer CreateTimer(TimeSpan interval, Action action)
        {
            var timer = new DispatcherTimer { Interval = interval };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                action();
            };
            timer.Start();
            return timer;
        }

        private void CloseSplash()
        {
            _splashTimer?.Stop();
            _splashTimer = null;
            _readyTimer?.Stop();
            _readyTimer = null;
            _inputTimer?.Stop();
            _inputTimer = null;
            var window = _splashWindow;
            _splashWindow = null;
            if (window == null)
            {
                return;
            }

            var fadeOut = new DoubleAnimation { To = 0, Duration = TimeSpan.FromSeconds(1) };
            fadeOut.Completed += (s, e) => window.Close();
            window.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        private int GetDuration(Game game)
        {
            int duration = _settings.GetDurationForGame(game.Id.ToString(), game.Platforms?.FirstOrDefault()?.Name ?? string.Empty);
            if (duration <= 0)
            {
                duration = _settings.SplashScreenDuration;
            }

            return Math.Max(duration, 1);
        }

        /// <summary>Shows the splash for a launch, or for a game that has just closed. False when the game is excluded.</summary>
        private bool ShowSplashScreen(Game game, bool isLaunch)
        {
            if (_settings.ExcludedGameIds.Any(id => id.Trim() == game.Id.ToString()))
            {
                return false;
            }

            string bgImagePath = game.BackgroundImage;
            string resolvedBgPath = null;
            if (!string.IsNullOrEmpty(bgImagePath))
            {
                try
                {
                    if (bgImagePath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedBgPath = bgImagePath;
                    }
                    else
                    {
                        // Use the IsPortable property to correctly determine the base path
                        string playniteDataDir;
                        if (PlayniteApi.Paths.IsPortable)
                        {
                            playniteDataDir = PlayniteApi.Paths.ApplicationPath;
                        }
                        else
                        {
                            playniteDataDir = PlayniteApi.Paths.ConfigurationPath;
                        }

                        if (!Path.IsPathRooted(bgImagePath))
                        {
                            resolvedBgPath = Path.Combine(playniteDataDir, "library", "files", bgImagePath);
                        }
                        else
                        {
                            resolvedBgPath = bgImagePath;
                        }

                        if (!File.Exists(resolvedBgPath))
                        {
                            resolvedBgPath = null;
                        }
                    }
                }
                catch { }
            }

            string logoPath = null;
            try
            {
                string extraMetadataDir = Path.Combine(PlayniteApi.Paths.ConfigurationPath, "ExtraMetadata", "Games", game.Id.ToString(), "Logo.png");
                if (File.Exists(extraMetadataDir))
                    logoPath = extraMetadataDir;
            }
            catch { }

            var splashWindow = new Window
            {
                Title = "SplashAddonSplashScreen",
                WindowStyle = WindowStyle.None,
                WindowState = WindowState.Maximized,
                Topmost = true,
                Background = Brushes.Black,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                // After a game closes, the splash appears at once to cover the desktop, and Playnite keeps the focus.
                ShowActivated = isLaunch,
                Opacity = isLaunch ? 0 : 1
            };
            var bgImage = new Image { Stretch = Stretch.UniformToFill };
            Image logoImage = null;
            if (!string.IsNullOrEmpty(logoPath))
            {
                logoImage = new Image
                {
                    Stretch = Stretch.Uniform,
                    Width = _settings.LogoSize,
                    Height = double.NaN, // Using NaN for auto-height
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(20, 0, 0, 20)
                };
            }
            var grid = new Grid();
            grid.Children.Add(bgImage);
            if (logoImage != null)
                grid.Children.Add(logoImage);
            splashWindow.Content = grid;
            if (isLaunch)
            {
                splashWindow.Loaded += (s, e) =>
                {
                    splashWindow.BeginAnimation(
                        UIElement.OpacityProperty,
                        new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromSeconds(1) });
                };
            }
            splashWindow.Closed += (s, e) =>
            {
                if (_splashWindow == splashWindow)
                {
                    _splashWindow = null;
                }
            };

            _splashWindow = splashWindow;
            try
            {
                splashWindow.Show();
                if (isLaunch)
                {
                    splashWindow.Activate();
                }

                var pixels = PresentationSource.FromVisual(splashWindow)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
                SplashImageLoader.LoadInto(bgImage, resolvedBgPath, splashWindow.ActualWidth * pixels.M11, splashWindow.ActualHeight * pixels.M22);
                if (logoImage != null)
                {
                    SplashImageLoader.LoadInto(logoImage, logoPath, _settings.LogoSize * pixels.M11, 0);
                }
            }
            catch (Exception e)
            {
                Logger.Error(e, "Failed to show the splash screen");
            }

            ListenForClose(splashWindow);
            return true;
        }

        /// <summary>Circle / B, Esc or a click closes the splash. Input is only read, so the game and Playnite still get it.</summary>
        private void ListenForClose(Window window)
        {
            var shown = DateTime.Now;
            void CloseByUser()
            {
                // The press that launched the game must not close its splash.
                if (window == _splashWindow && (DateTime.Now - shown).TotalSeconds >= InputGraceSeconds)
                {
                    CloseSplash();
                }
            }

            window.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && !e.IsRepeat)
                {
                    CloseByUser();
                }
            };
            window.MouseDown += (s, e) => CloseByUser();

            // Playnite can stop reporting buttons while the game has focus, so the controller is also read directly.
            var controllers = new XInputReader();
            _inputTimer?.Stop();
            _inputTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _inputTimer.Tick += (s, e) =>
            {
                if (controllers.WasBPressed())
                {
                    CloseByUser();
                }
            };
            _inputTimer.Start();
        }
    }
}
