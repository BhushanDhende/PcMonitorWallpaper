using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PcMonitorWallpaper
{
    internal sealed class SparklineBuffer
    {
        private readonly float[] samples = new float[28];
        private int head;
        private int count;

        public int Count { get { return this.count; } }

        public void Push(float value)
        {
            this.samples[this.head] = value;
            this.head = (this.head + 1) % this.samples.Length;
            if (this.count < this.samples.Length)
            {
                this.count++;
            }
        }

        public float GetAt(int index)
        {
            int start = this.count < this.samples.Length ? 0 : this.head;
            int idx = (start + index) % this.samples.Length;
            return this.samples[idx];
        }
    }

    internal sealed class WallpaperForm : Form
    {
        private const string StartupRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupApprovedRunKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string StartupAppName = "PcMonitorWallpaper";
        private const int MaxHistorySamples = 28;
        private const int LineWidgetHeight = 44;

        private readonly AfterburnerReader afterburner;
        private readonly RtssReader rtss;
        private readonly DesktopVisibilityDetector visibilityDetector;
        private readonly AppSettings settings;
        private readonly Timer telemetryTimer;
        private readonly Timer animationTimer;
        private readonly Timer visibilityTimer;
        private readonly Dictionary<string, SparklineBuffer> ratioHistory;
        private readonly TelemetrySnapshot latestSnapshot;
        private readonly StringBuilder signatureBuilder;

        // Reusable StringFormats (avoid per-frame GDI+ allocations)
        private readonly StringFormat sfCenter;
        private readonly StringFormat sfLeftFar;
        private readonly StringFormat sfRightFar;
        private readonly StringFormat sfPill;
        private readonly Font statusFont;
        private readonly Font lineLabelFont;
        private readonly Font lineValueFont;

        private NotifyIcon trayIcon;
        private Icon trayGeneratedIcon;
        private ContextMenuStrip sharedMenu;
        private bool menuOpen;

        private float ringAngleDeg;
        private string lastTelemetrySignature = string.Empty;
        private bool dirtyRender = true;
        private bool isPaused;

        // Persistent GDI DIB section for zero-allocation UpdateLayeredWindow blits
        private IntPtr dibScreenDc;
        private IntPtr dibMemDc;
        private IntPtr dibHBitmap;
        private IntPtr dibOldBitmap;
        private Bitmap dibBitmap;
        private int dibWidth;
        private int dibHeight;
        private Rectangle renderBounds;
        private bool updatingBounds;

        private Bitmap cachedBackground;
        private Bitmap measureBitmap;

        // Drag / resize state (stored in screen coordinates)
        private MetricGaugeConfig activeGauge;
        private bool draggingPill;
        private bool resizingPill;
        private bool isResizing;
        private Point dragStartMouse;
        private Point dragStartPos;
        private int dragStartSize;
        private float dragStartPillScale;
        private RectangleF lastPillBounds;
        private MetricGaugeConfig hoveredGauge;
        private bool hoveredPill;

        private bool showDiagnostics;

        public WallpaperForm()
        {
            this.afterburner = new AfterburnerReader();
            this.rtss = new RtssReader();
            this.visibilityDetector = new DesktopVisibilityDetector();
            this.latestSnapshot = new TelemetrySnapshot();
            this.ratioHistory = new Dictionary<string, SparklineBuffer>(12);
            this.signatureBuilder = new StringBuilder(128);

            this.sfCenter = new StringFormat();
            this.sfCenter.Alignment = StringAlignment.Center;
            this.sfCenter.LineAlignment = StringAlignment.Center;

            this.sfLeftFar = new StringFormat();
            this.sfLeftFar.Alignment = StringAlignment.Near;
            this.sfLeftFar.LineAlignment = StringAlignment.Far;

            this.sfRightFar = new StringFormat();
            this.sfRightFar.Alignment = StringAlignment.Far;
            this.sfRightFar.LineAlignment = StringAlignment.Far;

            this.sfPill = new StringFormat(StringFormat.GenericTypographic);
            this.sfPill.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;

            this.statusFont = new Font("Segoe UI", 9.0f, FontStyle.Regular);
            this.lineLabelFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            this.lineValueFont = new Font("Segoe UI", 10.5f, FontStyle.Bold);

            Rectangle screenBounds = Screen.PrimaryScreen.Bounds;
            this.settings = AppSettings.LoadOrCreateDefault(screenBounds);
            this.renderBounds = screenBounds;

            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.Manual;
            this.Bounds = screenBounds;
            this.ShowInTaskbar = false;
            this.MinimizeBox = false;
            this.MaximizeBox = false;
            this.Text = "PC Monitor Wallpaper";

            RebuildBackgroundCache();
            RepairStaleStartupPath();
            BuildMenusAndTray();

            this.telemetryTimer = new Timer();
            this.telemetryTimer.Interval = this.settings.RefreshIntervalMs;
            this.telemetryTimer.Tick += OnTelemetryTick;
            this.telemetryTimer.Start();

            this.animationTimer = new Timer();
            this.animationTimer.Interval = 66; // ~15 FPS smooth ring rotation at half CPU vs 30 FPS
            this.animationTimer.Tick += OnAnimationTick;
            SyncAnimationTimer();

            this.visibilityTimer = new Timer();
            this.visibilityTimer.Interval = 400;
            this.visibilityTimer.Tick += OnVisibilityTick;
            SyncVisibilityTimer();

            PollTelemetry(true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Win32Native.WS_EX_LAYERED | Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_NOACTIVATE;
                if (this.settings != null && this.settings.Locked)
                {
                    cp.ExStyle |= Win32Native.WS_EX_TRANSPARENT;
                }
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SendToDesktopBottom();
            this.dirtyRender = true;
            RenderLayeredFrame();
            UpdatePauseState();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win32Native.WM_WINDOWPOSCHANGING && !this.menuOpen)
            {
                Win32Native.WINDOWPOS wp = (Win32Native.WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(Win32Native.WINDOWPOS));
                wp.hwndInsertAfter = Win32Native.HWND_BOTTOM;
                Marshal.StructureToPtr(wp, m.LParam, true);
            }
            base.WndProc(ref m);
        }

        private void SendToDesktopBottom()
        {
            if (this.IsHandleCreated)
            {
                Win32Native.SetWindowPos(
                    this.Handle,
                    Win32Native.HWND_BOTTOM,
                    0, 0, 0, 0,
                    Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
            }
        }

        private void SyncAnimationTimer()
        {
            if (this.animationTimer == null)
            {
                return;
            }
            bool shouldAnimate = !this.isPaused && this.settings.AnimateRings && this.settings.Style == DisplayStyle.Round;
            if (shouldAnimate && !this.animationTimer.Enabled)
            {
                this.animationTimer.Start();
            }
            else if (!shouldAnimate && this.animationTimer.Enabled)
            {
                this.animationTimer.Stop();
            }
        }

        private void SyncVisibilityTimer()
        {
            if (this.visibilityTimer == null)
            {
                return;
            }
            bool shouldMonitor = this.settings.PauseBehavior != PauseMode.AlwaysActive;
            if (shouldMonitor && !this.visibilityTimer.Enabled)
            {
                this.visibilityTimer.Start();
            }
            else if (!shouldMonitor && this.visibilityTimer.Enabled)
            {
                this.visibilityTimer.Stop();
                if (this.isPaused)
                {
                    SetPausedState(false);
                }
            }
        }

        private void OnVisibilityTick(object sender, EventArgs e)
        {
            UpdatePauseState();
        }

        private void UpdatePauseState()
        {
            if (!this.IsHandleCreated || this.IsDisposed)
            {
                return;
            }
            if (this.settings.PauseBehavior == PauseMode.AlwaysActive)
            {
                if (this.isPaused) SetPausedState(false);
                return;
            }
            if (this.menuOpen || this.activeGauge != null || this.draggingPill)
            {
                return;
            }

            Rectangle screen = Screen.PrimaryScreen.Bounds;
            bool fullscreenOnly = (this.settings.PauseBehavior == PauseMode.PauseFullscreen);
            bool hasBlocking = this.visibilityDetector.HasBlockingWindowFast(
                this.Handle, screen.X, screen.Y, screen.Width, screen.Height, fullscreenOnly);

            if (hasBlocking != this.isPaused)
            {
                SetPausedState(hasBlocking);
            }
        }

        private void SetPausedState(bool pause)
        {
            this.isPaused = pause;
            if (pause)
            {
                this.telemetryTimer.Stop();
                SyncAnimationTimer();
                Win32Native.ShowWindow(this.Handle, Win32Native.SW_HIDE);
                if (this.trayIcon != null)
                {
                    this.trayIcon.Text = "PC Monitoring (Paused - window open)";
                }
            }
            else
            {
                Win32Native.ShowWindow(this.Handle, Win32Native.SW_SHOWNA);
                SendToDesktopBottom();
                this.telemetryTimer.Start();
                SyncAnimationTimer();
                PollTelemetry(true);
                this.dirtyRender = true;
                RenderLayeredFrame();
                if (this.trayIcon != null)
                {
                    this.trayIcon.Text = "PC Monitoring (Active)";
                }
            }
        }

        private void ApplyLockStyle()
        {
            if (!this.IsHandleCreated)
            {
                return;
            }
            long style = Win32Native.GetWindowLongPtr(this.Handle, Win32Native.GWL_EXSTYLE).ToInt64();
            if (this.settings.Locked)
            {
                style |= Win32Native.WS_EX_TRANSPARENT;
            }
            else
            {
                style &= ~((long)Win32Native.WS_EX_TRANSPARENT);
            }
            Win32Native.SetWindowLongPtr(this.Handle, Win32Native.GWL_EXSTYLE, new IntPtr(style));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                this.Close();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (this.updatingBounds)
            {
                return;
            }
            if (!this.settings.TransparentMode)
            {
                RebuildBackgroundCache();
            }
            this.dirtyRender = true;
            RenderLayeredFrame();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (this.telemetryTimer != null) this.telemetryTimer.Dispose();
                if (this.animationTimer != null) this.animationTimer.Dispose();
                if (this.visibilityTimer != null) this.visibilityTimer.Dispose();
                if (this.trayIcon != null)
                {
                    this.trayIcon.Visible = false;
                    this.trayIcon.Dispose();
                }
                if (this.trayGeneratedIcon != null) this.trayGeneratedIcon.Dispose();
                if (this.sharedMenu != null) this.sharedMenu.Dispose();
                if (this.cachedBackground != null) this.cachedBackground.Dispose();
                if (this.measureBitmap != null) this.measureBitmap.Dispose();
                if (this.sfCenter != null) this.sfCenter.Dispose();
                if (this.sfLeftFar != null) this.sfLeftFar.Dispose();
                if (this.sfRightFar != null) this.sfRightFar.Dispose();
                if (this.sfPill != null) this.sfPill.Dispose();
                if (this.statusFont != null) this.statusFont.Dispose();
                if (this.lineLabelFont != null) this.lineLabelFont.Dispose();
                if (this.lineValueFont != null) this.lineValueFont.Dispose();
                ReleaseDibSurface();
            }
            base.Dispose(disposing);
        }

        private void OnTelemetryTick(object sender, EventArgs e)
        {
            if (PollTelemetry(false))
            {
                this.dirtyRender = true;
            }
            if (this.dirtyRender)
            {
                RenderLayeredFrame();
            }
        }

        private void OnAnimationTick(object sender, EventArgs e)
        {
            this.ringAngleDeg = (this.ringAngleDeg + 1.2f) % 360.0f;
            this.dirtyRender = true;
            RenderLayeredFrame();
        }

        private bool PollTelemetry(bool forceUpdate)
        {
            this.latestSnapshot.Reset();
            this.afterburner.ReadInto(this.latestSnapshot, this.settings.GpuIndexOverride, this.showDiagnostics);
            this.rtss.ReadInto(this.latestSnapshot);

            if (this.settings.Style == DisplayStyle.MinimalLines)
            {
                for (int i = 0; i < this.settings.Gauges.Count; i++)
                {
                    MetricGaugeConfig cfg = this.settings.Gauges[i];
                    if (!cfg.Visible)
                    {
                        continue;
                    }
                    string m;
                    string sub;
                    float? ratio;
                    ResolveGaugeDisplay(cfg, out m, out sub, out ratio);
                    if (ratio.HasValue)
                    {
                        SparklineBuffer hist;
                        if (!this.ratioHistory.TryGetValue(cfg.Id, out hist))
                        {
                            hist = new SparklineBuffer();
                            this.ratioHistory[cfg.Id] = hist;
                        }
                        float clamped = Math.Max(0.0f, Math.Min(1.0f, ratio.Value));
                        hist.Push(clamped);
                    }
                }
            }

            string sig = BuildTelemetrySignature();
            if (!forceUpdate && string.Equals(sig, this.lastTelemetrySignature, StringComparison.Ordinal))
            {
                return false;
            }
            this.lastTelemetrySignature = sig;
            return true;
        }

        private string BuildTelemetrySignature()
        {
            TelemetrySnapshot s = this.latestSnapshot;
            this.signatureBuilder.Length = 0;
            this.signatureBuilder.Append(s.AfterburnerConnected ? '1' : '0');
            this.signatureBuilder.Append(s.RtssConnected ? '1' : '0');
            this.signatureBuilder.Append('|');
            this.signatureBuilder.Append(s.ActiveProcessName);
            AppendRounded(this.signatureBuilder, s.CpuLoad, 1f);
            AppendRounded(this.signatureBuilder, s.CpuTemp, 1f);
            AppendRounded(this.signatureBuilder, s.CpuPower, 1f);
            AppendRounded(this.signatureBuilder, s.CpuClockGhz, 100f);
            AppendRounded(this.signatureBuilder, s.GpuLoad, 1f);
            AppendRounded(this.signatureBuilder, s.GpuTemp, 1f);
            AppendRounded(this.signatureBuilder, s.GpuHotSpot, 1f);
            AppendRounded(this.signatureBuilder, s.GpuPower, 1f);
            AppendRounded(this.signatureBuilder, s.GpuClockMhz, 1f);
            AppendRounded(this.signatureBuilder, s.VramUsedGb, 10f);
            AppendRounded(this.signatureBuilder, s.RamUsedGb, 10f);
            AppendRounded(this.signatureBuilder, s.Fps, 1f);
            AppendRounded(this.signatureBuilder, s.AvgFps, 1f);
            return this.signatureBuilder.ToString();
        }

        private static void AppendRounded(StringBuilder sb, float? val, float mult)
        {
            sb.Append(',');
            if (val.HasValue)
            {
                sb.Append(((int)Math.Round(val.Value * mult)).ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append('-');
            }
        }

        private Point ToScreenPoint(Point clientPt)
        {
            return new Point(clientPt.X + this.renderBounds.X, clientPt.Y + this.renderBounds.Y);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (this.settings.Locked || this.settings.Style != DisplayStyle.BlackPill)
            {
                return;
            }
            Point screenPt = ToScreenPoint(e.Location);
            if (this.lastPillBounds.Contains(screenPt))
            {
                float step = e.Delta > 0 ? 0.08f : -0.08f;
                this.settings.PillScale = Math.Max(0.6f, Math.Min(2.5f, this.settings.PillScale + step));
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || this.settings.Locked)
            {
                return;
            }

            Point screenPt = ToScreenPoint(e.Location);

            if (this.settings.Style == DisplayStyle.BlackPill)
            {
                if (this.lastPillBounds.Contains(screenPt))
                {
                    this.draggingPill = true;
                    this.resizingPill = IsInPillResizeEdge(screenPt);
                    this.dragStartMouse = Cursor.Position;
                    this.dragStartPos = new Point(this.settings.PillX, this.settings.PillY);
                    this.dragStartPillScale = this.settings.PillScale;
                    this.Capture = true;
                    this.dirtyRender = true;
                    RenderLayeredFrame();
                }
                return;
            }

            MetricGaugeConfig hit = HitTestGauge(screenPt);
            if (hit == null)
            {
                return;
            }

            this.activeGauge = hit;
            this.dragStartMouse = Cursor.Position;
            if (this.settings.Style == DisplayStyle.MinimalLines)
            {
                this.dragStartPos = new Point(hit.LineX, hit.LineY);
                this.dragStartSize = hit.LineWidth;
                this.isResizing = IsInLineResizeHandle(hit, screenPt);
            }
            else
            {
                this.dragStartPos = new Point(hit.X, hit.Y);
                this.dragStartSize = hit.Size;
                this.isResizing = IsInRoundResizeHandle(hit, screenPt);
            }

            this.settings.Gauges.Remove(hit);
            this.settings.Gauges.Add(hit);
            this.Capture = true;
            this.dirtyRender = true;
            RenderLayeredFrame();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (this.settings.Locked)
            {
                return;
            }

            if (this.draggingPill)
            {
                Point cur = Cursor.Position;
                int dx = cur.X - this.dragStartMouse.X;
                int dy = cur.Y - this.dragStartMouse.Y;
                Rectangle screen = Screen.PrimaryScreen.Bounds;

                if (this.resizingPill)
                {
                    this.settings.PillScale = Math.Max(0.6f, Math.Min(2.5f, this.dragStartPillScale + (dx / 250.0f)));
                }
                else
                {
                    int maxX = Math.Max(0, screen.Width - (int)this.lastPillBounds.Width);
                    int maxY = Math.Max(0, screen.Height - (int)this.lastPillBounds.Height);
                    this.settings.PillX = Math.Max(0, Math.Min(maxX, this.dragStartPos.X + dx));
                    this.settings.PillY = Math.Max(0, Math.Min(maxY, this.dragStartPos.Y + dy));
                }
                this.dirtyRender = true;
                RenderLayeredFrame();
                return;
            }

            if (this.activeGauge != null)
            {
                Point cur = Cursor.Position;
                int dx = cur.X - this.dragStartMouse.X;
                int dy = cur.Y - this.dragStartMouse.Y;
                Rectangle screen = Screen.PrimaryScreen.Bounds;

                if (this.settings.Style == DisplayStyle.MinimalLines)
                {
                    if (this.isResizing)
                    {
                        this.activeGauge.LineWidth = Math.Max(140, Math.Min(650, this.dragStartSize + dx));
                    }
                    else
                    {
                        int maxX = Math.Max(0, screen.Width - this.activeGauge.LineWidth);
                        int maxY = Math.Max(0, screen.Height - LineWidgetHeight);
                        this.activeGauge.LineX = Math.Max(0, Math.Min(maxX, this.dragStartPos.X + dx));
                        this.activeGauge.LineY = Math.Max(0, Math.Min(maxY, this.dragStartPos.Y + dy));
                    }
                }
                else
                {
                    if (this.isResizing)
                    {
                        int delta = Math.Abs(dx) > Math.Abs(dy) ? dx : dy;
                        this.activeGauge.Size = Math.Max(100, Math.Min(600, this.dragStartSize + delta));
                    }
                    else
                    {
                        int maxX = Math.Max(0, screen.Width - this.activeGauge.Size);
                        int maxY = Math.Max(0, screen.Height - this.activeGauge.Size);
                        this.activeGauge.X = Math.Max(0, Math.Min(maxX, this.dragStartPos.X + dx));
                        this.activeGauge.Y = Math.Max(0, Math.Min(maxY, this.dragStartPos.Y + dy));
                    }
                }

                this.dirtyRender = true;
                RenderLayeredFrame();
                return;
            }

            Point screenPt = ToScreenPoint(e.Location);

            if (this.settings.Style == DisplayStyle.BlackPill)
            {
                bool overPill = this.lastPillBounds.Contains(screenPt);
                if (overPill && IsInPillResizeEdge(screenPt))
                {
                    this.Cursor = Cursors.SizeWE;
                }
                else if (overPill)
                {
                    this.Cursor = Cursors.SizeAll;
                }
                else
                {
                    this.Cursor = Cursors.Default;
                }
                if (overPill != this.hoveredPill)
                {
                    this.hoveredPill = overPill;
                    this.dirtyRender = true;
                    RenderLayeredFrame();
                }
                return;
            }

            MetricGaugeConfig prevHover = this.hoveredGauge;
            this.hoveredGauge = HitTestGauge(screenPt);

            if (this.hoveredGauge != null)
            {
                bool resizeHit = this.settings.Style == DisplayStyle.MinimalLines
                    ? IsInLineResizeHandle(this.hoveredGauge, screenPt)
                    : IsInRoundResizeHandle(this.hoveredGauge, screenPt);
                this.Cursor = resizeHit
                    ? (this.settings.Style == DisplayStyle.MinimalLines ? Cursors.SizeWE : Cursors.SizeNWSE)
                    : Cursors.SizeAll;
            }
            else
            {
                this.Cursor = Cursors.Default;
            }

            if (prevHover != this.hoveredGauge)
            {
                this.dirtyRender = true;
                RenderLayeredFrame();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && (this.activeGauge != null || this.draggingPill))
            {
                this.activeGauge = null;
                this.draggingPill = false;
                this.resizingPill = false;
                this.isResizing = false;
                this.Capture = false;
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            }
        }

        private bool IsInPillResizeEdge(Point pt)
        {
            return pt.X >= this.lastPillBounds.Right - 16 && pt.X <= this.lastPillBounds.Right + 2;
        }

        private MetricGaugeConfig HitTestGauge(Point pt)
        {
            for (int i = this.settings.Gauges.Count - 1; i >= 0; i--)
            {
                MetricGaugeConfig g = this.settings.Gauges[i];
                if (!g.Visible)
                {
                    continue;
                }

                if (this.settings.Style == DisplayStyle.MinimalLines)
                {
                    Rectangle rect = new Rectangle(g.LineX, g.LineY, g.LineWidth, LineWidgetHeight);
                    if (rect.Contains(pt))
                    {
                        return g;
                    }
                }
                else
                {
                    if (IsInRoundResizeHandle(g, pt))
                    {
                        return g;
                    }
                    float radius = g.Size / 2.0f;
                    float cx = g.X + radius;
                    float cy = g.Y + radius;
                    float dx = pt.X - cx;
                    float dy = pt.Y - cy;
                    if ((dx * dx) + (dy * dy) <= radius * radius)
                    {
                        return g;
                    }
                }
            }
            return null;
        }

        private static bool IsInRoundResizeHandle(MetricGaugeConfig g, Point pt)
        {
            int handleSize = Math.Max(22, g.Size / 8);
            Rectangle handleRect = new Rectangle(
                g.X + g.Size - handleSize,
                g.Y + g.Size - handleSize,
                handleSize,
                handleSize);
            return handleRect.Contains(pt);
        }

        private static bool IsInLineResizeHandle(MetricGaugeConfig g, Point pt)
        {
            Rectangle handleRect = new Rectangle(
                g.LineX + g.LineWidth - 16,
                g.LineY,
                16,
                LineWidgetHeight);
            return handleRect.Contains(pt);
        }

        private Rectangle ComputeTargetBounds()
        {
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            bool needFullScreen = !this.settings.TransparentMode ||
                                  this.showDiagnostics ||
                                  this.activeGauge != null ||
                                  this.draggingPill;
            if (needFullScreen)
            {
                return screen;
            }

            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = int.MinValue;
            int maxY = int.MinValue;

            if (this.settings.Style == DisplayStyle.BlackPill)
            {
                RectangleF pill = MeasurePillBounds();
                minX = (int)Math.Floor(pill.Left) - 6;
                minY = (int)Math.Floor(pill.Top) - 6;
                maxX = (int)Math.Ceiling(pill.Right) + 6;
                maxY = (int)Math.Ceiling(pill.Bottom) + 6;
            }
            else
            {
                for (int i = 0; i < this.settings.Gauges.Count; i++)
                {
                    MetricGaugeConfig cfg = this.settings.Gauges[i];
                    if (!cfg.Visible) continue;

                    if (this.settings.Style == DisplayStyle.MinimalLines)
                    {
                        minX = Math.Min(minX, cfg.LineX - 8);
                        minY = Math.Min(minY, cfg.LineY - 6);
                        maxX = Math.Max(maxX, cfg.LineX + cfg.LineWidth + 8);
                        maxY = Math.Max(maxY, cfg.LineY + LineWidgetHeight + 8);
                    }
                    else
                    {
                        minX = Math.Min(minX, cfg.X - 6);
                        minY = Math.Min(minY, cfg.Y - 6);
                        maxX = Math.Max(maxX, cfg.X + cfg.Size + 6);
                        maxY = Math.Max(maxY, cfg.Y + cfg.Size + 6);
                    }
                }
            }

            if (this.settings.ShowStatusBar)
            {
                int statusY = screen.Height - 92;
                minX = Math.Min(minX, 14);
                minY = Math.Min(minY, statusY);
                maxX = Math.Max(maxX, Math.Min(screen.Width, 720));
                maxY = Math.Max(maxY, screen.Height - 50);
            }

            if (minX == int.MaxValue)
            {
                return new Rectangle(0, 0, 1, 1);
            }

            int left = Math.Max(0, minX);
            int top = Math.Max(0, minY);
            int right = Math.Min(screen.Width, maxX);
            int bottom = Math.Min(screen.Height, maxY);
            int width = Math.Max(1, right - left);
            int height = Math.Max(1, bottom - top);
            return new Rectangle(left, top, width, height);
        }

        private RectangleF MeasurePillBounds()
        {
            List<PillToken> tokens = BuildPillTokens();
            float scale = this.settings.PillScale;
            float mainFontSize = 13.5f * scale;
            float unitFontSize = 9.5f * scale;
            float padX = 20.0f * scale;
            float padY = 10.0f * scale;
            float groupGap = 16.0f * scale;
            float tokenGap = 9.0f * scale;

            if (this.measureBitmap == null)
            {
                this.measureBitmap = new Bitmap(1, 1, PixelFormat.Format32bppPArgb);
            }
            using (Graphics g = Graphics.FromImage(this.measureBitmap))
            using (Font mainFont = new Font("Segoe UI", mainFontSize, FontStyle.Regular))
            using (Font unitFont = new Font("Segoe UI", unitFontSize, FontStyle.Regular))
            {
                float contentWidth = 0.0f;
                float textHeight = g.MeasureString("82", mainFont, 1000, this.sfPill).Height;
                for (int i = 0; i < tokens.Count; i++)
                {
                    PillToken tk = tokens[i];
                    float w = g.MeasureString(tk.Text, mainFont, 1000, this.sfPill).Width;
                    if (!string.IsNullOrEmpty(tk.Unit))
                    {
                        w += g.MeasureString(tk.Unit, unitFont, 1000, this.sfPill).Width + (1.0f * scale);
                    }
                    if (i > 0) contentWidth += tk.IsLabel ? groupGap : tokenGap;
                    contentWidth += w;
                }
                float pillW = Math.Max(140.0f * scale, contentWidth + padX * 2.0f);
                float pillH = textHeight + padY * 2.0f;
                return new RectangleF(this.settings.PillX, this.settings.PillY, pillW, pillH);
            }
        }

        private void EnsureDibSurface(int width, int height)
        {
            if (this.dibBitmap != null && this.dibWidth == width && this.dibHeight == height)
            {
                return;
            }

            ReleaseDibSurface();

            this.dibScreenDc = Win32Native.GetDC(IntPtr.Zero);
            this.dibMemDc = Win32Native.CreateCompatibleDC(this.dibScreenDc);

            Win32Native.BITMAPINFO bmi = new Win32Native.BITMAPINFO();
            bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(Win32Native.BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = width;
            bmi.bmiHeader.biHeight = -height; // Top-down DIB matches GDI+ stride
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = Win32Native.BI_RGB;

            IntPtr bits;
            this.dibHBitmap = Win32Native.CreateDIBSection(
                this.dibScreenDc,
                ref bmi,
                Win32Native.DIB_RGB_COLORS,
                out bits,
                IntPtr.Zero,
                0);
            this.dibOldBitmap = Win32Native.SelectObject(this.dibMemDc, this.dibHBitmap);
            this.dibBitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
            this.dibWidth = width;
            this.dibHeight = height;
        }

        private void ReleaseDibSurface()
        {
            if (this.dibBitmap != null)
            {
                this.dibBitmap.Dispose();
                this.dibBitmap = null;
            }
            if (this.dibHBitmap != IntPtr.Zero)
            {
                if (this.dibMemDc != IntPtr.Zero && this.dibOldBitmap != IntPtr.Zero)
                {
                    Win32Native.SelectObject(this.dibMemDc, this.dibOldBitmap);
                }
                Win32Native.DeleteObject(this.dibHBitmap);
                this.dibHBitmap = IntPtr.Zero;
                this.dibOldBitmap = IntPtr.Zero;
            }
            if (this.dibMemDc != IntPtr.Zero)
            {
                Win32Native.DeleteDC(this.dibMemDc);
                this.dibMemDc = IntPtr.Zero;
            }
            if (this.dibScreenDc != IntPtr.Zero)
            {
                Win32Native.ReleaseDC(IntPtr.Zero, this.dibScreenDc);
                this.dibScreenDc = IntPtr.Zero;
            }
            this.dibWidth = 0;
            this.dibHeight = 0;
        }

        private void RenderLayeredFrame()
        {
            if (!this.IsHandleCreated || this.IsDisposed)
            {
                return;
            }

            Rectangle target = ComputeTargetBounds();
            if (target != this.renderBounds)
            {
                this.renderBounds = target;
                this.updatingBounds = true;
                this.Bounds = target;
                this.updatingBounds = false;
            }

            EnsureDibSurface(target.Width, target.Height);

            using (Graphics g = Graphics.FromImage(this.dibBitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                if (this.settings.TransparentMode)
                {
                    g.Clear(Color.Transparent);
                }
                else if (this.cachedBackground != null)
                {
                    g.DrawImageUnscaled(this.cachedBackground, 0, 0);
                }
                else
                {
                    g.Clear(Color.FromArgb(255, this.settings.BackgroundColor));
                }

                // Shift screen-space widget coordinates into tight DIB bounds
                g.TranslateTransform(-target.X, -target.Y);

                if (this.settings.Style == DisplayStyle.BlackPill)
                {
                    DrawBlackPillStyle(g);
                }
                else if (this.settings.Style == DisplayStyle.MinimalLines)
                {
                    for (int i = 0; i < this.settings.Gauges.Count; i++)
                    {
                        MetricGaugeConfig cfg = this.settings.Gauges[i];
                        if (cfg.Visible)
                        {
                            DrawMinimalLineGauge(g, cfg);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < this.settings.Gauges.Count; i++)
                    {
                        MetricGaugeConfig cfg = this.settings.Gauges[i];
                        if (cfg.Visible)
                        {
                            DrawRoundGauge(g, cfg);
                        }
                    }
                }

                if (this.settings.ShowStatusBar)
                {
                    DrawStatusBar(g);
                }

                if (this.showDiagnostics)
                {
                    DrawDiagnosticsOverlay(g);
                }
            }

            Win32Native.SIZE size = new Win32Native.SIZE(this.dibWidth, this.dibHeight);
            Win32Native.POINT pointSource = new Win32Native.POINT(0, 0);
            Win32Native.POINT topPos = new Win32Native.POINT(target.X, target.Y);

            Win32Native.BLENDFUNCTION blend = new Win32Native.BLENDFUNCTION();
            blend.BlendOp = Win32Native.AC_SRC_OVER;
            blend.BlendFlags = 0;
            blend.SourceConstantAlpha = 255;
            blend.AlphaFormat = Win32Native.AC_SRC_ALPHA;

            Win32Native.UpdateLayeredWindow(
                this.Handle,
                this.dibScreenDc,
                ref topPos,
                ref size,
                this.dibMemDc,
                ref pointSource,
                0,
                ref blend,
                Win32Native.ULW_ALPHA);

            this.dirtyRender = false;
        }

        // =========================================================================
        // STYLE 1: ROUND GAUGES
        // =========================================================================
        private void DrawRoundGauge(Graphics g, MetricGaugeConfig cfg)
        {
            string mainText;
            string subText;
            float? ratio;
            Color ringColor = ResolveGaugeDisplay(cfg, out mainText, out subText, out ratio);

            int x = cfg.X;
            int y = cfg.Y;
            int size = cfg.Size;
            RectangleF bounds = new RectangleF(x, y, size, size);

            using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(195, 13, 17, 26)))
            {
                g.FillEllipse(bgBrush, bounds);
            }

            float outerPad = 3.0f;
            RectangleF outerRect = new RectangleF(x + outerPad, y + outerPad, size - outerPad * 2, size - outerPad * 2);
            using (Pen outerPen = new Pen(Color.FromArgb(110, ringColor), 2.2f))
            {
                outerPen.DashStyle = DashStyle.Dash;
                GraphicsState state = g.Save();
                float cx = x + size / 2.0f;
                float cy = y + size / 2.0f;
                g.TranslateTransform(cx, cy);
                g.RotateTransform(-this.ringAngleDeg);
                g.TranslateTransform(-cx, -cy);
                g.DrawEllipse(outerPen, outerRect);
                g.Restore(state);
            }

            float innerPad = Math.Max(10.0f, size * 0.06f);
            RectangleF innerRect = new RectangleF(x + innerPad, y + innerPad, size - innerPad * 2, size - innerPad * 2);
            using (Pen innerPen = new Pen(Color.FromArgb(85, 220, 230, 245), 1.6f))
            {
                innerPen.DashStyle = DashStyle.Dot;
                GraphicsState state = g.Save();
                float cx = x + size / 2.0f;
                float cy = y + size / 2.0f;
                g.TranslateTransform(cx, cy);
                g.RotateTransform(this.ringAngleDeg);
                g.TranslateTransform(-cx, -cy);
                g.DrawEllipse(innerPen, innerRect);
                g.Restore(state);
            }

            if (ratio.HasValue)
            {
                float clamped = Math.Max(0.0f, Math.Min(1.0f, ratio.Value));
                float arcPad = innerPad - 2.0f;
                RectangleF arcRect = new RectangleF(x + arcPad, y + arcPad, size - arcPad * 2, size - arcPad * 2);
                using (Pen trackPen = new Pen(Color.FromArgb(40, 255, 255, 255), Math.Max(3.0f, size * 0.024f)))
                {
                    g.DrawEllipse(trackPen, arcRect);
                }
                if (clamped > 0.005f)
                {
                    using (Pen arcPen = new Pen(Color.FromArgb(235, ringColor), Math.Max(3.5f, size * 0.026f)))
                    {
                        arcPen.StartCap = LineCap.Round;
                        arcPen.EndCap = LineCap.Round;
                        g.DrawArc(arcPen, arcRect, -90.0f, clamped * 360.0f);
                    }
                }
            }

            float titleFontSize = Math.Max(7.5f, size * 0.062f);
            using (Font titleFont = new Font("Segoe UI", titleFontSize, FontStyle.Bold))
            {
                SizeF titleSize = g.MeasureString(cfg.Title, titleFont);
                float pillW = titleSize.Width + Math.Max(14.0f, size * 0.08f);
                float pillH = titleSize.Height + Math.Max(4.0f, size * 0.025f);
                float pillX = x + (size - pillW) / 2.0f;
                float pillY = y + size * 0.17f;
                RectangleF pillRect = new RectangleF(pillX, pillY, pillW, pillH);

                using (GraphicsPath pillPath = CreateRoundedRect(pillRect, pillH / 2.0f))
                using (SolidBrush pillBrush = new SolidBrush(Color.FromArgb(230, 8, 10, 16)))
                using (Pen pillBorder = new Pen(Color.FromArgb(110, ringColor), 1.0f))
                {
                    g.FillPath(pillBrush, pillPath);
                    g.DrawPath(pillBorder, pillPath);
                }

                using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(245, 248, 255)))
                {
                    g.DrawString(cfg.Title, titleFont, textBrush, pillRect, this.sfCenter);
                }
            }

            float valueFontSize = Math.Max(12.0f, size * 0.145f);
            if (mainText.Length > 7) valueFontSize *= 0.80f;
            using (Font valueFont = new Font("Segoe UI", valueFontSize, FontStyle.Bold))
            using (SolidBrush valBrush = new SolidBrush(mainText == "N/A" ? Color.FromArgb(165, 180, 195) : Color.White))
            {
                float valY = string.IsNullOrEmpty(subText) ? (y + size * 0.42f) : (y + size * 0.37f);
                RectangleF valRect = new RectangleF(x + size * 0.08f, valY, size * 0.84f, size * 0.32f);
                g.DrawString(mainText, valueFont, valBrush, valRect, this.sfCenter);
            }

            if (!string.IsNullOrEmpty(subText))
            {
                float subFontSize = Math.Max(7.0f, size * 0.062f);
                using (Font subFont = new Font("Segoe UI", subFontSize, FontStyle.Regular))
                using (SolidBrush subBrush = new SolidBrush(Color.FromArgb(200, 212, 228)))
                {
                    RectangleF subRect = new RectangleF(x + size * 0.12f, y + size * 0.67f, size * 0.76f, size * 0.14f);
                    g.DrawString(subText, subFont, subBrush, subRect, this.sfCenter);
                }
            }

            if (!this.settings.Locked && (cfg == this.hoveredGauge || cfg == this.activeGauge))
            {
                int tri = Math.Max(14, size / 11);
                Point[] pts = new Point[]
                {
                    new Point(x + size, y + size),
                    new Point(x + size - tri, y + size),
                    new Point(x + size, y + size - tri)
                };
                using (SolidBrush triBrush = new SolidBrush(Color.FromArgb(210, ringColor)))
                {
                    g.FillPolygon(triBrush, pts);
                }
            }
        }

        // =========================================================================
        // STYLE 2: MINIMAL LINES (thin crisp horizontal bars + subtle waveform)
        // =========================================================================
        private void DrawMinimalLineGauge(Graphics g, MetricGaugeConfig cfg)
        {
            string mainText;
            string subText;
            float? ratio;
            Color accentColor = ResolveGaugeDisplay(cfg, out mainText, out subText, out ratio);

            int x = cfg.LineX;
            int y = cfg.LineY;
            int w = cfg.LineWidth;
            int h = LineWidgetHeight;

            if (!this.settings.Locked && (cfg == this.hoveredGauge || cfg == this.activeGauge))
            {
                RectangleF hoverRect = new RectangleF(x - 6, y - 4, w + 12, h + 8);
                using (GraphicsPath hp = CreateRoundedRect(hoverRect, 6.0f))
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(115, 10, 14, 22)))
                using (Pen hpen = new Pen(Color.FromArgb(120, accentColor), 1.0f))
                {
                    g.FillPath(hb, hp);
                    g.DrawPath(hpen, hp);
                }
            }

            string displayValue = string.IsNullOrEmpty(subText) ? mainText : (mainText + " " + subText);
            using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(165, 0, 0, 0)))
            using (SolidBrush labelBrush = new SolidBrush(Color.FromArgb(215, 226, 236, 245)))
            using (SolidBrush valBrush = new SolidBrush(mainText == "N/A" ? Color.FromArgb(170, 180, 195) : Color.FromArgb(248, 252, 255)))
            {
                RectangleF textRect = new RectangleF(x, y, w, 22.0f);
                RectangleF shadowRect = new RectangleF(x + 1, y + 1, w, 22.0f);
                g.DrawString(cfg.Title, this.lineLabelFont, shadowBrush, shadowRect, this.sfLeftFar);
                g.DrawString(cfg.Title, this.lineLabelFont, labelBrush, textRect, this.sfLeftFar);

                g.DrawString(displayValue, this.lineValueFont, shadowBrush, shadowRect, this.sfRightFar);
                g.DrawString(displayValue, this.lineValueFont, valBrush, textRect, this.sfRightFar);
            }

            float lineY = y + 31.0f;
            using (Pen shadowLine = new Pen(Color.FromArgb(140, 0, 0, 0), 3.0f))
            using (Pen trackLine = new Pen(Color.FromArgb(85, 220, 230, 245), 1.5f))
            {
                g.DrawLine(shadowLine, x, lineY + 1, x + w, lineY + 1);
                g.DrawLine(trackLine, x, lineY, x + w, lineY);
            }

            SparklineBuffer hist;
            if (this.ratioHistory.TryGetValue(cfg.Id, out hist) && hist.Count >= 2)
            {
                PointF[] pts = new PointF[hist.Count];
                for (int i = 0; i < hist.Count; i++)
                {
                    float px = x + ((float)i / (MaxHistorySamples - 1)) * w;
                    float py = lineY - 2.0f - (hist.GetAt(i) * 8.0f);
                    pts[i] = new PointF(px, py);
                }
                using (Pen sparkPen = new Pen(Color.FromArgb(130, accentColor), 1.2f))
                {
                    g.DrawLines(sparkPen, pts);
                }
            }

            if (ratio.HasValue)
            {
                float clamped = Math.Max(0.0f, Math.Min(1.0f, ratio.Value));
                float fillW = Math.Max(2.0f, w * clamped);
                using (Pen fillPen = new Pen(Color.FromArgb(240, accentColor), 2.5f))
                using (SolidBrush dotBrush = new SolidBrush(Color.White))
                {
                    g.DrawLine(fillPen, x, lineY, x + fillW, lineY);
                    g.FillEllipse(dotBrush, x + fillW - 2.0f, lineY - 2.0f, 4.0f, 4.0f);
                }
            }

            if (!this.settings.Locked && (cfg == this.hoveredGauge || cfg == this.activeGauge))
            {
                using (SolidBrush grip = new SolidBrush(Color.FromArgb(200, accentColor)))
                {
                    g.FillRectangle(grip, x + w - 4, lineY - 5, 4, 10);
                }
            }
        }

        // =========================================================================
        // STYLE 3: BLACK PILL (Numbers Only)
        // =========================================================================
        private sealed class PillToken
        {
            public string Text;
            public string Unit;
            public Color Color;
            public bool IsLabel;

            public PillToken(string text, string unit, Color color, bool isLabel)
            {
                this.Text = text;
                this.Unit = unit;
                this.Color = color;
                this.IsLabel = isLabel;
            }
        }

        private void DrawBlackPillStyle(Graphics g)
        {
            List<PillToken> tokens = BuildPillTokens();
            float scale = this.settings.PillScale;

            float mainFontSize = 13.5f * scale;
            float unitFontSize = 9.5f * scale;
            float padX = 20.0f * scale;
            float padY = 10.0f * scale;
            float groupGap = 16.0f * scale;
            float tokenGap = 9.0f * scale;

            using (Font mainFont = new Font("Segoe UI", mainFontSize, FontStyle.Regular))
            using (Font unitFont = new Font("Segoe UI", unitFontSize, FontStyle.Regular))
            {
                float contentWidth = 0.0f;
                float textHeight = g.MeasureString("82", mainFont, 1000, this.sfPill).Height;
                float[] widths = new float[tokens.Count];

                for (int i = 0; i < tokens.Count; i++)
                {
                    PillToken tk = tokens[i];
                    float w = g.MeasureString(tk.Text, mainFont, 1000, this.sfPill).Width;
                    if (!string.IsNullOrEmpty(tk.Unit))
                    {
                        w += g.MeasureString(tk.Unit, unitFont, 1000, this.sfPill).Width + (1.0f * scale);
                    }
                    widths[i] = w;

                    if (i > 0)
                    {
                        contentWidth += tk.IsLabel ? groupGap : tokenGap;
                    }
                    contentWidth += w;
                }

                float pillW = Math.Max(140.0f * scale, contentWidth + padX * 2.0f);
                float pillH = textHeight + padY * 2.0f;
                RectangleF pillRect = new RectangleF(this.settings.PillX, this.settings.PillY, pillW, pillH);
                this.lastPillBounds = pillRect;

                using (GraphicsPath path = CreateRoundedRect(pillRect, pillH / 2.0f))
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(244, 4, 5, 7)))
                using (Pen border = new Pen(this.hoveredPill || this.draggingPill
                    ? Color.FromArgb(160, this.settings.AccentColor)
                    : Color.FromArgb(45, 255, 255, 255), 1.2f))
                {
                    g.FillPath(bg, path);
                    g.DrawPath(border, path);
                }

                float curX = pillRect.X + padX;
                float baseY = pillRect.Y + (pillH - textHeight) / 2.0f;

                for (int i = 0; i < tokens.Count; i++)
                {
                    PillToken tk = tokens[i];
                    if (i > 0)
                    {
                        curX += tk.IsLabel ? groupGap : tokenGap;
                    }

                    using (SolidBrush brush = new SolidBrush(tk.Color))
                    {
                        g.DrawString(tk.Text, mainFont, brush, new PointF(curX, baseY), this.sfPill);
                        float mainW = g.MeasureString(tk.Text, mainFont, 1000, this.sfPill).Width;
                        if (!string.IsNullOrEmpty(tk.Unit))
                        {
                            g.DrawString(tk.Unit, unitFont, brush, new PointF(curX + mainW + (0.5f * scale), baseY + (1.2f * scale)), this.sfPill);
                        }
                    }
                    curX += widths[i];
                }
            }
        }

        private List<PillToken> BuildPillTokens()
        {
            List<PillToken> list = new List<PillToken>(16);
            TelemetrySnapshot s = this.latestSnapshot;

            Color cpuColor = Color.FromArgb(122, 137, 232);
            Color gpuColor = Color.FromArgb(137, 162, 184);
            Color fpsColor = Color.FromArgb(158, 212, 194);
            Color ramColor = Color.FromArgb(199, 176, 232);
            Color valColor = Color.FromArgb(245, 247, 250);
            Color dimColor = Color.FromArgb(150, 160, 172);

            bool showCpuLoad = IsGaugeVisible("CpuLoad");
            bool showCpuTemp = IsGaugeVisible("CpuTemp");
            bool showCpuPower = IsGaugeVisible("CpuPower");
            bool showCpuClock = IsGaugeVisible("CpuClock");
            if (showCpuLoad || showCpuTemp || showCpuPower || showCpuClock)
            {
                list.Add(new PillToken("CPU", "", cpuColor, true));
                if (showCpuTemp)
                    list.Add(new PillToken(s.CpuTemp.HasValue ? s.CpuTemp.Value.ToString("0", CultureInfo.InvariantCulture) : "N/A", s.CpuTemp.HasValue ? "°C" : "", s.CpuTemp.HasValue ? valColor : dimColor, false));
                if (showCpuPower)
                    list.Add(new PillToken(s.CpuPower.HasValue ? s.CpuPower.Value.ToString("0", CultureInfo.InvariantCulture) : "N/A", s.CpuPower.HasValue ? "W" : "", s.CpuPower.HasValue ? valColor : dimColor, false));
                if (showCpuLoad)
                    list.Add(new PillToken(s.CpuLoad.HasValue ? s.CpuLoad.Value.ToString("0", CultureInfo.InvariantCulture) : "N/A", s.CpuLoad.HasValue ? "%" : "", s.CpuLoad.HasValue ? valColor : dimColor, false));
                if (showCpuClock)
                    list.Add(new PillToken(s.CpuClockGhz.HasValue ? s.CpuClockGhz.Value.ToString("0.0", CultureInfo.InvariantCulture) : "N/A", s.CpuClockGhz.HasValue ? "GHz" : "", s.CpuClockGhz.HasValue ? valColor : dimColor, false));
            }

            bool showGpuLoad = IsGaugeVisible("GpuLoad");
            bool showGpuTemp = IsGaugeVisible("GpuTemp");
            bool showGpuHotSpot = IsGaugeVisible("GpuHotSpot");
            bool showGpuPower = IsGaugeVisible("GpuPower");
            bool showVram = IsGaugeVisible("Vram");
            if (showGpuLoad || showGpuTemp || showGpuHotSpot || showGpuPower || showVram)
            {
                list.Add(new PillToken("GPU", "", gpuColor, true));
                if (showGpuTemp)
                    list.Add(new PillToken(s.GpuTemp.HasValue ? s.GpuTemp.Value.ToString("0", CultureInfo.InvariantCulture) : "N/A", s.GpuTemp.HasValue ? "°C" : "", s.GpuTemp.HasValue ? valColor : dimColor, false));
                if (showGpuHotSpot)
                    list.Add(new PillToken(s.GpuHotSpot.HasValue ? s.GpuHotSpot.Value.ToString("0", CultureInfo.InvariantCulture) : "N/A", s.GpuHotSpot.HasValue ? "°C" : "", s.GpuHotSpot.HasValue ? valColor : dimColor, false));
                if (showGpuPower)
                    list.Add(new PillToken(s.GpuPower.HasValue ? s.GpuPower.Value.ToString("0", CultureInfo.InvariantCulture) : "N/A", s.GpuPower.HasValue ? "W" : "", s.GpuPower.HasValue ? valColor : dimColor, false));
                if (showGpuLoad)
                    list.Add(new PillToken(s.GpuLoad.HasValue ? s.GpuLoad.Value.ToString("0", CultureInfo.InvariantCulture) : "N/A", s.GpuLoad.HasValue ? "%" : "", s.GpuLoad.HasValue ? valColor : dimColor, false));
                if (showVram)
                    list.Add(new PillToken(s.VramUsedGb.HasValue ? s.VramUsedGb.Value.ToString("0.0", CultureInfo.InvariantCulture) : "N/A", s.VramUsedGb.HasValue ? "G" : "", s.VramUsedGb.HasValue ? valColor : dimColor, false));
            }

            bool showFps = IsGaugeVisible("Fps");
            bool showAvgFps = IsGaugeVisible("AvgFps");
            if (showFps || showAvgFps)
            {
                list.Add(new PillToken("FPS", "", fpsColor, true));
                if (showFps)
                {
                    string fpsText = s.Fps.HasValue ? s.Fps.Value.ToString("0", CultureInfo.InvariantCulture) : (s.RtssConnected ? "--" : "N/A");
                    list.Add(new PillToken(fpsText, "", s.Fps.HasValue ? valColor : dimColor, false));
                }
                if (showAvgFps && s.AvgFps.HasValue)
                {
                    list.Add(new PillToken(s.AvgFps.Value.ToString("0", CultureInfo.InvariantCulture), "avg", valColor, false));
                }
            }

            if (IsGaugeVisible("Ram"))
            {
                list.Add(new PillToken("RAM", "", ramColor, true));
                list.Add(new PillToken(s.RamUsedGb.HasValue ? s.RamUsedGb.Value.ToString("0.0", CultureInfo.InvariantCulture) : "N/A", s.RamUsedGb.HasValue ? "G" : "", s.RamUsedGb.HasValue ? valColor : dimColor, false));
            }

            if (list.Count == 0)
            {
                list.Add(new PillToken("NO METRICS VISIBLE", "", dimColor, true));
            }

            return list;
        }

        private bool IsGaugeVisible(string id)
        {
            for (int i = 0; i < this.settings.Gauges.Count; i++)
            {
                if (string.Equals(this.settings.Gauges[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return this.settings.Gauges[i].Visible;
                }
            }
            return false;
        }

        private void SetGaugeVisibilityPreset(bool compactPill)
        {
            for (int i = 0; i < this.settings.Gauges.Count; i++)
            {
                MetricGaugeConfig g = this.settings.Gauges[i];
                if (!compactPill)
                {
                    g.Visible = true;
                }
                else
                {
                    g.Visible = (g.Id == "CpuTemp" || g.Id == "CpuPower" || g.Id == "GpuTemp" || g.Id == "GpuPower" || g.Id == "Fps");
                }
            }
        }

        private Color ResolveGaugeDisplay(MetricGaugeConfig cfg, out string mainText, out string subText, out float? ratio)
        {
            TelemetrySnapshot s = this.latestSnapshot;
            Color accent = this.settings.AccentColor;
            mainText = "N/A";
            subText = string.Empty;
            ratio = null;

            switch (cfg.Id)
            {
                case "CpuLoad":
                    if (s.CpuLoad.HasValue)
                    {
                        mainText = s.CpuLoad.Value.ToString("0", CultureInfo.InvariantCulture) + "%";
                        ratio = s.CpuLoad.Value / 100.0f;
                    }
                    break;

                case "CpuTemp":
                    if (s.CpuTemp.HasValue)
                    {
                        mainText = s.CpuTemp.Value.ToString("0", CultureInfo.InvariantCulture) + "°C";
                        ratio = s.CpuTemp.Value / 100.0f;
                        return ThermalColor(s.CpuTemp.Value, accent);
                    }
                    break;

                case "CpuPower":
                    if (s.CpuPower.HasValue)
                    {
                        mainText = s.CpuPower.Value.ToString("0", CultureInfo.InvariantCulture) + "W";
                        ratio = s.CpuPower.Value / 95.0f;
                    }
                    break;

                case "CpuClock":
                    if (s.CpuClockGhz.HasValue)
                    {
                        mainText = s.CpuClockGhz.Value.ToString("0.00", CultureInfo.InvariantCulture) + " GHz";
                        ratio = s.CpuClockGhz.Value / 5.0f;
                    }
                    break;

                case "GpuLoad":
                    if (s.GpuLoad.HasValue)
                    {
                        mainText = s.GpuLoad.Value.ToString("0", CultureInfo.InvariantCulture) + "%";
                        ratio = s.GpuLoad.Value / 100.0f;
                        if (s.GpuClockMhz.HasValue)
                        {
                            subText = s.GpuClockMhz.Value.ToString("0", CultureInfo.InvariantCulture) + " MHz";
                        }
                    }
                    break;

                case "GpuTemp":
                    if (s.GpuTemp.HasValue)
                    {
                        mainText = s.GpuTemp.Value.ToString("0", CultureInfo.InvariantCulture) + "°C";
                        ratio = s.GpuTemp.Value / 100.0f;
                        return ThermalColor(s.GpuTemp.Value, accent);
                    }
                    break;

                case "GpuHotSpot":
                    if (s.GpuHotSpot.HasValue)
                    {
                        mainText = s.GpuHotSpot.Value.ToString("0", CultureInfo.InvariantCulture) + "°C";
                        ratio = s.GpuHotSpot.Value / 110.0f;
                        return ThermalColor(s.GpuHotSpot.Value - 10.0f, accent);
                    }
                    break;

                case "GpuPower":
                    if (s.GpuPower.HasValue)
                    {
                        mainText = s.GpuPower.Value.ToString("0", CultureInfo.InvariantCulture) + "W";
                        ratio = s.GpuPower.Value / 200.0f;
                    }
                    break;

                case "Fps":
                    if (s.Fps.HasValue)
                    {
                        mainText = s.Fps.Value.ToString("0", CultureInfo.InvariantCulture);
                        ratio = s.Fps.Value / 165.0f;
                        if (s.FrameTimeMs.HasValue)
                        {
                            subText = s.FrameTimeMs.Value.ToString("0.0", CultureInfo.InvariantCulture) + " ms";
                        }
                    }
                    else if (s.RtssConnected)
                    {
                        mainText = "IDLE";
                        subText = "No 3D app";
                    }
                    break;

                case "AvgFps":
                    if (s.AvgFps.HasValue)
                    {
                        mainText = s.AvgFps.Value.ToString("0", CultureInfo.InvariantCulture);
                        ratio = s.AvgFps.Value / 165.0f;
                        if (!string.IsNullOrEmpty(s.ActiveProcessName))
                        {
                            subText = s.ActiveProcessName;
                        }
                    }
                    else if (s.RtssConnected)
                    {
                        mainText = "IDLE";
                    }
                    break;

                case "Vram":
                    if (s.VramUsedGb.HasValue)
                    {
                        mainText = s.VramUsedGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " GB";
                        if (s.VramTotalGb.HasValue && s.VramTotalGb.Value > 0.1f)
                        {
                            subText = "/ " + s.VramTotalGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " GB";
                            ratio = s.VramUsedGb.Value / s.VramTotalGb.Value;
                        }
                    }
                    break;

                case "Ram":
                    if (s.RamUsedGb.HasValue)
                    {
                        mainText = s.RamUsedGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " GB";
                        if (s.RamTotalGb.HasValue && s.RamTotalGb.Value > 0.1f)
                        {
                            subText = "/ " + s.RamTotalGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " GB";
                            ratio = s.RamUsedGb.Value / s.RamTotalGb.Value;
                        }
                    }
                    break;
            }

            return accent;
        }

        private static Color ThermalColor(float tempC, Color normalAccent)
        {
            if (tempC >= 88.0f) return Color.FromArgb(255, 82, 82);
            if (tempC >= 75.0f) return Color.FromArgb(255, 184, 64);
            return normalAccent;
        }

        private void DrawStatusBar(Graphics g)
        {
            TelemetrySnapshot s = this.latestSnapshot;
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            string abText = s.AfterburnerConnected
                ? (string.IsNullOrEmpty(s.SelectedGpuName) ? "Afterburner: Connected" : "Afterburner: " + s.SelectedGpuName)
                : "Afterburner: Waiting...";
            string rtssText = s.RtssConnected
                ? (string.IsNullOrEmpty(s.ActiveProcessName) ? "RTSS: Idle" : "RTSS: " + s.ActiveProcessName)
                : "RTSS: Waiting...";

            string text = abText + "   |   " + rtssText + (this.settings.Locked ? "   |   Locked (Tray icon for options)" : "   |   Right-click for options");

            SizeF textSize = g.MeasureString(text, this.statusFont);
            float padX = 14.0f;
            float padY = 6.0f;
            float boxW = textSize.Width + padX * 2;
            float boxH = textSize.Height + padY * 2;
            float boxX = 18.0f;
            float boxY = screen.Height - boxH - 58.0f;
            RectangleF rect = new RectangleF(boxX, boxY, boxW, boxH);

            using (GraphicsPath path = CreateRoundedRect(rect, boxH / 2.0f))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(185, 10, 12, 18)))
            using (Pen border = new Pen(Color.FromArgb(80, 255, 255, 255), 1.0f))
            using (SolidBrush fg = new SolidBrush(Color.FromArgb(225, 235, 248)))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
                g.DrawString(text, this.statusFont, fg, rect, this.sfCenter);
            }
        }

        private void DrawDiagnosticsOverlay(Graphics g)
        {
            TelemetrySnapshot s = this.latestSnapshot;
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            List<string> lines = new List<string>();
            lines.Add("=== Live Shared Memory Diagnostics ===");
            lines.Add("Afterburner: " + (s.AfterburnerConnected ? "CONNECTED" : "NOT FOUND (start MSI Afterburner)"));
            lines.Add("RTSS: " + (s.RtssConnected ? "CONNECTED" : "NOT FOUND (start RivaTuner)"));
            for (int i = 0; i < s.Gpus.Count; i++)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture, "GPU[{0}]: {1} ({2:0.0} GB)", i, s.Gpus[i].DeviceName, s.Gpus[i].MemTotalGb));
            }
            lines.Add("--- Sensors (" + s.AllSensors.Count + ") ---");
            for (int i = 0; i < s.AllSensors.Count && i < 38; i++)
            {
                SensorSample ss = s.AllSensors[i];
                lines.Add(string.Format(CultureInfo.InvariantCulture, "[GPU:{0}] {1} = {2:0.##} {3}",
                    ss.GpuIndex == 0xFFFFFFFFu ? "-" : ss.GpuIndex.ToString(CultureInfo.InvariantCulture),
                    ss.Name, ss.Value, ss.Units));
            }

            string content = string.Join(Environment.NewLine, lines.ToArray());
            using (Font font = new Font("Consolas", 9.0f, FontStyle.Regular))
            {
                RectangleF box = new RectangleF(20.0f, 20.0f, Math.Min(680.0f, screen.Width - 40.0f), Math.Min(640.0f, screen.Height - 110.0f));
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(230, 10, 12, 16)))
                using (Pen border = new Pen(this.settings.AccentColor, 1.0f))
                using (SolidBrush fg = new SolidBrush(Color.FromArgb(235, 242, 250)))
                {
                    g.FillRectangle(bg, box);
                    g.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);
                    g.DrawString(content, font, fg, new RectangleF(box.X + 12, box.Y + 10, box.Width - 24, box.Height - 20));
                }
            }
        }

        private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2.0f;
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void RebuildBackgroundCache()
        {
            if (this.cachedBackground != null)
            {
                this.cachedBackground.Dispose();
                this.cachedBackground = null;
            }

            if (this.settings.TransparentMode || string.IsNullOrEmpty(this.settings.BackgroundImagePath) || !File.Exists(this.settings.BackgroundImagePath))
            {
                return;
            }

            try
            {
                Rectangle screen = Screen.PrimaryScreen.Bounds;
                int w = Math.Max(1, screen.Width);
                int h = Math.Max(1, screen.Height);
                using (Image src = Image.FromFile(this.settings.BackgroundImagePath))
                {
                    Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        float scale = Math.Max((float)w / src.Width, (float)h / src.Height);
                        float drawW = src.Width * scale;
                        float drawH = src.Height * scale;
                        float drawX = (w - drawW) / 2.0f;
                        float drawY = (h - drawH) / 2.0f;
                        g.DrawImage(src, drawX, drawY, drawW, drawH);

                        using (SolidBrush dim = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
                        {
                            g.FillRectangle(dim, 0, 0, w, h);
                        }
                    }
                    this.cachedBackground = bmp;
                }
            }
            catch (Exception)
            {
                this.cachedBackground = null;
            }
        }

        private void BuildMenusAndTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Opening += delegate { this.menuOpen = true; };
            menu.Closed += delegate
            {
                this.menuOpen = false;
                SendToDesktopBottom();
            };

            ToolStripMenuItem styleMenu = new ToolStripMenuItem("Style");
            AddStyleOption(styleMenu, "Round Gauges (Rings)", DisplayStyle.Round);
            AddStyleOption(styleMenu, "Minimal Lines (Bottom Bars)", DisplayStyle.MinimalLines);
            AddStyleOption(styleMenu, "Black Pill (Numbers Only)", DisplayStyle.BlackPill);
            menu.Items.Add(styleMenu);

            ToolStripMenuItem pauseMenu = new ToolStripMenuItem("Auto-Pause Behavior");
            AddPauseOption(pauseMenu, "Pause When Any Window Is Open (Desktop Only)", PauseMode.PauseAnyWindow);
            AddPauseOption(pauseMenu, "Pause Only In Fullscreen / Maximized", PauseMode.PauseFullscreen);
            AddPauseOption(pauseMenu, "Always Active (Never Pause)", PauseMode.AlwaysActive);
            menu.Items.Add(pauseMenu);

            ToolStripMenuItem transparentItem = new ToolStripMenuItem("Transparent Over Wallpaper");
            transparentItem.Checked = this.settings.TransparentMode;
            transparentItem.Click += delegate
            {
                this.settings.TransparentMode = !this.settings.TransparentMode;
                transparentItem.Checked = this.settings.TransparentMode;
                RebuildBackgroundCache();
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            };
            menu.Items.Add(transparentItem);

            ToolStripMenuItem lockItem = new ToolStripMenuItem("Lock Gauges (Click-Through)");
            lockItem.Checked = this.settings.Locked;
            lockItem.Click += delegate
            {
                this.settings.Locked = !this.settings.Locked;
                lockItem.Checked = this.settings.Locked;
                this.hoveredGauge = null;
                this.hoveredPill = false;
                ApplyLockStyle();
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            };
            menu.Items.Add(lockItem);

            ToolStripMenuItem refreshMenu = new ToolStripMenuItem("Refresh Rate");
            AddRefreshOption(refreshMenu, "250 ms (Fastest)", 250);
            AddRefreshOption(refreshMenu, "500 ms (Recommended)", 500);
            AddRefreshOption(refreshMenu, "1000 ms (Lowest CPU)", 1000);
            menu.Items.Add(refreshMenu);

            ToolStripMenuItem bgMenu = new ToolStripMenuItem("Colors & Background");
            bgMenu.DropDownItems.Add("Pick Accent Color...", null, delegate
            {
                using (ColorDialog dlg = new ColorDialog())
                {
                    dlg.Color = this.settings.AccentColor;
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        this.settings.AccentColor = dlg.Color;
                        this.settings.Save();
                        this.dirtyRender = true;
                        RenderLayeredFrame();
                    }
                }
            });
            bgMenu.DropDownItems.Add("Choose Background Image (Solid Mode)...", null, delegate
            {
                using (OpenFileDialog dlg = new OpenFileDialog())
                {
                    dlg.Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All Files|*.*";
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        this.settings.BackgroundImagePath = dlg.FileName;
                        this.settings.TransparentMode = false;
                        transparentItem.Checked = false;
                        this.settings.Save();
                        RebuildBackgroundCache();
                        this.dirtyRender = true;
                        RenderLayeredFrame();
                    }
                }
            });
            bgMenu.DropDownItems.Add("Pick Background Color (Solid Mode)...", null, delegate
            {
                using (ColorDialog dlg = new ColorDialog())
                {
                    dlg.Color = this.settings.BackgroundColor;
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        this.settings.BackgroundColor = dlg.Color;
                        this.settings.TransparentMode = false;
                        transparentItem.Checked = false;
                        this.settings.Save();
                        RebuildBackgroundCache();
                        this.dirtyRender = true;
                        RenderLayeredFrame();
                    }
                }
            });
            bgMenu.DropDownItems.Add("Clear Background Image", null, delegate
            {
                this.settings.BackgroundImagePath = string.Empty;
                this.settings.Save();
                RebuildBackgroundCache();
                this.dirtyRender = true;
                RenderLayeredFrame();
            });
            menu.Items.Add(bgMenu);

            ToolStripMenuItem gaugesMenu = new ToolStripMenuItem("Visible Gauges");
            List<ToolStripMenuItem> gaugeItems = new List<ToolStripMenuItem>();
            gaugesMenu.DropDownItems.Add("Compact Preset (Temp / Power / FPS)", null, delegate
            {
                SetGaugeVisibilityPreset(true);
                SyncGaugeMenuChecks(gaugeItems);
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            });
            gaugesMenu.DropDownItems.Add("Show All Metrics", null, delegate
            {
                SetGaugeVisibilityPreset(false);
                SyncGaugeMenuChecks(gaugeItems);
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            });
            gaugesMenu.DropDownItems.Add(new ToolStripSeparator());
            for (int i = 0; i < this.settings.Gauges.Count; i++)
            {
                ToolStripMenuItem gi = CreateGaugeToggleItem(this.settings.Gauges[i]);
                gaugeItems.Add(gi);
                gaugesMenu.DropDownItems.Add(gi);
            }
            menu.Items.Add(gaugesMenu);

            ToolStripMenuItem animItem = new ToolStripMenuItem("Animate Rings");
            animItem.Checked = this.settings.AnimateRings;
            animItem.Click += delegate
            {
                this.settings.AnimateRings = !this.settings.AnimateRings;
                animItem.Checked = this.settings.AnimateRings;
                SyncAnimationTimer();
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            };
            menu.Items.Add(animItem);

            ToolStripMenuItem statusItem = new ToolStripMenuItem("Show Status Bar");
            statusItem.Checked = this.settings.ShowStatusBar;
            statusItem.Click += delegate
            {
                this.settings.ShowStatusBar = !this.settings.ShowStatusBar;
                statusItem.Checked = this.settings.ShowStatusBar;
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            };
            menu.Items.Add(statusItem);

            ToolStripMenuItem diagItem = new ToolStripMenuItem("Show Sensor Diagnostics");
            diagItem.Click += delegate
            {
                this.showDiagnostics = !this.showDiagnostics;
                diagItem.Checked = this.showDiagnostics;
                PollTelemetry(true);
                this.dirtyRender = true;
                RenderLayeredFrame();
            };
            menu.Items.Add(diagItem);

            ToolStripMenuItem startupItem = new ToolStripMenuItem("Start with Windows");
            startupItem.Checked = IsStartupEnabled();
            startupItem.Click += delegate
            {
                bool next = !IsStartupEnabled();
                SetStartupEnabled(next);
                startupItem.Checked = IsStartupEnabled();
            };
            menu.Items.Add(startupItem);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Reset Layout", null, delegate
            {
                this.settings.ResetAllLayouts(Screen.PrimaryScreen.Bounds);
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            });
            menu.Items.Add("Exit", null, delegate { this.Close(); });

            this.sharedMenu = menu;
            this.ContextMenuStrip = menu;

            this.trayGeneratedIcon = CreateTrayIcon(this.settings.AccentColor);
            this.trayIcon = new NotifyIcon();
            this.trayIcon.Icon = this.trayGeneratedIcon;
            this.trayIcon.Text = "PC Monitoring (Afterburner + RTSS)";
            this.trayIcon.ContextMenuStrip = menu;
            this.trayIcon.Visible = true;
        }

        private void SyncGaugeMenuChecks(List<ToolStripMenuItem> items)
        {
            for (int i = 0; i < items.Count && i < this.settings.Gauges.Count; i++)
            {
                items[i].Checked = this.settings.Gauges[i].Visible;
            }
        }

        private void AddPauseOption(ToolStripMenuItem parent, string label, PauseMode mode)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.Checked = (this.settings.PauseBehavior == mode);
            item.Click += delegate
            {
                this.settings.PauseBehavior = mode;
                for (int i = 0; i < parent.DropDownItems.Count; i++)
                {
                    ToolStripMenuItem sibling = parent.DropDownItems[i] as ToolStripMenuItem;
                    if (sibling != null) sibling.Checked = false;
                }
                item.Checked = true;
                this.settings.Save();
                SyncVisibilityTimer();
                UpdatePauseState();
            };
            parent.DropDownItems.Add(item);
        }

        private void AddStyleOption(ToolStripMenuItem parent, string label, DisplayStyle style)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.Checked = (this.settings.Style == style);
            item.Click += delegate
            {
                this.settings.Style = style;
                this.hoveredGauge = null;
                this.hoveredPill = false;
                for (int i = 0; i < parent.DropDownItems.Count; i++)
                {
                    ToolStripMenuItem sibling = parent.DropDownItems[i] as ToolStripMenuItem;
                    if (sibling != null) sibling.Checked = false;
                }
                item.Checked = true;
                SyncAnimationTimer();
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            };
            parent.DropDownItems.Add(item);
        }

        private ToolStripMenuItem CreateGaugeToggleItem(MetricGaugeConfig gauge)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(gauge.Title);
            item.Checked = gauge.Visible;
            item.Click += delegate
            {
                gauge.Visible = !gauge.Visible;
                item.Checked = gauge.Visible;
                this.settings.Save();
                this.dirtyRender = true;
                RenderLayeredFrame();
            };
            return item;
        }

        private void AddRefreshOption(ToolStripMenuItem parent, string label, int ms)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.Checked = (this.settings.RefreshIntervalMs == ms);
            item.Click += delegate
            {
                this.settings.RefreshIntervalMs = ms;
                this.telemetryTimer.Interval = ms;
                for (int i = 0; i < parent.DropDownItems.Count; i++)
                {
                    ToolStripMenuItem sibling = parent.DropDownItems[i] as ToolStripMenuItem;
                    if (sibling != null) sibling.Checked = false;
                }
                item.Checked = true;
                this.settings.Save();
            };
            parent.DropDownItems.Add(item);
        }

        private static Icon CreateTrayIcon(Color accent)
        {
            using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(240, 14, 18, 28)))
                using (Pen ring = new Pen(accent, 3.0f))
                using (Font f = new Font("Segoe UI", 8.0f, FontStyle.Bold))
                using (StringFormat sf = new StringFormat())
                {
                    g.FillEllipse(bg, 2, 2, 28, 28);
                    g.DrawEllipse(ring, 3, 3, 26, 26);
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("PC", f, Brushes.White, new RectangleF(2, 2, 28, 28), sf);
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    Win32Native.DestroyIcon(hIcon);
                }
            }
        }

        private static void RepairStaleStartupPath()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRunKey, true))
                {
                    if (key == null) return;
                    string existing = key.GetValue(StartupAppName) as string;
                    if (string.IsNullOrEmpty(existing)) return;

                    string expected = "\"" + Application.ExecutablePath + "\"";
                    if (!string.Equals(existing.Trim(), expected, StringComparison.OrdinalIgnoreCase))
                    {
                        key.SetValue(StartupAppName, expected);
                    }
                }
            }
            catch (Exception)
            {
                // Ignore registry errors
            }
        }

        private static bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRunKey, false))
                {
                    if (key == null) return false;
                    string val = key.GetValue(StartupAppName) as string;
                    if (string.IsNullOrEmpty(val)) return false;

                    string clean = val.Trim().Trim('"');
                    if (!string.Equals(clean, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }

                using (RegistryKey approved = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKey, false))
                {
                    if (approved != null)
                    {
                        byte[] data = approved.GetValue(StartupAppName) as byte[];
                        if (data != null && data.Length > 0 && (data[0] & 1) != 0)
                        {
                            return false;
                        }
                    }
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void SetStartupEnabled(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRunKey, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        key.SetValue(StartupAppName, "\"" + Application.ExecutablePath + "\"");
                    }
                    else
                    {
                        key.DeleteValue(StartupAppName, false);
                    }
                }

                if (enable)
                {
                    using (RegistryKey approved = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKey, true))
                    {
                        if (approved != null)
                        {
                            approved.DeleteValue(StartupAppName, false);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Ignore registry errors
            }
        }
    }
}
