using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Playnite.SDK.Events;

namespace SplashAddon
{
    /// <summary>
    /// Passes a PlayStation controller's input on to Playnite. A game that uses the controller directly can keep every
    /// other program from opening it for writing, which Playnite needs, so Playnite loses it until the game closes.
    /// Reading alone still works.
    /// </summary>
    internal class PlayniteFeeder
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private readonly Action<string> log;
        private object manager;
        private object controller;
        private FieldInfo controllers;
        private MethodInfo processButton;
        private MethodInfo processAxis;
        private bool isFeeding;
        private bool isBroken;

        public PlayniteFeeder(Action<string> log)
        {
            this.log = log;
        }

        /// <summary>Called for every new state of the controller, on one thread.</summary>
        /// <param name="state">Null when no PlayStation controller can be read.</param>
        /// <param name="isPlayniteInFront">Whether the input is meant for Playnite.</param>
        public void Update(PadState? state, bool isPlayniteInFront)
        {
            if (isBroken)
            {
                return;
            }

            try
            {
                if (manager == null && !Connect())
                {
                    return;
                }

                var wanted = state.HasValue && isPlayniteInFront && !HasOwnController();
                if (!isFeeding)
                {
                    // Buttons still held from the game are not meant for Playnite.
                    if (!wanted || state.Value.Buttons != 0)
                    {
                        return;
                    }

                    log("Playnite has no controller, so the add-on passes on the input of the PlayStation controller");
                }

                // The last call releases everything, so that no button stays pressed in Playnite.
                isFeeding = wanted;
                Send(wanted ? state.Value : PadState.Neutral);
            }
            catch (InvalidOperationException)
            {
                // Playnite's list of controllers changed at this moment.
            }
            catch (Exception e)
            {
                isBroken = true;
                log("Passing the controller's input to Playnite failed: " + e);
            }
        }

        private bool Connect()
        {
            var playnite = PlayniteApp.Current;
            var found = playnite.GetType().GetProperty("GameController", Members)?.GetValue(playnite);
            if (found == null)
            {
                return false;
            }

            var type = found.GetType();
            controllers = type.GetField("Controllers", Members);
            processButton = type.GetMethod("ProcessButtonState", Members);
            processAxis = type.GetMethod("ProcessAxisState", Members);
            var controllerType = type.GetNestedType("LoadedGameController", BindingFlags.Public | BindingFlags.NonPublic);
            if (controllers == null || processButton == null || processAxis == null || controllerType == null)
            {
                throw new MissingMemberException("This version of Playnite handles controllers differently");
            }

            // Not added to Playnite's list. Playnite only keeps the last state of each button in it.
            controller = Activator.CreateInstance(controllerType, IntPtr.Zero, IntPtr.Zero, -1, "SplashAddon", "PlayStation controller");
            manager = found;
            return true;
        }

        private bool HasOwnController()
        {
            return ((IEnumerable)controllers.GetValue(manager)).Cast<object>().ToList().Any(c =>
                ControllerChooser.EnabledProperty(c)?.GetValue(c) as bool? ?? true);
        }

        private void Send(PadState state)
        {
            // The PS button is left out: it is handled by the add-on.
            Button(state, PadState.Cross, ControllerInput.A);
            Button(state, PadState.Circle, ControllerInput.B);
            Button(state, PadState.Square, ControllerInput.X);
            Button(state, PadState.Triangle, ControllerInput.Y);
            Button(state, PadState.L1, ControllerInput.LeftShoulder);
            Button(state, PadState.R1, ControllerInput.RightShoulder);
            Button(state, PadState.Create, ControllerInput.Back);
            Button(state, PadState.Options, ControllerInput.Start);
            Button(state, PadState.L3, ControllerInput.LeftStick);
            Button(state, PadState.R3, ControllerInput.RightStick);
            Button(state, PadState.Up, ControllerInput.DPadUp);
            Button(state, PadState.Down, ControllerInput.DPadDown);
            Button(state, PadState.Left, ControllerInput.DPadLeft);
            Button(state, PadState.Right, ControllerInput.DPadRight);

            Axis((state.Buttons & PadState.L2) != 0 ? short.MaxValue : (short)0, ControllerInput.TriggerLeft, true);
            Axis((state.Buttons & PadState.R2) != 0 ? short.MaxValue : (short)0, ControllerInput.TriggerRight, true);
            Axis(state.LeftX, ControllerInput.LeftStickLeft, false);
            Axis(state.LeftX, ControllerInput.LeftStickRight, true);
            Axis(state.LeftY, ControllerInput.LeftStickUp, false);
            Axis(state.LeftY, ControllerInput.LeftStickDown, true);
            Axis(state.RightX, ControllerInput.RightStickLeft, false);
            Axis(state.RightX, ControllerInput.RightStickRight, true);
            Axis(state.RightY, ControllerInput.RightStickUp, false);
            Axis(state.RightY, ControllerInput.RightStickDown, true);
        }

        private void Button(PadState state, uint mask, ControllerInput input)
        {
            processButton.Invoke(manager, new[] { (state.Buttons & mask) != 0 ? (byte)1 : (byte)0, input, controller });
        }

        private void Axis(short value, ControllerInput input, bool positive)
        {
            processAxis.Invoke(manager, new[] { value, input, positive, controller });
        }
    }
}
