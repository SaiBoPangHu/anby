using System;
using System.Runtime.InteropServices;

namespace AnbyPet
{
    internal static class RawMouse
    {
        internal const int InputMessage = 0x00ff;
        private const uint ReadInput = 0x10000003, InputSink = 0x100, RemoveDevice = 1;
        private const ushort ButtonDown = 0x0001 | 0x0004 | 0x0010;
        private static readonly uint DeviceSize = (uint)Marshal.SizeOf(typeof(InputDevice));
        private static readonly uint HeaderSize = (uint)Marshal.SizeOf(typeof(InputHeader));
        private static readonly uint MouseSize = (uint)Marshal.SizeOf(typeof(MouseInput));

        internal static bool Listen(IntPtr window)
        {
            var device = new InputDevice
            {
                UsagePage = 1,
                Usage = 2,
                Flags = window == IntPtr.Zero ? RemoveDevice : InputSink,
                Target = window
            };
            return RegisterRawInputDevices(ref device, 1, DeviceSize);
        }

        internal static bool IsButtonPress(IntPtr input)
        {
            MouseInput mouse;
            uint bytes = MouseSize;
            return GetRawInputData(input, ReadInput, out mouse, ref bytes, HeaderSize) == MouseSize &&
                mouse.Header.Type == 0 && (mouse.Buttons & ButtonDown) != 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InputDevice
        {
            internal ushort UsagePage, Usage;
            internal uint Flags;
            internal IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InputHeader
        {
            internal uint Type, Size;
            internal IntPtr Device, MessageData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            internal InputHeader Header;
            internal ushort Flags, Padding, Buttons, ButtonData;
            internal uint RawButtons;
            internal int X, Y;
            internal uint ExtraInfo;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices(ref InputDevice device, uint count, uint size);

        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr input, uint command, out MouseInput mouse, ref uint bytes, uint headerSize);
    }
}
