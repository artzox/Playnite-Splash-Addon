using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SplashAddon
{
    /// <summary>
    /// Lets a PlayStation controller type on the on-screen keyboard of Playnite's Fullscreen mode with its touchpad and
    /// its motion sensor. The key under the cursor is also selected, so the theme highlights it and Cross types it.
    /// </summary>
    internal class TouchKeyboard
    {
        // Names from Playnite. Themes can only change the looks of the keyboard, not its structure.
        private const string KeyboardWindow = "TextInputWindow";
        private const string KeysPanel = "GridInput";

        private const int ReadMs = 5;
        private const int ScanMs = 3000;
        private const double CursorSize = 44;
        private const double PressedScale = 0.75;

        // DS4Windows can use the touchpad as a mouse, which would press keys too.
        private const double IgnoreMouseSeconds = 0.5;

        private readonly Window window;
        private readonly Grid panel;
        private readonly Action onInput;
        private readonly Action<string> log;
        private readonly ControllerActivity activity = new ControllerActivity();
        private readonly Canvas canvas = new Canvas { IsHitTestVisible = false };
        private readonly List<Ellipse> circles = new List<Ellipse>();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly object sensorsLock = new object();
        private List<ButtonBase> keys;
        private TouchKeyboardPointer pointer;
        private PadSensors? sensors;
        private double lastUpdate;
        private double lastTouch = double.MinValue;
        private int selectedKey = -1;
        private volatile bool isClosed;

        /// <summary>Called once. From then on, every on-screen keyboard that opens is made usable.</summary>
        /// <param name="onInput">Called whenever the controller is used on the keyboard.</param>
        public static void Register(Func<bool> isEnabled, Action onInput, Action<string> log)
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, e) =>
            {
                if (sender is Window window && window.GetType().Name == KeyboardWindow && isEnabled())
                {
                    Attach(window, onInput, log);
                }
            }));
        }

        private static void Attach(Window window, Action onInput, Action<string> log)
        {
            if (!(window.FindName(KeysPanel) is Grid panel))
            {
                log("Touchpad typing: this version of Playnite has a different on-screen keyboard");
                return;
            }

            var keyboard = new TouchKeyboard(window, panel, onInput, log);
            new Thread(keyboard.Read) { IsBackground = true, Name = "SplashAddon touch keyboard" }.Start();
        }

        internal TouchKeyboard(Window window, Grid panel, Action onInput, Action<string> log)
        {
            this.window = window;
            this.panel = panel;
            this.onInput = onInput;
            this.log = log;
            Grid.SetRowSpan(canvas, Math.Max(panel.RowDefinitions.Count, 1));
            Grid.SetColumnSpan(canvas, Math.Max(panel.ColumnDefinitions.Count, 1));
            Panel.SetZIndex(canvas, 1);
            panel.Children.Add(canvas);

            CompositionTarget.Rendering += OnRendering;
            window.Closed += (s, e) =>
            {
                isClosed = true;
                CompositionTarget.Rendering -= OnRendering;
            };
        }

        internal PadSensors? Sensors
        {
            private get
            {
                lock (sensorsLock)
                {
                    return sensors;
                }
            }
            set
            {
                lock (sensorsLock)
                {
                    sensors = value;
                }
            }
        }

        private void Read()
        {
            try
            {
                using (var reader = new SonyHidReader(0))
                {
                    var nextScan = 0L;
                    string lastStatus = null;
                    while (!isClosed)
                    {
                        if (clock.ElapsedMilliseconds >= nextScan)
                        {
                            var status = string.Join("; ", reader.Scan());
                            nextScan = clock.ElapsedMilliseconds + ScanMs;
                            if (status != lastStatus)
                            {
                                log("Touchpad typing: " + (status.Length == 0 ? "no PlayStation controller found" : status));
                                lastStatus = status;
                            }
                        }

                        Sensors = reader.ReadSensors();
                        Thread.Sleep(ReadMs);
                    }
                }
            }
            catch (Exception e)
            {
                Sensors = null;
                log("Touchpad typing failed: " + e);
            }
        }

        private void OnRendering(object sender, EventArgs e)
        {
            try
            {
                Update();
            }
            catch (Exception exception)
            {
                CompositionTarget.Rendering -= OnRendering;
                ShowCursors(false);
                IgnoreMouse(false);
                log("Touchpad typing failed: " + exception);
            }
        }

        private void Update()
        {
            var now = clock.Elapsed.TotalSeconds;
            var seconds = now - lastUpdate;
            lastUpdate = now;
            var state = Sensors;
            if (!state.HasValue || !window.IsActive || !MeasureKeys())
            {
                pointer?.Reset();
                selectedKey = -1;
                ShowCursors(false);
                IgnoreMouse(false);
                return;
            }

            var typed = pointer.Update(state.Value, keys.FindIndex(k => k.IsKeyboardFocusWithin), seconds);
            if (activity.IsUsed(state.Value, pointer.IsMotionOn, now))
            {
                onInput();
            }

            if (state.Value.IsTouched)
            {
                lastTouch = now;
            }

            IgnoreMouse(now - lastTouch < IgnoreMouseSeconds);
            SelectKey(pointer.Active?.Key ?? -1);
            ShowCursors((state.Value.Pad.Buttons & PadState.Touchpad) != 0);
            if (typed >= 0)
            {
                Press(keys[typed]);
            }
        }

        /// <summary>Finds the keys and their places. False while the keyboard is not laid out yet.</summary>
        private bool MeasureKeys()
        {
            if (pointer != null)
            {
                return true;
            }

            var found = panel.Children.OfType<ButtonBase>().Where(k => k.IsVisible && k.ActualWidth > 0).ToList();
            if (found.Count == 0)
            {
                return false;
            }

            keys = found;
            pointer = new TouchKeyboardPointer(found
                .Select(k => k.TransformToAncestor(panel).TransformBounds(new Rect(k.RenderSize)))
                .ToList());
            return true;
        }

        /// <summary>Only acts on a change, so that the D-pad can still move the selection.</summary>
        private void SelectKey(int key)
        {
            if (key != selectedKey && key >= 0)
            {
                keys[key].Focus();
            }

            selectedKey = key;
        }

        private static void Press(ButtonBase key)
        {
            if (key.Command == null)
            {
                key.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, key));
            }
            else if (key.Command.CanExecute(key.CommandParameter))
            {
                key.Command.Execute(key.CommandParameter);
            }
        }

        private void ShowCursors(bool isPressed)
        {
            var cursors = pointer?.Cursors.ToList() ?? new List<KeyCursor>();
            while (circles.Count < cursors.Count)
            {
                var circle = new Ellipse
                {
                    Width = CursorSize,
                    Height = CursorSize,
                    StrokeThickness = 4,
                    Stroke = Brushes.White,
                    Fill = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                    RenderTransformOrigin = new Point(0.5, 0.5)
                };
                circles.Add(circle);
                canvas.Children.Add(circle);
            }

            for (var i = 0; i < circles.Count; i++)
            {
                circles[i].Visibility = i < cursors.Count ? Visibility.Visible : Visibility.Collapsed;
                if (i >= cursors.Count)
                {
                    continue;
                }

                var isActive = cursors[i] == pointer.Active;
                var scale = isActive && isPressed ? PressedScale : 1;
                circles[i].Opacity = isActive ? 1 : 0.5;
                circles[i].RenderTransform = new ScaleTransform(scale, scale);
                Canvas.SetLeft(circles[i], cursors[i].Position.X - CursorSize / 2);
                Canvas.SetTop(circles[i], cursors[i].Position.Y - CursorSize / 2);
            }
        }

        private void IgnoreMouse(bool ignore)
        {
            if (panel.IsHitTestVisible != ignore)
            {
                return;
            }

            panel.IsHitTestVisible = !ignore;
            window.Cursor = ignore ? Cursors.None : null;
        }
    }
}
