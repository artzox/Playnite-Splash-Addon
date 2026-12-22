using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Threading;

namespace SplashAddon
{
    /// <summary>
    /// Playnite pauses its music and ignores the controller when Windows tells it that another program has the focus.
    /// That message can get lost in a switch, so this compares what Playnite believes with what is really in front.
    /// </summary>
    internal class ActivityGuard
    {
        private const BindingFlags Members =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;

        private const int CheckMs = 250;

        // A switch needs a moment to reach Playnite.
        private const int ToleranceMs = 500;

        private readonly Dispatcher dispatcher;
        private readonly Action<string> log;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private long nextCheck;
        private long wrongSince = -1;
        private bool isBroken;

        public ActivityGuard(Dispatcher dispatcher, Action<string> log)
        {
            this.dispatcher = dispatcher;
            this.log = log;
        }

        /// <summary>Called often, on one thread that is not Playnite's.</summary>
        public void Update(Func<bool> isPlayniteInFront)
        {
            var now = clock.ElapsedMilliseconds;
            if (isBroken || now < nextCheck)
            {
                return;
            }

            nextCheck = now + CheckMs;
            try
            {
                if (!IsWrong(isPlayniteInFront()))
                {
                    wrongSince = -1;
                }
                else if (wrongSince < 0)
                {
                    wrongSince = now;
                }
                else if (now - wrongSince >= ToleranceMs)
                {
                    wrongSince = -1;
                    dispatcher.Invoke(() => Correct(isPlayniteInFront()));
                }
            }
            catch (Exception e)
            {
                isBroken = true;
                log("Checking whether Playnite noticed the switch failed: " + e);
            }
        }

        private bool IsWrong(bool isInFront)
        {
            return IsActive() != isInFront || (!isInFront && IsMusicWronglyPlaying());
        }

        private void Correct(bool isInFront)
        {
            if (IsActive() != isInFront)
            {
                // Playnite pauses or resumes its music by itself when this value changes.
                Property(PlayniteApp.Current, "IsActive").SetValue(PlayniteApp.Current, isInFront);
                log(isInFront ? "Playnite did not notice that it is in front, corrected" : "Playnite did not notice that the game is in front, corrected");
            }

            if (!isInFront && IsMusicWronglyPlaying())
            {
                var audio = Audio();
                audio.GetType().GetMethod("PauseMusic").Invoke(audio, null);
                log("Playnite's music was still playing behind the game, paused");
            }
        }

        private bool IsActive()
        {
            return Is(PlayniteApp.Current, "IsActive");
        }

        private bool IsMusicWronglyPlaying()
        {
            var audio = Audio();
            if (audio == null || !Is(audio, "AudioInitialized") || Is(audio, "AudioClosed"))
            {
                return false;
            }

            var settings = Property(PlayniteApp.Current, "AppSettings")?.GetValue(PlayniteApp.Current);
            var fullscreen = settings == null ? null : Property(settings, "Fullscreen")?.GetValue(settings);
            return fullscreen != null
                && Is(fullscreen, "MuteInBackground")
                && (bool)audio.GetType().GetMethod("GetIsMusicPlaying").Invoke(audio, null)
                && !(bool)audio.GetType().GetMethod("GetIsMusicPaused").Invoke(audio, null);
        }

        /// <summary>Only exists in Fullscreen mode.</summary>
        private object Audio()
        {
            return Property(PlayniteApp.Current, "Audio")?.GetValue(null);
        }

        private static bool Is(object target, string name)
        {
            return (bool)Property(target, name).GetValue(target);
        }

        private static PropertyInfo Property(object target, string name)
        {
            return target.GetType().GetProperty(name, Members);
        }
    }
}
