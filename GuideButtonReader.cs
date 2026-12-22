using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Input;

namespace SplashAddon
{
    /// <summary>
    /// Reports taps of the PS / Guide button on any controller, whichever program has focus: Xbox-style controllers,
    /// including those DS4Windows creates, PlayStation controllers, and the ones only Playnite can read.
    /// </summary>
    internal class GuideButtonReader
    {
        private const int PollMs = 25;
        private const int ScanMs = 3000;
        private const string PlayniteId = "playnite";
        private const string KeyId = "key";

        private readonly int virtualKey;
        private readonly Action onDown;
        private readonly Action onTap;
        private readonly Action<PadState?> onState;
        private readonly Action<string> log;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private volatile bool playniteGuide;

        /// <param name="key">Name of a keyboard key that counts as the button too, or empty.</param>
        /// <param name="onDown">Called on the reader's thread when the button goes down.</param>
        /// <param name="onTap">Called on the reader's thread when it was a short press.</param>
        /// <param name="onState">Called on the reader's thread with the state of the PlayStation controller, or null.</param>
        public GuideButtonReader(string key, Action onDown, Action onTap, Action<PadState?> onState, Action<string> log)
        {
            virtualKey = ParseKey(key) ?? 0;
            this.onDown = onDown;
            this.onTap = onTap;
            this.onState = onState;
            this.log = log;
        }

        /// <summary>The button as Playnite reports it. Only used when no controller can be read here.</summary>
        public bool PlayniteGuide { set => playniteGuide = value; }

        public void Start()
        {
            new Thread(Run) { IsBackground = true, Name = "SplashAddon guide button" }.Start();
        }

        public void Stop()
        {
            cancellation.Cancel();
        }

        /// <summary>The key's Windows code, or null when there is no key with that name.</summary>
        public static int? ParseKey(string name)
        {
            // Without this check, a number would count as the internal code of some key.
            if (string.IsNullOrWhiteSpace(name) || char.IsDigit(name.Trim()[0])
                || !Enum.TryParse(name.Trim(), true, out Key key))
            {
                return null;
            }

            var code = KeyInterop.VirtualKeyFromKey(key);
            return code == 0 ? (int?)null : code;
        }

        /// <summary>Lists the controllers this program can and cannot read, for the settings and the log.</summary>
        public static List<string> Describe(IEnumerable<string> sonyStatus, XInputSlots slots)
        {
            var lines = sonyStatus.ToList();
            lines.AddRange(slots.Read().Select(s => $"Xbox controller {s.Id} (real, or created by DS4Windows): can be read"));
            return lines;
        }

        public static List<string> CheckControllers()
        {
            using (var sony = new SonyHidReader())
            {
                return Describe(sony.Scan(), new XInputSlots());
            }
        }

        private void Run()
        {
            var detector = new PressDetector();
            var slots = new XInputSlots();
            var clock = Stopwatch.StartNew();
            var nextScan = 0L;
            string lastStatus = null;

            using (var sony = new SonyHidReader())
            {
                while (!cancellation.IsCancellationRequested)
                {
                    try
                    {
                        if (clock.ElapsedMilliseconds >= nextScan)
                        {
                            var status = string.Join("; ", Describe(sony.Scan(), slots));
                            nextScan = clock.ElapsedMilliseconds + ScanMs;
                            if (status != lastStatus)
                            {
                                log("Controllers for the PS / Guide button: " + (status.Length == 0 ? "none found" : status));
                                lastStatus = status;
                            }
                        }

                        var samples = sony.Read().Concat(slots.Read()).ToList();
                        if (samples.Count == 0)
                        {
                            samples.Add(new ControllerSample { Id = PlayniteId, Guide = playniteGuide });
                        }

                        if (virtualKey != 0)
                        {
                            samples.Add(new ControllerSample { Id = KeyId, Guide = GetAsyncKeyState(virtualKey) < 0 });
                        }

                        switch (detector.Update(samples, clock.ElapsedMilliseconds))
                        {
                            case PressEvent.Down:
                                onDown();
                                break;
                            case PressEvent.Tap:
                                onTap();
                                break;
                        }

                        onState(sony.ReadActive());
                    }
                    catch (Exception e)
                    {
                        log("Reading the PS / Guide button failed: " + e);
                        cancellation.Token.WaitHandle.WaitOne(ScanMs);
                    }

                    cancellation.Token.WaitHandle.WaitOne(PollMs);
                }
            }

            onState(null);
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);
    }

    /// <summary>Reads the four Xbox controller slots, including the Guide button.</summary>
    internal class XInputSlots
    {
        private const int Slots = 4;
        private const ushort Guide = 0x0400;

        // Asking an empty slot is slow, so empty slots are only looked at now and then.
        private const int EmptySlotIntervalMs = 2000;

        private readonly bool[] connected = new bool[Slots];
        private DateTime nextEmptySlotCheck = DateTime.MinValue;

        public List<ControllerSample> Read()
        {
            var checkEmpty = DateTime.UtcNow >= nextEmptySlotCheck;
            if (checkEmpty)
            {
                nextEmptySlotCheck = DateTime.UtcNow.AddMilliseconds(EmptySlotIntervalMs);
            }

            var samples = new List<ControllerSample>();
            for (var i = 0; i < Slots; i++)
            {
                if (!connected[i] && !checkEmpty)
                {
                    continue;
                }

                var buttons = XInputReader.ReadButtonsWithGuide(i);
                connected[i] = buttons.HasValue;
                if (buttons.HasValue)
                {
                    samples.Add(new ControllerSample
                    {
                        Id = (i + 1).ToString(),
                        Guide = (buttons.Value & Guide) != 0,
                        Others = buttons.Value & ~(uint)Guide
                    });
                }
            }

            return samples;
        }
    }
}
