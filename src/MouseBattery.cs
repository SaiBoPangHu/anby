using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AnbyPet
{
    internal struct MouseBatteryReading
    {
        internal bool Detected, Charging;
        internal int? Percent;
    }

    internal static class MouseBattery
    {
        private const string AusdomInterfacePrefix = @"\\?\hid#vid_363c&pid_";
        private const ushort VendorPage = 0xffa0, MouseControlUsage = 2;
        private const byte OutputReport = 0x0b, InputReport = 0x0a, ReadDeviceInfo = 0x13;
        private const int ResponseBytes = 22, TimeoutMs = 800;
        private const uint ReadWrite = 0xc0000000, OverlappedIo = 0x40000000;

        internal static MouseBatteryReading Read()
        {
            var interfaces = ActiveInterfaces();
            bool detected = false;
            // Prefer the cable while charging even if the wireless receiver is still plugged in.
            foreach (var product in new[] { "ff9a", "ff9b" })
            {
                foreach (string path in interfaces)
                {
                    if (!path.StartsWith(AusdomInterfacePrefix + product, StringComparison.OrdinalIgnoreCase)) continue;
                    detected = true;
                    HidCaps caps;
                    if (!ReadCaps(path, out caps) || caps.UsagePage != VendorPage || caps.Usage != MouseControlUsage ||
                        caps.InputLength < ResponseBytes || caps.InputLength > 512 ||
                        caps.OutputLength < 64 || caps.OutputLength > 512) continue;
                    var reading = Query(path, caps);
                    if (reading.HasValue) return reading.Value;
                }
            }
            return new MouseBatteryReading { Detected = detected };
        }

        private static string[] ActiveInterfaces()
        {
            Guid id;
            HidD_GetHidGuid(out id);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                uint length;
                if (CM_Get_Device_Interface_List_Size(out length, ref id, null, 0) != 0 ||
                    length < 2 || length > 128 * 1024) break;
                var buffer = new char[length];
                uint status = CM_Get_Device_Interface_List(ref id, null, buffer, length, 0);
                if (status == 0) return new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                if (status != 0x1a) break; // CR_BUFFER_SMALL after a device is plugged in.
            }
            return new string[0];
        }

        private static bool ReadCaps(string path, out HidCaps caps)
        {
            caps = new HidCaps();
            using (var handle = Open(path, 0, 0))
            {
                IntPtr data;
                if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out data)) return false;
                try { return HidP_GetCaps(data, out caps) == 0x00110000; }
                finally { HidD_FreePreparsedData(data); }
            }
        }

        private static MouseBatteryReading? Query(string path, HidCaps caps)
        {
            using (var handle = Open(path, ReadWrite, OverlappedIo))
            {
                if (handle.IsInvalid) return null;
                // The AUSDOM Hub device-info query carries the battery and charging fields.
                var request = new byte[caps.OutputLength];
                request[0] = OutputReport;
                request[1] = ReadDeviceInfo;
                var clock = Stopwatch.StartNew();
                if (Transfer(handle, request, true, TimeoutMs) != request.Length) return null;
                var response = new byte[caps.InputLength];
                int remaining;
                while ((remaining = TimeoutMs - (int)clock.ElapsedMilliseconds) > 0)
                {
                    int count = Transfer(handle, response, false, remaining);
                    if (count == 0) return null;
                    var reading = Decode(response, count);
                    if (reading.HasValue) return reading;
                }
                return null;
            }
        }

        internal static MouseBatteryReading? Decode(byte[] report, int count)
        {
            if (report == null || count < ResponseBytes || count > report.Length ||
                report[0] != InputReport || report[1] != ReadDeviceInfo || report[3] != 0 || report[18] > 100) return null;
            int percent = report[18];
            return new MouseBatteryReading
            {
                Detected = true,
                Percent = percent,
                Charging = report[20] != 1 && percent < 100 && report[17] == 1
            };
        }

        private static SafeFileHandle Open(string path, uint access, uint flags)
        {
            return CreateFile(path, access, 3, IntPtr.Zero, 3, flags, IntPtr.Zero);
        }

        private static int Transfer(SafeFileHandle handle, byte[] buffer, bool writing, int timeout)
        {
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset))
            {
                var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                var operation = new IoOperation { Event = ready.SafeWaitHandle.DangerousGetHandle() };
                var state = IntPtr.Zero;
                try
                {
                    state = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(IoOperation)));
                    Marshal.StructureToPtr(operation, state, false);
                    var bytes = pin.AddrOfPinnedObject();
                    uint transferred;
                    bool complete = writing
                        ? WriteFile(handle, bytes, (uint)buffer.Length, out transferred, state)
                        : ReadFile(handle, bytes, (uint)buffer.Length, out transferred, state);
                    if (complete) return (int)transferred;
                    if (Marshal.GetLastWin32Error() != 997) return 0; // ERROR_IO_PENDING
                    if (ready.WaitOne(timeout))
                        return GetOverlappedResult(handle, state, out transferred, false) ? (int)transferred : 0;
                    CancelIoEx(handle, state);
                    // The HID driver must finish with the buffer before it can be unpinned.
                    GetOverlappedResult(handle, state, out transferred, true);
                    return 0;
                }
                finally
                {
                    if (state != IntPtr.Zero) Marshal.FreeHGlobal(state);
                    pin.Free();
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HidCaps
        {
            internal ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] internal ushort[] Reserved;
            internal ushort LinkNodes, InputButtons, InputValues, InputIndices,
                OutputButtons, OutputValues, OutputIndices, FeatureButtons, FeatureValues, FeatureIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoOperation
        {
            internal IntPtr Status, Transferred;
            internal uint Offset, OffsetHigh;
            internal IntPtr Event;
        }

        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid id);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_Interface_List_Size(out uint length, ref Guid id, string instance, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_Interface_List(ref Guid id, string instance,
            [Out] char[] buffer, uint length, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle handle, IntPtr buffer, uint length, out uint read, IntPtr operation);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle handle, IntPtr buffer, uint length, out uint written, IntPtr operation);
        [DllImport("kernel32.dll")]
        private static extern bool GetOverlappedResult(SafeFileHandle handle, IntPtr operation, out uint transferred, bool wait);
        [DllImport("kernel32.dll")] private static extern bool CancelIoEx(SafeFileHandle handle, IntPtr operation);
    }
}
