using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace PcMonitorWallpaper
{
    internal static class Win32Native
    {
        internal const int WS_EX_LAYERED = 0x00080000;
        internal const int WS_EX_TRANSPARENT = 0x00000020;
        internal const int WS_EX_TOOLWINDOW = 0x00000080;
        internal const int WS_EX_NOACTIVATE = 0x08000000;
        internal const int GWL_EXSTYLE = -20;

        internal const int WM_WINDOWPOSCHANGING = 0x0046;
        internal const uint SWP_NOSIZE = 0x0001;
        internal const uint SWP_NOMOVE = 0x0002;
        internal const uint SWP_NOACTIVATE = 0x0010;
        internal static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        internal const int SW_HIDE = 0;
        internal const int SW_SHOWNA = 8;
        internal const int DWMWA_CLOAKED = 14;

        internal delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        internal const int ULW_ALPHA = 0x00000002;
        internal const byte AC_SRC_OVER = 0x00;
        internal const byte AC_SRC_ALPHA = 0x01;
        internal const uint BI_RGB = 0;
        internal const uint DIB_RGB_COLORS = 0;

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT
        {
            public int X;
            public int Y;
            public POINT(int x, int y) { this.X = x; this.Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SIZE
        {
            public int Width;
            public int Height;
            public SIZE(int w, int h) { this.Width = w; this.Height = h; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        internal struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("user32.dll")]
        internal static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool UpdateLayeredWindow(
            IntPtr hwnd,
            IntPtr hdcDst,
            ref POINT pptDst,
            ref SIZE psize,
            IntPtr hdcSrc,
            ref POINT pprSrc,
            int crKey,
            ref BLENDFUNCTION pblend,
            int dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        internal static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));
        }

        internal static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        {
            return IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
        }

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        internal static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        internal static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        internal static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        internal static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        internal static extern IntPtr CreateDIBSection(
            IntPtr hdc,
            ref BITMAPINFO pbmi,
            uint iUsage,
            out IntPtr ppvBits,
            IntPtr hSection,
            uint dwOffset);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        internal static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        internal static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        internal static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        internal static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        internal static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;

            public MEMORYSTATUSEX()
            {
                this.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        private static readonly MEMORYSTATUSEX ReusableMemStatus = new MEMORYSTATUSEX();

        internal static bool GetPhysicalMemoryGb(out double totalGb, out double usedGb)
        {
            totalGb = 0.0;
            usedGb = 0.0;
            if (GlobalMemoryStatusEx(ReusableMemStatus))
            {
                const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
                totalGb = ReusableMemStatus.ullTotalPhys / bytesPerGb;
                usedGb = (ReusableMemStatus.ullTotalPhys - ReusableMemStatus.ullAvailPhys) / bytesPerGb;
                return true;
            }
            return false;
        }
    }

    internal sealed class SensorSample
    {
        public string Name;
        public string Units;
        public float Value;
        public uint GpuIndex;
    }

    internal sealed class GpuDeviceInfo
    {
        public int Index;
        public string DeviceName;
        public double MemTotalGb;
    }

    internal sealed class TelemetrySnapshot
    {
        public bool AfterburnerConnected;
        public bool RtssConnected;
        public string SelectedGpuName;
        public string ActiveProcessName;

        public float? CpuLoad;
        public float? CpuTemp;
        public float? CpuPower;
        public float? CpuClockGhz;

        public float? GpuLoad;
        public float? GpuTemp;
        public float? GpuHotSpot;
        public float? GpuPower;
        public float? GpuClockMhz;
        public float? VramUsedGb;
        public float? VramTotalGb;

        public float? RamUsedGb;
        public float? RamTotalGb;

        public float? Fps;
        public float? AvgFps;
        public float? FrameTimeMs;

        public List<SensorSample> AllSensors;
        public List<GpuDeviceInfo> Gpus;

        public TelemetrySnapshot()
        {
            this.AllSensors = new List<SensorSample>();
            this.Gpus = new List<GpuDeviceInfo>();
            this.SelectedGpuName = string.Empty;
            this.ActiveProcessName = string.Empty;
        }

        public void Reset()
        {
            this.AfterburnerConnected = false;
            this.RtssConnected = false;
            this.SelectedGpuName = string.Empty;
            this.ActiveProcessName = string.Empty;

            this.CpuLoad = null;
            this.CpuTemp = null;
            this.CpuPower = null;
            this.CpuClockGhz = null;

            this.GpuLoad = null;
            this.GpuTemp = null;
            this.GpuHotSpot = null;
            this.GpuPower = null;
            this.GpuClockMhz = null;
            this.VramUsedGb = null;
            this.VramTotalGb = null;

            this.RamUsedGb = null;
            this.RamTotalGb = null;

            this.Fps = null;
            this.AvgFps = null;
            this.FrameTimeMs = null;

            this.AllSensors.Clear();
            this.Gpus.Clear();
        }
    }

    /// <summary>
    /// Low-overhead MSI Afterburner shared memory reader (MAHMSharedMemory) using reusable buffers.
    /// </summary>
    internal sealed class AfterburnerReader
    {
        private const string MapName = "MAHMSharedMemory";
        private const int MaxStringLen = 260;

        private static readonly string[] GpuPrefixes = new string[]
        {
            "gpu1 ", "gpu2 ", "gpu3 ", "gpu4 ", "gpu5 ", "gpu6 ", "gpu7 ", "gpu8 "
        };

        private byte[] entryBuffer = new byte[1324];
        private byte[] strBuffer = new byte[MaxStringLen];

        public bool ReadInto(TelemetrySnapshot snapshot, int gpuIndexOverride, bool collectDiagnostics)
        {
            double totalRam;
            double usedRam;
            bool hasWinRam = Win32Native.GetPhysicalMemoryGb(out totalRam, out usedRam);
            if (hasWinRam && totalRam > 0.1)
            {
                snapshot.RamTotalGb = (float)totalRam;
            }

            bool ok = false;
            try
            {
                using (MemoryMappedFile mmf = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read))
                using (MemoryMappedViewAccessor view = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                {
                    if (view.Capacity < 32)
                    {
                        return false;
                    }

                    uint signature = view.ReadUInt32(0);
                    if (signature != 0x4D41484Du)
                    {
                        return false;
                    }

                    uint headerSize = view.ReadUInt32(8);
                    uint entryCount = view.ReadUInt32(12);
                    uint entrySize = view.ReadUInt32(16);
                    uint gpuCount = view.ReadUInt32(24);
                    uint gpuEntrySize = view.ReadUInt32(28);

                    if (headerSize < 32 || entrySize < 1316 || entryCount > 4096)
                    {
                        return false;
                    }

                    snapshot.AfterburnerConnected = true;

                    long gpuBaseOffset = (long)headerSize + ((long)entryCount * entrySize);
                    for (int g = 0; g < gpuCount && g < 16; g++)
                    {
                        long gOffset = gpuBaseOffset + ((long)g * gpuEntrySize);
                        if (gOffset + gpuEntrySize > view.Capacity)
                        {
                            break;
                        }

                        string deviceName = ReadAnsiString(view, gOffset + (MaxStringLen * 2));
                        uint memAmountKb = gpuEntrySize >= 1304 ? view.ReadUInt32(gOffset + (MaxStringLen * 5)) : 0;

                        GpuDeviceInfo info = new GpuDeviceInfo();
                        info.Index = g;
                        info.DeviceName = deviceName;
                        info.MemTotalGb = memAmountKb > 0 ? (memAmountKb / (1024.0 * 1024.0)) : 0.0;
                        snapshot.Gpus.Add(info);
                    }

                    int preferredGpu = ChoosePreferredGpu(snapshot.Gpus, gpuIndexOverride);
                    if (preferredGpu >= 0 && preferredGpu < snapshot.Gpus.Count)
                    {
                        snapshot.SelectedGpuName = snapshot.Gpus[preferredGpu].DeviceName;
                        if (snapshot.Gpus[preferredGpu].MemTotalGb > 0.1)
                        {
                            snapshot.VramTotalGb = (float)snapshot.Gpus[preferredGpu].MemTotalGb;
                        }
                    }

                    if (this.entryBuffer.Length < entrySize)
                    {
                        this.entryBuffer = new byte[entrySize];
                    }

                    float cpuCoreClockSum = 0f;
                    int cpuCoreClockCount = 0;
                    float cpuCoreUsageSum = 0f;
                    int cpuCoreUsageCount = 0;

                    for (int i = 0; i < entryCount; i++)
                    {
                        long offset = (long)headerSize + ((long)i * entrySize);
                        if (offset + entrySize > view.Capacity)
                        {
                            break;
                        }

                        view.ReadArray(offset, this.entryBuffer, 0, (int)entrySize);

                        float rawData = BitConverter.ToSingle(this.entryBuffer, 1300);
                        if (float.IsNaN(rawData) || float.IsInfinity(rawData) || rawData > 1e30f || rawData < -1e30f)
                        {
                            continue;
                        }

                        string name = ExtractAnsi(this.entryBuffer, 0, MaxStringLen).Trim();
                        string units = ExtractAnsi(this.entryBuffer, 260, MaxStringLen).Trim();
                        uint gpuIdx = entrySize >= 1320 ? BitConverter.ToUInt32(this.entryBuffer, 1316) : 0xFFFFFFFFu;

                        if (collectDiagnostics)
                        {
                            SensorSample sample = new SensorSample();
                            sample.Name = name;
                            sample.Units = units;
                            sample.Value = rawData;
                            sample.GpuIndex = gpuIdx;
                            snapshot.AllSensors.Add(sample);
                        }

                        float maxLimit = BitConverter.ToSingle(this.entryBuffer, 1308);
                        if (float.IsNaN(maxLimit) || float.IsInfinity(maxLimit) || maxLimit > 1e30f || maxLimit < -1e30f)
                        {
                            maxLimit = 0f;
                        }

                        MapSingleSensor(
                            snapshot, name, units, rawData, maxLimit, gpuIdx,
                            preferredGpu, ref cpuCoreClockSum, ref cpuCoreClockCount,
                            ref cpuCoreUsageSum, ref cpuCoreUsageCount);
                    }

                    if (!snapshot.CpuLoad.HasValue && cpuCoreUsageCount > 0)
                    {
                        snapshot.CpuLoad = cpuCoreUsageSum / cpuCoreUsageCount;
                    }
                    if (!snapshot.CpuClockGhz.HasValue && cpuCoreClockCount > 0)
                    {
                        snapshot.CpuClockGhz = cpuCoreClockSum / cpuCoreClockCount;
                    }

                    ok = true;
                }
            }
            catch (FileNotFoundException)
            {
                ok = false;
            }
            catch (Exception)
            {
                ok = false;
            }

            if (!snapshot.RamUsedGb.HasValue && hasWinRam)
            {
                snapshot.RamUsedGb = (float)usedRam;
            }
            return ok;
        }

        private static void MapSingleSensor(
            TelemetrySnapshot snap,
            string name,
            string units,
            float value,
            float maxLimit,
            uint gpuIndex,
            int preferredGpu,
            ref float cpuCoreClockSum,
            ref int cpuCoreClockCount,
            ref float cpuCoreUsageSum,
            ref int cpuCoreUsageCount)
        {
            if (string.Equals(name, "CPU usage", StringComparison.OrdinalIgnoreCase))
            {
                if (!snap.CpuLoad.HasValue) snap.CpuLoad = value;
                return;
            }
            if (name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase) && name.EndsWith("usage", StringComparison.OrdinalIgnoreCase))
            {
                cpuCoreUsageSum += value;
                cpuCoreUsageCount++;
                return;
            }
            if (string.Equals(name, "CPU temperature", StringComparison.OrdinalIgnoreCase))
            {
                if (!snap.CpuTemp.HasValue) snap.CpuTemp = value;
                return;
            }
            if (string.Equals(name, "CPU power", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "CPU package power", StringComparison.OrdinalIgnoreCase))
            {
                if (!snap.CpuPower.HasValue) snap.CpuPower = value;
                return;
            }
            if (string.Equals(name, "CPU clock", StringComparison.OrdinalIgnoreCase))
            {
                if (!snap.CpuClockGhz.HasValue) snap.CpuClockGhz = ToGhz(value, units);
                return;
            }
            if (name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase) && name.EndsWith("clock", StringComparison.OrdinalIgnoreCase))
            {
                cpuCoreClockSum += ToGhz(value, units);
                cpuCoreClockCount++;
                return;
            }
            if (string.Equals(name, "RAM usage", StringComparison.OrdinalIgnoreCase))
            {
                if (!snap.RamUsedGb.HasValue) snap.RamUsedGb = ToGb(value, units);
                return;
            }

            // FPS fallbacks from Afterburner
            if (string.Equals(name, "Framerate", StringComparison.OrdinalIgnoreCase))
            {
                if (!snap.Fps.HasValue && value > 0f) snap.Fps = value;
                return;
            }
            if (string.Equals(name, "Framerate Avg", StringComparison.OrdinalIgnoreCase))
            {
                if (!snap.AvgFps.HasValue && value > 0f) snap.AvgFps = value;
                return;
            }
            if (string.Equals(name, "Frametime", StringComparison.OrdinalIgnoreCase))
            {
                if (!snap.FrameTimeMs.HasValue && value > 0f) snap.FrameTimeMs = value;
                return;
            }

            bool isPreferredGpu = (gpuIndex == 0xFFFFFFFFu) || ((int)gpuIndex == preferredGpu) || (snap.Gpus.Count <= 1);
            if (!isPreferredGpu || !MatchesGpuIndexName(name, preferredGpu, snap.Gpus.Count))
            {
                return;
            }

            if (IsGpuSuffix(name, "usage"))
            {
                if (!snap.GpuLoad.HasValue) snap.GpuLoad = value;
            }
            else if (IsGpuSuffix(name, "temperature"))
            {
                if (!snap.GpuTemp.HasValue) snap.GpuTemp = value;
            }
            else if (IsGpuSuffix(name, "temperature 2") ||
                     name.IndexOf("hotspot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     name.IndexOf("hot spot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     name.IndexOf("junction", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (!snap.GpuHotSpot.HasValue) snap.GpuHotSpot = value;
            }
            else if (string.Equals(name, "Power", StringComparison.OrdinalIgnoreCase) || IsGpuSuffix(name, "power"))
            {
                if (!snap.GpuPower.HasValue) snap.GpuPower = value;
            }
            else if (string.Equals(name, "Core clock", StringComparison.OrdinalIgnoreCase) ||
                     IsGpuSuffix(name, "core clock") ||
                     IsGpuSuffix(name, "clock"))
            {
                if (!snap.GpuClockMhz.HasValue)
                {
                    snap.GpuClockMhz = string.Equals(units, "GHz", StringComparison.OrdinalIgnoreCase) ? value * 1000f : value;
                }
            }
            else if ((string.Equals(name, "Memory usage", StringComparison.OrdinalIgnoreCase) || IsGpuSuffix(name, "memory usage")) &&
                     name.IndexOf("process", StringComparison.OrdinalIgnoreCase) < 0)
            {
                if (!snap.VramUsedGb.HasValue)
                {
                    snap.VramUsedGb = ToGb(value, units);
                    if (!snap.VramTotalGb.HasValue && maxLimit > 0f)
                    {
                        float maxGb = ToGb(maxLimit, units);
                        if (maxGb > 0.1f) snap.VramTotalGb = maxGb;
                    }
                }
            }
        }

        private static int ChoosePreferredGpu(List<GpuDeviceInfo> gpus, int overrideIndex)
        {
            if (gpus.Count == 0) return 0;
            if (overrideIndex >= 0 && overrideIndex < gpus.Count) return overrideIndex;
            if (gpus.Count == 1) return 0;

            int bestIndex = 0;
            double bestScore = -1.0;
            for (int i = 0; i < gpus.Count; i++)
            {
                string dev = gpus[i].DeviceName ?? string.Empty;
                double score = gpus[i].MemTotalGb;
                if (dev.IndexOf("RX ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    dev.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    dev.IndexOf("GTX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    dev.IndexOf("ARC", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    score += 100.0;
                }
                if (dev.IndexOf("VEGA", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    score -= 10.0;
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIndex = i;
                }
            }
            return bestIndex;
        }

        private static bool MatchesGpuIndexName(string name, int preferredGpu, int gpuCount)
        {
            if (gpuCount <= 1) return true;
            for (int idx = 0; idx < GpuPrefixes.Length; idx++)
            {
                if (name.StartsWith(GpuPrefixes[idx], StringComparison.OrdinalIgnoreCase))
                {
                    return idx == preferredGpu;
                }
            }
            return true;
        }

        private static bool IsGpuSuffix(string name, string suffix)
        {
            if (name.StartsWith("GPU ", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(name.Substring(4), suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            for (int idx = 0; idx < GpuPrefixes.Length; idx++)
            {
                if (name.StartsWith(GpuPrefixes[idx], StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(name.Substring(GpuPrefixes[idx].Length), suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static float ToGhz(float value, string unit)
        {
            return string.Equals(unit, "GHz", StringComparison.OrdinalIgnoreCase) ? value : (value / 1000.0f);
        }

        private static float ToGb(float value, string unit)
        {
            if (string.Equals(unit, "GB", StringComparison.OrdinalIgnoreCase)) return value;
            if (string.Equals(unit, "KB", StringComparison.OrdinalIgnoreCase)) return value / (1024.0f * 1024.0f);
            return value / 1024.0f;
        }

        private string ReadAnsiString(MemoryMappedViewAccessor view, long offset)
        {
            view.ReadArray(offset, this.strBuffer, 0, MaxStringLen);
            return ExtractAnsi(this.strBuffer, 0, MaxStringLen);
        }

        private static string ExtractAnsi(byte[] buffer, int offset, int maxLen)
        {
            int end = offset;
            int limit = Math.Min(buffer.Length, offset + maxLen);
            while (end < limit && buffer[end] != 0)
            {
                end++;
            }
            return Encoding.Default.GetString(buffer, offset, end - offset);
        }
    }

    /// <summary>
    /// Low-overhead RivaTuner Statistics Server shared memory reader (RTSSSharedMemoryV2).
    /// </summary>
    internal sealed class RtssReader
    {
        private const string MapName = "RTSSSharedMemoryV2";
        private readonly byte[] nameBuf = new byte[260];

        private uint lastPid;
        private uint lastTime1;
        private DateTime lastChangeUtc = DateTime.MinValue;
        private double fpsSum;
        private int fpsSamples;

        public bool ReadInto(TelemetrySnapshot snapshot)
        {
            try
            {
                using (MemoryMappedFile mmf = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read))
                using (MemoryMappedViewAccessor view = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                {
                    if (view.Capacity < 36)
                    {
                        return false;
                    }

                    uint signature = view.ReadUInt32(0);
                    if (signature != 0x52545353u)
                    {
                        return false;
                    }

                    snapshot.RtssConnected = true;

                    uint appEntrySize = view.ReadUInt32(8);
                    uint appArrOffset = view.ReadUInt32(12);
                    uint appArrSize = view.ReadUInt32(16);

                    if (appEntrySize < 284 || appArrSize == 0 || appArrSize > 512)
                    {
                        return true;
                    }

                    uint bestPid = 0;
                    long bestOffset = 0;
                    uint bestTime0 = 0;
                    uint bestTime1 = 0;
                    uint bestFrames = 0;
                    uint bestFrameTime = 0;

                    for (int i = 0; i < appArrSize; i++)
                    {
                        long offset = (long)appArrOffset + ((long)i * appEntrySize);
                        if (offset + 284 > view.Capacity)
                        {
                            break;
                        }

                        uint pid = view.ReadUInt32(offset);
                        if (pid == 0)
                        {
                            continue;
                        }

                        uint time0 = view.ReadUInt32(offset + 268);
                        uint time1 = view.ReadUInt32(offset + 272);
                        uint frames = view.ReadUInt32(offset + 276);
                        uint frameTimeUs = view.ReadUInt32(offset + 280);

                        if (time1 > time0 && frames > 0 && (bestPid == 0 || time1 >= bestTime1))
                        {
                            bestPid = pid;
                            bestOffset = offset;
                            bestTime0 = time0;
                            bestTime1 = time1;
                            bestFrames = frames;
                            bestFrameTime = frameTimeUs;
                        }
                    }

                    DateTime now = DateTime.UtcNow;
                    if (bestPid == 0)
                    {
                        ResetAverage();
                        return true;
                    }

                    if (bestPid != this.lastPid)
                    {
                        this.lastPid = bestPid;
                        this.lastTime1 = bestTime1;
                        this.lastChangeUtc = now;
                        this.fpsSum = 0.0;
                        this.fpsSamples = 0;
                    }
                    else if (bestTime1 != this.lastTime1)
                    {
                        this.lastTime1 = bestTime1;
                        this.lastChangeUtc = now;
                    }
                    else if ((now - this.lastChangeUtc).TotalSeconds > 2.5)
                    {
                        ResetAverage();
                        return true;
                    }

                    double instantFps = (1000.0 * bestFrames) / (bestTime1 - bestTime0);
                    if (instantFps > 0.0 && instantFps < 10000.0)
                    {
                        this.fpsSum += instantFps;
                        this.fpsSamples++;

                        snapshot.ActiveProcessName = Path.GetFileName(ReadAnsi(view, bestOffset + 4));
                        snapshot.Fps = (float)instantFps;
                        snapshot.AvgFps = (float)(this.fpsSum / this.fpsSamples);
                        snapshot.FrameTimeMs = bestFrameTime > 0 ? (bestFrameTime / 1000.0f) : (float)(1000.0 / instantFps);
                    }

                    return true;
                }
            }
            catch (FileNotFoundException)
            {
                ResetAverage();
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void ResetAverage()
        {
            this.lastPid = 0;
            this.lastTime1 = 0;
            this.fpsSum = 0.0;
            this.fpsSamples = 0;
        }

        private string ReadAnsi(MemoryMappedViewAccessor view, long offset)
        {
            view.ReadArray(offset, this.nameBuf, 0, this.nameBuf.Length);
            int end = 0;
            while (end < this.nameBuf.Length && this.nameBuf[end] != 0)
            {
                end++;
            }
            return Encoding.Default.GetString(this.nameBuf, 0, end);
        }
    }

    /// <summary>
    /// Detects open, non-minimized user application windows so the overlay can auto-pause when the desktop is covered.
    /// </summary>
    internal sealed class DesktopVisibilityDetector
    {
        private readonly StringBuilder classBuf = new StringBuilder(128);
        private readonly Win32Native.EnumWindowsProc enumProc;

        private IntPtr selfHwnd;
        private int monLeft;
        private int monTop;
        private int monRight;
        private int monBottom;
        private bool fullscreenOnly;
        private bool foundBlockingWindow;
        private IntPtr blockingHwnd;

        public DesktopVisibilityDetector()
        {
            this.enumProc = new Win32Native.EnumWindowsProc(OnEnumWindow);
        }

        public bool HasBlockingWindow(IntPtr selfHandle, int left, int top, int width, int height, bool checkFullscreenOnly, out string blockingTitle)
        {
            this.selfHwnd = selfHandle;
            this.monLeft = left;
            this.monTop = top;
            this.monRight = left + width;
            this.monBottom = top + height;
            this.fullscreenOnly = checkFullscreenOnly;
            this.foundBlockingWindow = false;
            this.blockingHwnd = IntPtr.Zero;

            Win32Native.EnumWindows(this.enumProc, IntPtr.Zero);

            blockingTitle = string.Empty;
            if (this.foundBlockingWindow && this.blockingHwnd != IntPtr.Zero)
            {
                StringBuilder titleBuf = new StringBuilder(128);
                Win32Native.GetWindowText(this.blockingHwnd, titleBuf, titleBuf.Capacity);
                blockingTitle = titleBuf.ToString();
            }
            return this.foundBlockingWindow;
        }

        public bool HasBlockingWindowFast(IntPtr selfHandle, int left, int top, int width, int height, bool checkFullscreenOnly)
        {
            this.selfHwnd = selfHandle;
            this.monLeft = left;
            this.monTop = top;
            this.monRight = left + width;
            this.monBottom = top + height;
            this.fullscreenOnly = checkFullscreenOnly;
            this.foundBlockingWindow = false;
            this.blockingHwnd = IntPtr.Zero;

            Win32Native.EnumWindows(this.enumProc, IntPtr.Zero);
            return this.foundBlockingWindow;
        }

        private bool OnEnumWindow(IntPtr hwnd, IntPtr lParam)
        {
            if (hwnd == this.selfHwnd)
            {
                return true;
            }
            if (!Win32Native.IsWindowVisible(hwnd) || Win32Native.IsIconic(hwnd))
            {
                return true;
            }

            long exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            if ((exStyle & Win32Native.WS_EX_TOOLWINDOW) != 0 || (exStyle & Win32Native.WS_EX_NOACTIVATE) != 0)
            {
                return true;
            }

            int cloaked;
            if (Win32Native.DwmGetWindowAttribute(hwnd, Win32Native.DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0)
            {
                return true;
            }

            if (Win32Native.GetWindowTextLength(hwnd) == 0)
            {
                return true;
            }

            this.classBuf.Length = 0;
            Win32Native.GetClassName(hwnd, this.classBuf, this.classBuf.Capacity);
            string cls = this.classBuf.ToString();
            if (cls == "Progman" ||
                cls == "WorkerW" ||
                cls == "Shell_TrayWnd" ||
                cls == "Shell_SecondaryTrayWnd" ||
                cls == "Windows.UI.Core.CoreWindow" ||
                cls == "DummyDWMListenerWindow" ||
                cls == "EdgeUiInputTopWndClass" ||
                cls == "EdgeUiInputWndClass")
            {
                return true;
            }

            Win32Native.RECT rect;
            if (!Win32Native.GetWindowRect(hwnd, out rect))
            {
                return true;
            }

            int w = rect.Right - rect.Left;
            int h = rect.Bottom - rect.Top;
            if (w < 100 || h < 100)
            {
                return true;
            }

            // Must intersect target monitor
            if (rect.Right <= this.monLeft || rect.Left >= this.monRight ||
                rect.Bottom <= this.monTop || rect.Top >= this.monBottom)
            {
                return true;
            }

            if (this.fullscreenOnly)
            {
                int monW = this.monRight - this.monLeft;
                int monH = this.monBottom - this.monTop;
                bool coversScreen = rect.Left <= this.monLeft + 10 &&
                                    rect.Top <= this.monTop + 10 &&
                                    rect.Right >= this.monRight - 10 &&
                                    rect.Bottom >= this.monBottom - 50;
                if (!coversScreen || w < monW - 30 || h < monH - 70)
                {
                    return true;
                }
            }

            this.foundBlockingWindow = true;
            this.blockingHwnd = hwnd;
            return false; // Stop enumerating immediately on first match
        }
    }
}
