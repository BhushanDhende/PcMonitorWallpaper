using System;
using System.Globalization;
using System.Windows.Forms;

namespace PcMonitorWallpaper
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Win32Native.SetProcessDPIAware();

            if (args != null && args.Length > 0 && string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                return RunSelfTest();
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new WallpaperForm());
            return 0;
        }

        private static int RunSelfTest()
        {
            TelemetrySnapshot snap = new TelemetrySnapshot();
            AfterburnerReader ab = new AfterburnerReader();
            RtssReader rtss = new RtssReader();

            ab.ReadInto(snap, -1, true);
            rtss.ReadInto(snap);

            Console.WriteLine("Self-test OK");
            Console.WriteLine("Afterburner connected: " + snap.AfterburnerConnected);
            Console.WriteLine("RTSS connected: " + snap.RtssConnected);
            Console.WriteLine("Sensors count: " + snap.AllSensors.Count);
            Console.WriteLine("Total RAM (GB): " + (snap.RamTotalGb.HasValue ? snap.RamTotalGb.Value.ToString("0.00", CultureInfo.InvariantCulture) : "N/A"));
            if (!string.IsNullOrEmpty(snap.SelectedGpuName))
            {
                Console.WriteLine("Selected GPU: " + snap.SelectedGpuName);
            }
            Console.WriteLine("CPU Load: " + (snap.CpuLoad.HasValue ? snap.CpuLoad.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "N/A"));
            Console.WriteLine("CPU Temp: " + (snap.CpuTemp.HasValue ? snap.CpuTemp.Value.ToString("0.0", CultureInfo.InvariantCulture) + " C" : "N/A"));
            Console.WriteLine("CPU Power: " + (snap.CpuPower.HasValue ? snap.CpuPower.Value.ToString("0.0", CultureInfo.InvariantCulture) + " W" : "N/A"));
            Console.WriteLine("GPU Load: " + (snap.GpuLoad.HasValue ? snap.GpuLoad.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "N/A"));
            Console.WriteLine("GPU Temp: " + (snap.GpuTemp.HasValue ? snap.GpuTemp.Value.ToString("0.0", CultureInfo.InvariantCulture) + " C" : "N/A"));
            Console.WriteLine("GPU Power: " + (snap.GpuPower.HasValue ? snap.GpuPower.Value.ToString("0.0", CultureInfo.InvariantCulture) + " W" : "N/A"));
            Console.WriteLine("VRAM: " + (snap.VramUsedGb.HasValue ? snap.VramUsedGb.Value.ToString("0.00", CultureInfo.InvariantCulture) : "N/A") + " / " + (snap.VramTotalGb.HasValue ? snap.VramTotalGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " GB" : "N/A"));
            Console.WriteLine("RAM Used: " + (snap.RamUsedGb.HasValue ? snap.RamUsedGb.Value.ToString("0.00", CultureInfo.InvariantCulture) + " GB" : "N/A"));

            DesktopVisibilityDetector detector = new DesktopVisibilityDetector();
            System.Drawing.Rectangle scr = Screen.PrimaryScreen.Bounds;
            string blocker;
            bool blocked = detector.HasBlockingWindow(IntPtr.Zero, scr.X, scr.Y, scr.Width, scr.Height, false, out blocker);
            Console.WriteLine("Desktop clear (no open windows): " + (!blocked) + (blocked ? " (open window: " + blocker + ")" : ""));
            return 0;
        }
    }
}
