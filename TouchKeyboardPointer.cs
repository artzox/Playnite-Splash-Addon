using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace SplashAddon
{
    /// <summary>A cursor on the on-screen keyboard.</summary>
    internal class KeyCursor
    {
        public Point Position;
        /// <summary>Index of the key under the cursor.</summary>
        public int Key;
        /// <summary>How much the finger moved lately, in key widths.</summary>
        public double Activity;
    }

    /// <summary>
    /// Turns the touchpad and the motion of a PlayStation controller into cursors and key presses. The touchpad stands
    /// for the whole keyboard: a finger at its top left points at the top left key.
    /// </summary>
    internal class TouchKeyboardPointer
    {
        // Thumbs do not reach the very edge of the touchpad.
        private const double EdgeX = 0.06;
        private const double EdgeY = 0.12;

        // Turning the controller this far moves the cursor across the whole keyboard.
        private const double DegreesAcross = 35;

        // A cursor has to leave its key by this share of the key's size, because pressing the touchpad moves the finger a little.
        private const double KeyStickiness = 0.15;

        private const double ActivitySeconds = 0.15;
        private const double MinActivity = 0.3;
        private const double LandingActivity = 1;
        private const int StickThreshold = 16000;
        private const uint Directions = PadState.Up | PadState.Down | PadState.Left | PadState.Right;

        private readonly IList<Rect> keys;
        private readonly Rect bounds;
        private readonly Dictionary<int, KeyCursor> fingers = new Dictionary<int, KeyCursor>();
        private PadSensors? last;

        public TouchKeyboardPointer(IList<Rect> keys)
        {
            this.keys = keys;
            bounds = keys.Aggregate(Rect.Union);
        }

        /// <summary>The cursors to show.</summary>
        public IEnumerable<KeyCursor> Cursors => IsMotionOn ? new[] { Active } : fingers.Values.AsEnumerable();

        /// <summary>The cursor that was used last. It stays set after the finger is lifted.</summary>
        public KeyCursor Active { get; private set; }

        public bool IsMotionOn { get; private set; }

        /// <summary>Forgets everything, so that buttons held at the next update do not count as presses.</summary>
        public void Reset()
        {
            last = null;
            fingers.Clear();
            Active = null;
            IsMotionOn = false;
        }

        /// <param name="selectedKey">The selected key, where the motion cursor starts, or -1.</param>
        /// <param name="seconds">Time since the last update.</param>
        /// <returns>The key to type, or -1.</returns>
        public int Update(PadSensors state, int selectedKey, double seconds)
        {
            var before = last ?? state;
            last = state;
            var pressed = state.Pad.Buttons & ~before.Pad.Buttons;

            if ((pressed & PadState.L3) != 0)
            {
                IsMotionOn = !IsMotionOn;
                fingers.Clear();
                Active = IsMotionOn ? CursorOn(Math.Max(selectedKey, 0)) : null;
            }
            else if (IsMotionOn && ((state.Pad.Buttons & Directions) != 0 || IsStickUsed(state.Pad)))
            {
                // Two ways to choose a key at the same time would get in each other's way.
                IsMotionOn = false;
                Active = null;
            }

            if (IsMotionOn)
            {
                Move(Active, new Point(
                    Clamp(Active.Position.X - (state.Yaw - before.Yaw) / DegreesAcross * bounds.Width, bounds.Left, bounds.Right),
                    Clamp(Active.Position.Y - (state.Pitch - before.Pitch) / DegreesAcross * bounds.Width, bounds.Top, bounds.Bottom)));
            }
            else
            {
                UpdateFingers(state, seconds);
            }

            if (((state.Pad.Buttons ^ before.Pad.Buttons) & PadState.Touchpad) != 0)
            {
                // The press itself moves the finger. It must not keep the other one from taking over for the next letter.
                foreach (var finger in fingers.Values)
                {
                    finger.Activity = 0;
                }
            }

            if ((pressed & PadState.Touchpad) == 0)
            {
                return -1;
            }

            if (!IsMotionOn && !fingers.ContainsValue(Active))
            {
                // The finger used last is gone, so the press came from the one that is left.
                Active = fingers.Values.FirstOrDefault();
            }

            return Active?.Key ?? -1;
        }

        private void UpdateFingers(PadSensors state, double seconds)
        {
            var touches = new[] { state.First, state.Second }.Where(t => t.IsDown).ToList();
            foreach (var lifted in fingers.Keys.Where(id => touches.All(t => t.Id != id)).ToList())
            {
                fingers.Remove(lifted);
            }

            foreach (var touch in touches)
            {
                var position = new Point(
                    bounds.Left + Clamp((touch.X - EdgeX) / (1 - 2 * EdgeX), 0, 1) * bounds.Width,
                    bounds.Top + Clamp((touch.Y - EdgeY) / (1 - 2 * EdgeY), 0, 1) * bounds.Height);
                if (!fingers.TryGetValue(touch.Id, out var finger))
                {
                    fingers[touch.Id] = Active = new KeyCursor
                    {
                        Position = position,
                        Key = FindKey(position),
                        Activity = LandingActivity
                    };
                    continue;
                }

                var travel = (position - finger.Position).Length / keys[finger.Key].Width;
                finger.Activity = finger.Activity * Math.Exp(-seconds / ActivitySeconds) + travel;
                Move(finger, position);
            }

            // With a finger lifted to press a button, the key it chose stays selected until the other finger moves.
            var busiest = fingers.Values.OrderByDescending(f => f.Activity).FirstOrDefault();
            var current = fingers.ContainsValue(Active) ? Active.Activity : 0;
            if (busiest != null && busiest != Active && busiest.Activity > MinActivity && busiest.Activity > current * 1.5)
            {
                Active = busiest;
            }
        }

        private void Move(KeyCursor cursor, Point position)
        {
            cursor.Position = position;
            var key = keys[cursor.Key];
            key.Inflate(key.Width * KeyStickiness, key.Height * KeyStickiness);
            if (!key.Contains(position))
            {
                cursor.Key = FindKey(position);
            }
        }

        private KeyCursor CursorOn(int key)
        {
            var area = keys[key];
            return new KeyCursor { Key = key, Position = new Point(area.X + area.Width / 2, area.Y + area.Height / 2) };
        }

        /// <summary>The key at a position, or the closest one when it is in a gap.</summary>
        private int FindKey(Point position)
        {
            return Enumerable.Range(0, keys.Count).OrderBy(i => Distance(keys[i], position)).First();
        }

        private static double Distance(Rect area, Point position)
        {
            var closest = new Point(Clamp(position.X, area.Left, area.Right), Clamp(position.Y, area.Top, area.Bottom));
            return (position - closest).LengthSquared;
        }

        private static bool IsStickUsed(PadState pad)
        {
            return Math.Abs((int)pad.LeftX) > StickThreshold || Math.Abs((int)pad.LeftY) > StickThreshold;
        }

        private static double Clamp(double value, double min, double max)
        {
            return Math.Max(min, Math.Min(max, value));
        }
    }
}
