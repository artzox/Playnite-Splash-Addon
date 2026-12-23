using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Playnite.SDK.Plugins;

namespace SplashAddon
{
    /// <summary>
    /// Tells whether somebody is using a PlayStation controller. Only changes count, so that a drifting stick, a
    /// trembling sensor or a finger resting on the touchpad does not look like somebody is there forever.
    /// </summary>
    internal class ControllerActivity
    {
        private const int StickTravel = 4000;
        private const double TouchTravel = 0.02;
        private const double TurnDegrees = 3;

        // A turn has to happen within this time. The sensor's own slow drift never does.
        private const double TurnSeconds = 1;

        private PadState? lastPad;
        private PadSensors? lastSensors;
        private double turnStart;

        /// <summary>Whether a button or a stick was used since the last call.</summary>
        public bool IsUsed(PadState state)
        {
            if (lastPad.HasValue && state.Buttons == lastPad.Value.Buttons && !HasMoved(state, lastPad.Value))
            {
                return false;
            }

            var isFirst = !lastPad.HasValue;
            lastPad = state;
            return !isFirst;
        }

        /// <summary>Whether the touchpad was used since the last call, or the motion sensor when it counts.</summary>
        /// <param name="time">In seconds.</param>
        public bool IsUsed(PadSensors state, bool countMotion, double time)
        {
            var isUsed = IsUsed(state.Pad);
            if (!lastSensors.HasValue)
            {
                lastSensors = state;
                turnStart = time;
                return isUsed;
            }

            var last = lastSensors.Value;
            if (HasMoved(state.First, last.First) || HasMoved(state.Second, last.Second))
            {
                last.First = state.First;
                last.Second = state.Second;
                isUsed = true;
            }

            var hasTurned = Math.Abs(state.Yaw - last.Yaw) > TurnDegrees || Math.Abs(state.Pitch - last.Pitch) > TurnDegrees;
            if (hasTurned || time - turnStart > TurnSeconds)
            {
                last.Yaw = state.Yaw;
                last.Pitch = state.Pitch;
                turnStart = time;
                isUsed |= hasTurned && countMotion;
            }

            lastSensors = last;
            return isUsed;
        }

        private static bool HasMoved(PadState state, PadState last)
        {
            return Math.Abs(state.LeftX - last.LeftX) > StickTravel || Math.Abs(state.LeftY - last.LeftY) > StickTravel
                || Math.Abs(state.RightX - last.RightX) > StickTravel || Math.Abs(state.RightY - last.RightY) > StickTravel;
        }

        private static bool HasMoved(TouchPoint point, TouchPoint last)
        {
            return point.IsDown != last.IsDown
                || (point.IsDown && (point.Id != last.Id || Math.Abs(point.X - last.X) > TouchTravel || Math.Abs(point.Y - last.Y) > TouchTravel));
        }
    }

    /// <summary>
    /// Keeps the ScreenSaver add-on from starting while a PlayStation controller is in use, and ends it when one is
    /// used. That add-on only notices Xbox-style controllers, the keyboard and the mouse.
    /// </summary>
    internal class ScreenSaverKeeper
    {
        private static readonly Guid ScreenSaverId = Guid.Parse("198510bc-f254-46d5-8ac7-d048e9cd1688");

        private readonly Func<IEnumerable<Plugin>> plugins;
        private readonly Action<string> log;
        private readonly object connectLock = new object();
        private bool isConnected;
        private FieldInfo lastInput;

        public ScreenSaverKeeper(Func<IEnumerable<Plugin>> plugins, Action<string> log)
        {
            this.plugins = plugins;
            this.log = log;
        }

        /// <summary>Called from any thread whenever the controller is used.</summary>
        public void ReportInput()
        {
            lock (connectLock)
            {
                if (!isConnected)
                {
                    isConnected = true;
                    Connect();
                }
            }

            // The time of the last input, the way the ScreenSaver add-on notes it for the keyboard and the mouse.
            lastInput?.SetValue(null, Environment.TickCount);
        }

        private void Connect()
        {
            try
            {
                var plugin = plugins().FirstOrDefault(p => p.Id == ScreenSaverId);
                if (plugin == null)
                {
                    return;
                }

                var field = plugin.GetType().Assembly
                    .GetType("ScreenSaver.Services.State.Poll.PollManager")
                    ?.GetField("_lastInputTimeStampInMs", BindingFlags.NonPublic | BindingFlags.Static);
                lastInput = field?.FieldType == typeof(int) ? field : null;
                log(lastInput != null
                    ? "Using the PlayStation controller now keeps the ScreenSaver add-on from starting"
                    : "This version of the ScreenSaver add-on is built differently, so it does not notice the PlayStation controller");
            }
            catch (Exception e)
            {
                log("The ScreenSaver add-on cannot be told about the PlayStation controller: " + e);
            }
        }
    }
}
