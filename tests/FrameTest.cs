// Manual Direct3D 11 fixture, for an isolated desktop only. Accepts 30 or 60 FPS.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class FrameTest
{
    [STAThread]
    private static int Main(string[] args)
    {
        int target;
        if (args.Length != 1 || !int.TryParse(args[0], out target) || (target != 30 && target != 60)) return 3;
        using (var window = new Form { Text = "AnbyPet FPS test", ClientSize = new Size(320,180),
            StartPosition = FormStartPosition.CenterScreen, TopMost = true })
        {
            window.Show();
            window.Activate();
            Application.DoEvents();
            var config = new SwapChainDesc
            {
                Buffer = new ModeDesc { Width = 320, Height = 180, Format = 28 },
                Samples = new SampleDesc { Count = 1 },
                BufferUsage = 32, BufferCount = 2, Window = window.Handle, Windowed = 1, SwapEffect = 4
            };
            IntPtr chain, device, context;
            uint featureLevel;
            int error = D3D11CreateDeviceAndSwapChain(IntPtr.Zero, 1, IntPtr.Zero, 0, IntPtr.Zero, 0,
                7, ref config, out chain, out device, out featureLevel, out context);
            if (error < 0)
            {
                Console.WriteLine("ERROR " + error.ToString("X8"));
                return 1;
            }
            try
            {
                var present = (Present)Marshal.GetDelegateForFunctionPointer(
                    Marshal.ReadIntPtr(Marshal.ReadIntPtr(chain), 8 * IntPtr.Size), typeof(Present));
                Console.WriteLine("READY");
                var clock = Stopwatch.StartNew();
                long period = Stopwatch.Frequency / target;
                long next = 0;
                while (window.Visible && clock.Elapsed.TotalSeconds < 12)
                {
                    Application.DoEvents();
                    long now = clock.ElapsedTicks;
                    if (now < next)
                    {
                        Thread.Sleep(1);
                        continue;
                    }
                    next = now > next + period ? now + period : next + period;
                    if (present(chain, 0, 0) < 0) return 2;
                }
                return 0;
            }
            finally
            {
                Marshal.Release(context);
                Marshal.Release(device);
                Marshal.Release(chain);
            }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Present(IntPtr self, uint syncInterval, uint flags);
    [StructLayout(LayoutKind.Sequential)]
    private struct ModeDesc { public uint Width, Height, RateNumerator, RateDenominator, Format, Scanline, Scaling; }
    [StructLayout(LayoutKind.Sequential)]
    private struct SampleDesc { public uint Count, Quality; }
    [StructLayout(LayoutKind.Sequential)]
    private struct SwapChainDesc
    {
        public ModeDesc Buffer;
        public SampleDesc Samples;
        public uint BufferUsage, BufferCount;
        public IntPtr Window;
        public uint Windowed, SwapEffect, Flags;
    }
    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter, uint driverType,
        IntPtr software, uint flags, IntPtr featureLevels, uint levels, uint version,
        ref SwapChainDesc desc, out IntPtr chain, out IntPtr device, out uint level, out IntPtr context);
}
