using System;
using System.Runtime.InteropServices;

namespace SplashAddon
{
    /// <summary>
    /// Watches Xbox-style controllers, including the ones DS4Windows creates, for a new press of B (Circle).
    /// Works whichever program has focus and takes nothing away from it.
    /// </summary>
    internal class XInputReader
    {
        private const int Slots = 4;
        private const ushort ButtonB = 0x2000;

        // Asking an empty slot is slow, so empty slots are only looked at now and then.
        private const int EmptySlotIntervalMs = 2000;

        private readonly Func<int, ushort?> readButtons;
        private readonly bool[] connected = new bool[Slots];
        private readonly bool[] wasDown = new bool[Slots];
        private DateTime nextEmptySlotCheck = DateTime.MinValue;

        public XInputReader() : this(ReadButtons)
        {
        }

        /// <param name="readButtons">Pressed buttons for a slot, or null when no controller is there.</param>
        internal XInputReader(Func<int, ushort?> readButtons)
        {
            this.readButtons = readButtons;
            WasBPressed();
        }

        public bool WasBPressed()
        {
            var checkEmpty = DateTime.UtcNow >= nextEmptySlotCheck;
            if (checkEmpty)
            {
                nextEmptySlotCheck = DateTime.UtcNow.AddMilliseconds(EmptySlotIntervalMs);
            }

            var pressed = false;
            for (var i = 0; i < Slots; i++)
            {
                if (!connected[i] && !checkEmpty)
                {
                    continue;
                }

                var buttons = readButtons(i);
                var isDown = buttons.HasValue && (buttons.Value & ButtonB) != 0;

                // A button already held when the controller shows up is not a new press.
                pressed |= isDown && !wasDown[i] && connected[i];
                connected[i] = buttons.HasValue;
                wasDown[i] = isDown;
            }

            return pressed;
        }

        private static ushort? ReadButtons(int slot)
        {
            try
            {
                return XInputGetState(slot, out var state) == 0 ? state.Buttons : (ushort?)null;
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                return null;
            }
        }

        /// <summary>Like <see cref="ReadButtons"/>, with the Guide button as 0x0400.</summary>
        internal static ushort? ReadButtonsWithGuide(int slot)
        {
            try
            {
                return XInputGetStateEx(slot, out var state) == 0 ? state.Buttons : (ushort?)null;
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                return null;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputState
        {
            public uint PacketNumber;
            public ushort Buttons;
            public byte LeftTrigger;
            public byte RightTrigger;
            public short LeftX;
            public short LeftY;
            public short RightX;
            public short RightY;
        }

        [DllImport("xinput1_4.dll")]
        private static extern int XInputGetState(int slot, out XInputState state);

        // Windows leaves the Guide button out of XInputGetState. This function has no name, only a number.
        [DllImport("xinput1_4.dll", EntryPoint = "#100")]
        private static extern int XInputGetStateEx(int slot, out XInputState state);
    }
}
