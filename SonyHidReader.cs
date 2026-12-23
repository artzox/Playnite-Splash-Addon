using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace SplashAddon
{
    /// <summary>
    /// Reads DualSense and DualShock 4 controllers directly, over USB and Bluetooth. Every program that opens a
    /// controller gets its own copy of the reports, so the game misses nothing.
    /// </summary>
    internal class SonyHidReader : IDisposable
    {
        private const int ErrorAccessDenied = 5;
        private const int ErrorSharingViolation = 32;
        private const int DefaultReadIntervalMs = 15;

        // DS4Windows needs to be the first to open a controller to get it for itself, so new ones are left alone at first.
        private static readonly TimeSpan NewDeviceDelay = TimeSpan.FromSeconds(5);

        private static readonly Regex SonyPath = new Regex(
            @"vid(?:_|&0002)054c.{1,5}pid(?:_|&)(0ce6|0df2|05c4|09cc|0ba0)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly Dictionary<string, Pad> pads = new Dictionary<string, Pad>(StringComparer.OrdinalIgnoreCase);
        private readonly int readIntervalMs;
        private Dictionary<string, DateTime> firstSeen;
        private Pad lastTouched;

        /// <param name="readIntervalMs">Pause between two reports, or 0 to read every report, which motion needs.</param>
        public SonyHidReader(int readIntervalMs = DefaultReadIntervalMs)
        {
            this.readIntervalMs = readIntervalMs;
        }

        /// <summary>Opens controllers that appeared and drops those that are gone. Returns one line per controller.</summary>
        public List<string> Scan()
        {
            var status = new List<string>();
            var paths = HidNative.DevicePaths().Where(p => SonyPath.IsMatch(p)).ToList();
            var isFirstScan = firstSeen == null;
            firstSeen = paths.ToDictionary(
                p => p,
                p => isFirstScan ? DateTime.MinValue : firstSeen.TryGetValue(p, out var seen) ? seen : DateTime.UtcNow);

            foreach (var gone in pads.Where(p => p.Value.IsClosed || !firstSeen.ContainsKey(p.Key)).Select(p => p.Key).ToList())
            {
                pads[gone].Dispose();
                pads.Remove(gone);
            }

            foreach (var path in paths)
            {
                var name = Name(path);
                if (!pads.ContainsKey(path))
                {
                    if (DateTime.UtcNow - firstSeen[path] < NewDeviceDelay)
                    {
                        continue;
                    }

                    var pad = Pad.Open(path, IsDualSense(path), readIntervalMs, out var error);
                    if (pad == null)
                    {
                        status.Add($"{name}: {Explain(error)}");
                        continue;
                    }

                    pads[path] = pad;
                }

                status.Add($"{name}: can be read");
            }

            return status;
        }

        public static bool IsSony(string path)
        {
            return SonyPath.IsMatch(path);
        }

        public IEnumerable<ControllerSample> Read()
        {
            // L2 and R2 are often held in a game, so they do not count as part of a shortcut.
            return ReadStates().Select(p => new ControllerSample
            {
                Id = p.Key,
                Guide = (p.Value.Buttons & PadState.Guide) != 0,
                Others = p.Value.Buttons & ~(PadState.Guide | PadState.L2 | PadState.R2)
            });
        }

        /// <summary>The state of the controller in use, or null when none can be read.</summary>
        public PadState? ReadActive()
        {
            var states = ReadStates().Select(p => p.Value).ToList();
            return states.Count == 0
                ? (PadState?)null
                : states.OrderByDescending(s => s.Buttons != 0).ThenByDescending(StickTravel).First();
        }

        /// <summary>
        /// Touchpad and motion of the controller in use, or null when none can be read. The virtual DualShock 4 of
        /// DS4Windows can report the same fingers as the real controller, so only one of them is used at a time.
        /// </summary>
        public PadSensors? ReadSensors()
        {
            var readable = pads.Where(p => !p.Value.IsClosed && p.Value.Sensors.HasValue).ToList();
            var touched = readable.Select(p => p.Value).Where(p => p.Sensors.Value.IsTouched).ToList();
            if (touched.Count > 0 && !touched.Contains(lastTouched))
            {
                lastTouched = touched[0];
            }

            if (!readable.Any(p => p.Value == lastTouched))
            {
                lastTouched = readable.OrderByDescending(p => IsDualSense(p.Key)).Select(p => p.Value).FirstOrDefault();
            }

            return lastTouched?.Sensors;
        }

        private static int StickTravel(PadState state)
        {
            return new int[] { state.LeftX, state.LeftY, state.RightX, state.RightY }.Max(v => Math.Abs(v));
        }

        private IEnumerable<KeyValuePair<string, PadState>> ReadStates()
        {
            foreach (var pad in pads.Where(p => !p.Value.IsClosed))
            {
                var state = pad.Value.State;
                if (state.HasValue)
                {
                    yield return new KeyValuePair<string, PadState>(pad.Key, state.Value);
                }
            }
        }

        public void Dispose()
        {
            foreach (var pad in pads.Values)
            {
                pad.Dispose();
            }

            pads.Clear();
        }

        private static string Explain(int error)
        {
            switch (error)
            {
                case ErrorAccessDenied:
                    return "hidden from Playnite. If you use HidHide, add Playnite.FullscreenApp.exe and Playnite.DesktopApp.exe to its applications list";
                case ErrorSharingViolation:
                    return "used exclusively by another program, such as DS4Windows with \"Hide DS4 Controller\" on";
                default:
                    return "cannot be opened, Windows error " + error;
            }
        }

        private static bool IsDualSense(string path)
        {
            var product = SonyPath.Match(path).Groups[1].Value.ToLowerInvariant();
            return product == "0ce6" || product == "0df2";
        }

        private static string Name(string path)
        {
            return IsDualSense(path) ? "DualSense" : "DualShock 4 (real, or created by DS4Windows)";
        }

        private class Pad : IDisposable
        {
            private readonly FileStream stream;
            private readonly int reportLength;
            private readonly bool isDualSense;
            private readonly int readIntervalMs;
            private readonly GyroTracker gyro = new GyroTracker();
            private readonly object stateLock = new object();
            private PadState? state;
            private PadSensors? sensors;
            private volatile bool isClosed;

            public bool IsClosed => isClosed;

            /// <summary>The latest report, or null before the first one.</summary>
            public PadState? State
            {
                get
                {
                    lock (stateLock)
                    {
                        return state;
                    }
                }
            }

            /// <summary>The latest touchpad and motion data, or null when the controller does not send any.</summary>
            public PadSensors? Sensors
            {
                get
                {
                    lock (stateLock)
                    {
                        return sensors;
                    }
                }
            }

            private Pad(SafeFileHandle handle, int reportLength, bool isDualSense, int readIntervalMs)
            {
                this.readIntervalMs = readIntervalMs;
                this.reportLength = reportLength;
                this.isDualSense = isDualSense;
                stream = new FileStream(handle, FileAccess.Read, 1, true);
            }

            public static Pad Open(string path, bool isDualSense, int readIntervalMs, out int error)
            {
                var handle = HidNative.OpenShared(path, out error);
                if (handle == null)
                {
                    return null;
                }

                try
                {
                    var length = HidNative.InputReportLength(handle);
                    if (length < SonyReport.MinLength)
                    {
                        handle.Dispose();
                        return null;
                    }

                    // Only the latest report matters, so Windows does not need to queue many.
                    HidNative.HidD_SetNumInputBuffers(handle, 2);
                    var pad = new Pad(handle, length, isDualSense, readIntervalMs);
                    Task.Run(pad.ReadLoop);
                    return pad;
                }
                catch (Exception)
                {
                    handle.Dispose();
                    return null;
                }
            }

            private async Task ReadLoop()
            {
                var report = new byte[reportLength];
                var clock = Stopwatch.StartNew();
                try
                {
                    while (!isClosed)
                    {
                        var read = await stream.ReadAsync(report, 0, report.Length).ConfigureAwait(false);
                        if (read == 0)
                        {
                            break;
                        }

                        var parsed = SonyReport.Parse(report, isDualSense);
                        if (parsed.HasValue)
                        {
                            lock (stateLock)
                            {
                                state = parsed;
                                sensors = SonyReport.ParseSensors(report, isDualSense, parsed.Value, gyro, clock.Elapsed.TotalSeconds);
                            }
                        }

                        if (readIntervalMs > 0)
                        {
                            await Task.Delay(readIntervalMs).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception)
                {
                    // The controller was disconnected or the reader was stopped.
                }

                Dispose();
            }

            public void Dispose()
            {
                isClosed = true;
                stream.Dispose();
            }
        }
    }

    /// <summary>Everything pressed on a PlayStation controller.</summary>
    internal struct PadState
    {
        public const uint Square = 1 << 4, Cross = 1 << 5, Circle = 1 << 6, Triangle = 1 << 7;
        public const uint L1 = 1 << 8, R1 = 1 << 9, L2 = 1 << 10, R2 = 1 << 11, Create = 1 << 12, Options = 1 << 13, L3 = 1 << 14, R3 = 1 << 15;
        public const uint Guide = 1 << 16, Touchpad = 1 << 17;
        public const uint Up = 1 << 20, Right = 1 << 21, Down = 1 << 22, Left = 1 << 23;

        public static readonly PadState Neutral = new PadState();

        public uint Buttons;
        /// <summary>Sticks from -32768 to 32767, up and left are negative.</summary>
        public short LeftX, LeftY, RightX, RightY;
    }

    internal struct TouchPoint
    {
        public bool IsDown;
        /// <summary>Stays the same until the finger is lifted.</summary>
        public int Id;
        /// <summary>From 0 at the top left to 1 at the bottom right.</summary>
        public double X, Y;
    }

    /// <summary>What a PlayStation controller reports besides its buttons and sticks.</summary>
    internal struct PadSensors
    {
        public PadState Pad;
        public TouchPoint First, Second;
        /// <summary>How far the controller was turned since it was opened, in degrees. Left and up are positive.</summary>
        public double Yaw, Pitch;

        public bool IsTouched => First.IsDown || Second.IsDown;
    }

    /// <summary>
    /// Adds up the turning speeds of the motion sensor. A sensor at rest reports a small speed too, which differs per
    /// controller, so it is measured whenever the controller lies still.
    /// </summary>
    internal class GyroTracker
    {
        // The nominal scale. The exact one is stored in each controller, but the difference is not noticeable here.
        private const double UnitsPerDegree = 16.4;
        private const double SteadySpeed = 1.5;
        private const double MaxRestSpeed = 4;
        private const double SteadySeconds = 0.5;
        private const double AverageSeconds = 0.3;
        private const double MaxGapSeconds = 0.05;

        // Below this speed, movement is weakened, so that a trembling hand does not move the cursor.
        private const double CalmSpeed = 1;

        private double lastTime = double.NaN;
        private double steadyFor;
        private double averageYaw, averagePitch;
        private double restYaw, restPitch;

        public double Yaw { get; private set; }
        public double Pitch { get; private set; }

        public void Add(short rawYaw, short rawPitch, double time)
        {
            var yaw = rawYaw / UnitsPerDegree;
            var pitch = rawPitch / UnitsPerDegree;
            if (double.IsNaN(lastTime))
            {
                lastTime = time;
                averageYaw = yaw;
                averagePitch = pitch;
                return;
            }

            var seconds = Math.Min(time - lastTime, MaxGapSeconds);
            lastTime = time;
            averageYaw += (yaw - averageYaw) * seconds / AverageSeconds;
            averagePitch += (pitch - averagePitch) * seconds / AverageSeconds;
            var isSteady = Math.Abs(yaw - averageYaw) < SteadySpeed && Math.Abs(pitch - averagePitch) < SteadySpeed
                && Math.Abs(averageYaw) < MaxRestSpeed && Math.Abs(averagePitch) < MaxRestSpeed;
            steadyFor = isSteady ? steadyFor + seconds : 0;
            if (steadyFor >= SteadySeconds)
            {
                restYaw = averageYaw;
                restPitch = averagePitch;
            }

            Yaw += Calm(yaw - restYaw) * seconds;
            Pitch += Calm(pitch - restPitch) * seconds;
        }

        private static double Calm(double speed)
        {
            return speed * Math.Min(1, Math.Abs(speed) / CalmSpeed);
        }
    }

    /// <summary>Finds the buttons, sticks, fingers and motion in the reports of Sony controllers.</summary>
    internal static class SonyReport
    {
        public const int MinLength = 10;
        private const int UsbLength = 64;
        private const double TouchWidth = 1920;
        private const double DualSenseTouchHeight = 1080;
        private const double DualShockTouchHeight = 942;

        // The D-pad is a direction: 0 is up, then clockwise in eighths of a turn. 8 means not pressed.
        private static readonly uint[] Directions =
        {
            PadState.Up, PadState.Up | PadState.Right, PadState.Right, PadState.Right | PadState.Down,
            PadState.Down, PadState.Down | PadState.Left, PadState.Left, PadState.Left | PadState.Up
        };

        /// <summary>What is pressed, or null for a report without buttons.</summary>
        public static PadState? Parse(byte[] report, bool isDualSense)
        {
            // The positions of the first stick value and of the byte with the D-pad and the face buttons.
            int sticks;
            int first;
            switch (report[0])
            {
                case 0x01:
                    // A DualSense sends the short DualShock 4 layout over Bluetooth until a program asks for more.
                    sticks = 1;
                    first = isDualSense && report.Length == UsbLength ? 8 : 5;
                    break;
                case 0x31 when isDualSense:
                    sticks = 2;
                    first = 9;
                    break;
                case 0x11 when !isDualSense:
                    sticks = 3;
                    first = 7;
                    break;
                default:
                    return null;
            }

            if (report.Length < first + 3)
            {
                return null;
            }

            var direction = report[first] & 0x0F;
            var dpad = direction < Directions.Length ? Directions[direction] : 0;
            var faceButtons = (uint)(report[first] & 0xF0);
            var shoulderButtons = (uint)report[first + 1] << 8;

            // The rest of this byte is a counter, or extra buttons of the DualSense Edge.
            var systemButtons = (uint)(report[first + 2] & 0x03) << 16;
            return new PadState
            {
                Buttons = dpad | faceButtons | shoulderButtons | systemButtons,
                LeftX = Stick(report[sticks]),
                LeftY = Stick(report[sticks + 1]),
                RightX = Stick(report[sticks + 2]),
                RightY = Stick(report[sticks + 3])
            };
        }

        /// <summary>The fingers and the motion in a report that has buttons, or null for a short report without them.</summary>
        public static PadSensors? ParseSensors(byte[] report, bool isDualSense, PadState pad, GyroTracker gyro, double time)
        {
            var sticks = report[0] == 0x01 ? 1 : isDualSense ? 2 : 3;
            var motion = sticks + (isDualSense ? 15 : 12);
            var touch = sticks + (isDualSense ? 32 : 34);
            if (report.Length < UsbLength || report.Length < touch + 8)
            {
                return null;
            }

            if (!isDualSense)
            {
                // A DualShock 4 sends up to four moments of the touchpad at once, the newest one last.
                var moments = Math.Min((int)report[sticks + 32], report[0] == 0x01 ? 3 : 4);
                touch += Math.Max(moments - 1, 0) * 9;
            }

            gyro.Add(BitConverter.ToInt16(report, motion + 2), BitConverter.ToInt16(report, motion), time);
            var height = isDualSense ? DualSenseTouchHeight : DualShockTouchHeight;
            return new PadSensors
            {
                Pad = pad,
                First = Touch(report, touch, height),
                Second = Touch(report, touch + 4, height),
                Yaw = gyro.Yaw,
                Pitch = gyro.Pitch
            };
        }

        private static TouchPoint Touch(byte[] report, int position, double height)
        {
            var x = report[position + 1] | (report[position + 2] & 0x0F) << 8;
            var y = report[position + 2] >> 4 | report[position + 3] << 4;
            return new TouchPoint
            {
                IsDown = (report[position] & 0x80) == 0,
                Id = report[position] & 0x7F,
                X = Math.Min(x / TouchWidth, 1),
                Y = Math.Min(y / height, 1)
            };
        }

        private static short Stick(byte value)
        {
            return (short)((value - 128) * 256);
        }
    }

    internal static class HidNative
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ_WRITE = 3;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        private const uint DIGCF_PRESENT = 2;
        private const uint DIGCF_DEVICEINTERFACE = 16;
        private const int HIDP_STATUS_SUCCESS = 0x00110000;

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 29)] public ushort[] Rest;
        }

        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
        [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);
        [DllImport("hid.dll")] public static extern bool HidD_SetNumInputBuffers(SafeFileHandle device, int count);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int needed, IntPtr info);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        public static List<string> DevicePaths()
        {
            var paths = new List<string>();
            HidD_GetHidGuid(out var guid);
            var set = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (set == new IntPtr(-1))
            {
                return paths;
            }

            try
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                for (var i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data); i++)
                {
                    SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out var needed, IntPtr.Zero);
                    if (needed <= 0)
                    {
                        continue;
                    }

                    var detail = Marshal.AllocHGlobal(needed);
                    try
                    {
                        // The size of the fixed part of the structure, which differs between 32 and 64 bit.
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, needed, out _, IntPtr.Zero))
                        {
                            paths.Add(Marshal.PtrToStringUni(detail + 4));
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }

            return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static SafeFileHandle OpenShared(string path, out int error)
        {
            var handle = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            error = handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
            if (!handle.IsInvalid)
            {
                return handle;
            }

            handle.Dispose();
            return null;
        }

        public static int InputReportLength(SafeFileHandle device)
        {
            if (!HidD_GetPreparsedData(device, out var data))
            {
                return 0;
            }

            try
            {
                return HidP_GetCaps(data, out var caps) == HIDP_STATUS_SUCCESS ? caps.InputReportByteLength : 0;
            }
            finally
            {
                HidD_FreePreparsedData(data);
            }
        }
    }
}
