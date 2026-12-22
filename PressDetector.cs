using System.Collections.Generic;
using System.Linq;

namespace SplashAddon
{
    internal enum PressEvent
    {
        None,
        /// <summary>The button went down. Whether this is a tap is not known yet.</summary>
        Down,
        /// <summary>The button came back up after a short press on its own.</summary>
        Tap
    }

    /// <summary>What one controller reports at one moment.</summary>
    internal struct ControllerSample
    {
        public string Id;
        public bool Guide;
        /// <summary>Other buttons that are down, one bit each. The layout only has to be stable per controller.</summary>
        public uint Others;
    }

    /// <summary>
    /// Turns samples of all controllers into single taps of the PS / Guide button. One real controller can show up
    /// several times, as itself and as the virtual one DS4Windows makes from it, so all of them count as one button.
    /// </summary>
    internal class PressDetector
    {
        // Longer presses turn the controller off or open menus in other programs.
        private const long MaxTapMs = 1500;

        // The copies of one controller do not report at exactly the same time.
        private const long QuietMs = 400;

        private class Source
        {
            public bool SeenUp;
            public bool Down;
            public uint Others;
        }

        private readonly Dictionary<string, Source> sources = new Dictionary<string, Source>();
        private bool pressing;
        private bool cancelled;
        private long pressedAt;
        private long quietUntil;

        public PressEvent Update(IList<ControllerSample> samples, long now)
        {
            var lostWhileDown = false;
            foreach (var id in sources.Keys.Except(samples.Select(s => s.Id)).ToList())
            {
                lostWhileDown |= sources[id].Down;
                sources.Remove(id);
            }

            var otherPressed = false;
            foreach (var sample in samples)
            {
                if (!sources.TryGetValue(sample.Id, out var source))
                {
                    // A button already held when the controller shows up is not a new press.
                    source = new Source { Others = sample.Others };
                    sources[sample.Id] = source;
                }

                source.SeenUp |= !sample.Guide;
                source.Down = sample.Guide && source.SeenUp;
                otherPressed |= (sample.Others & ~source.Others) != 0;
                source.Others = sample.Others;
            }

            var down = sources.Values.Any(s => s.Down);
            if (!pressing)
            {
                if (!down)
                {
                    return PressEvent.None;
                }

                pressing = true;
                pressedAt = now;
                cancelled = now < quietUntil;
                return cancelled ? PressEvent.None : PressEvent.Down;
            }

            // PS together with another button is a shortcut of DS4Windows or Steam.
            cancelled |= otherPressed || lostWhileDown;
            if (down)
            {
                return PressEvent.None;
            }

            pressing = false;
            if (cancelled || now - pressedAt > MaxTapMs)
            {
                return PressEvent.None;
            }

            quietUntil = now + QuietMs;
            return PressEvent.Tap;
        }
    }
}
