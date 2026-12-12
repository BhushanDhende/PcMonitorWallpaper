using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace PcMonitorWallpaper
{
    internal enum DisplayStyle
    {
        Round = 0,
        MinimalLines = 1,
        BlackPill = 2
    }

    internal enum PauseMode
    {
        PauseAnyWindow = 0,
        PauseFullscreen = 1,
        AlwaysActive = 2
    }

    internal sealed class MetricGaugeConfig
    {
        public string Id;
        public string Title;
        public string Unit;
        public int X;
        public int Y;
        public int Size;
        public int LineX;
        public int LineY;
        public int LineWidth;
        public bool Visible;

        public MetricGaugeConfig(string id, string title, string unit, int x, int y, int size, int lineX, int lineY, int lineWidth)
        {
            this.Id = id;
            this.Title = title;
            this.Unit = unit;
            this.X = x;
            this.Y = y;
            this.Size = size;
            this.LineX = lineX;
            this.LineY = lineY;
            this.LineWidth = lineWidth;
            this.Visible = true;
        }
    }

    internal sealed class AppSettings
    {
        public DisplayStyle Style;
        public PauseMode PauseBehavior;
        public int RefreshIntervalMs;
        public bool AnimateRings;
        public bool ShowStatusBar;
        public bool TransparentMode;
        public bool Locked;
        public Color BackgroundColor;
        public Color AccentColor;
        public string BackgroundImagePath;
        public int GpuIndexOverride;
        public int PillX;
        public int PillY;
        public float PillScale;
        public List<MetricGaugeConfig> Gauges;

        public AppSettings()
        {
            this.Style = DisplayStyle.Round;
            this.PauseBehavior = PauseMode.PauseAnyWindow;
            this.RefreshIntervalMs = 500;
            this.AnimateRings = true;
            this.ShowStatusBar = true;
            this.TransparentMode = true;
            this.Locked = false;
            this.BackgroundColor = Color.FromArgb(14, 17, 24);
            this.AccentColor = Color.FromArgb(0, 212, 255);
            this.BackgroundImagePath = string.Empty;
            this.GpuIndexOverride = -1;
            this.PillX = 40;
            this.PillY = 40;
            this.PillScale = 1.0f;
            this.Gauges = new List<MetricGaugeConfig>();
        }

        public static string GetSettingsFilePath()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string localPath = Path.Combine(exeDir, "settings.ini");
            try
            {
                string probe = Path.Combine(exeDir, ".write_test.tmp");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return localPath;
            }
            catch (Exception)
            {
                string appDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WallpaperEnginePcMonitoring");
                Directory.CreateDirectory(appDataDir);
                return Path.Combine(appDataDir, "settings.ini");
            }
        }

        public static AppSettings LoadOrCreateDefault(Rectangle screenBounds)
        {
            AppSettings settings = new AppSettings();
            settings.ResetAllLayouts(screenBounds);

            string path = GetSettingsFilePath();
            if (!File.Exists(path))
            {
                return settings;
            }

            try
            {
                Dictionary<string, MetricGaugeConfig> byId = new Dictionary<string, MetricGaugeConfig>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < settings.Gauges.Count; i++)
                {
                    byId[settings.Gauges[i].Id] = settings.Gauges[i];
                }

                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                    {
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    if (key == "DisplayStyle")
                    {
                        DisplayStyle parsedStyle;
                        if (TryParseDisplayStyle(val, out parsedStyle))
                        {
                            settings.Style = parsedStyle;
                        }
                    }
                    else if (key == "PauseMode")
                    {
                        PauseMode parsedPause;
                        if (TryParsePauseMode(val, out parsedPause))
                        {
                            settings.PauseBehavior = parsedPause;
                        }
                    }
                    else if (key == "RefreshIntervalMs")
                    {
                        int parsed;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed >= 100 && parsed <= 5000)
                        {
                            settings.RefreshIntervalMs = parsed;
                        }
                    }
                    else if (key == "AnimateRings")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) settings.AnimateRings = b;
                    }
                    else if (key == "ShowStatusBar")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) settings.ShowStatusBar = b;
                    }
                    else if (key == "TransparentMode")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) settings.TransparentMode = b;
                    }
                    else if (key == "Locked")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) settings.Locked = b;
                    }
                    else if (key == "BackgroundColor")
                    {
                        Color c;
                        if (TryParseColor(val, out c)) settings.BackgroundColor = c;
                    }
                    else if (key == "AccentColor")
                    {
                        Color c;
                        if (TryParseColor(val, out c)) settings.AccentColor = c;
                    }
                    else if (key == "BackgroundImagePath")
                    {
                        settings.BackgroundImagePath = val;
                    }
                    else if (key == "GpuIndexOverride")
                    {
                        int parsed;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                        {
                            settings.GpuIndexOverride = parsed;
                        }
                    }
                    else if (key == "PillLayout")
                    {
                        string[] parts = val.Split(',');
                        if (parts.Length >= 3)
                        {
                            int px, py;
                            float ps;
                            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out px) &&
                                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out py) &&
                                float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out ps))
                            {
                                settings.PillX = px;
                                settings.PillY = py;
                                settings.PillScale = Math.Max(0.6f, Math.Min(2.5f, ps));
                            }
                        }
                    }
                    else if (key.StartsWith("Gauge."))
                    {
                        string id = key.Substring("Gauge.".Length);
                        MetricGaugeConfig gauge;
                        if (byId.TryGetValue(id, out gauge))
                        {
                            string[] parts = val.Split(',');
                            if (parts.Length >= 3)
                            {
                                int x, y, size;
                                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) &&
                                    int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) &&
                                    int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out size))
                                {
                                    gauge.X = x;
                                    gauge.Y = y;
                                    gauge.Size = Math.Max(100, Math.Min(600, size));
                                }
                            }
                            if (parts.Length >= 4)
                            {
                                bool vis;
                                if (bool.TryParse(parts[3], out vis))
                                {
                                    gauge.Visible = vis;
                                }
                            }
                        }
                    }
                    else if (key.StartsWith("LineGauge."))
                    {
                        string id = key.Substring("LineGauge.".Length);
                        MetricGaugeConfig gauge;
                        if (byId.TryGetValue(id, out gauge))
                        {
                            string[] parts = val.Split(',');
                            if (parts.Length >= 3)
                            {
                                int lx, ly, lw;
                                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out lx) &&
                                    int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ly) &&
                                    int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out lw))
                                {
                                    gauge.LineX = lx;
                                    gauge.LineY = ly;
                                    gauge.LineWidth = Math.Max(140, Math.Min(650, lw));
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Keep defaults on malformed file
            }

            return settings;
        }

        public void Save()
        {
            try
            {
                List<string> lines = new List<string>();
                lines.Add("# Wallpaper Engine PC Monitoring Settings");
                lines.Add("DisplayStyle=" + this.Style.ToString());
                lines.Add("PauseMode=" + this.PauseBehavior.ToString());
                lines.Add("RefreshIntervalMs=" + this.RefreshIntervalMs.ToString(CultureInfo.InvariantCulture));
                lines.Add("AnimateRings=" + this.AnimateRings.ToString());
                lines.Add("ShowStatusBar=" + this.ShowStatusBar.ToString());
                lines.Add("TransparentMode=" + this.TransparentMode.ToString());
                lines.Add("Locked=" + this.Locked.ToString());
                lines.Add("BackgroundColor=" + ColorToHex(this.BackgroundColor));
                lines.Add("AccentColor=" + ColorToHex(this.AccentColor));
                lines.Add("BackgroundImagePath=" + (this.BackgroundImagePath ?? string.Empty));
                lines.Add("GpuIndexOverride=" + this.GpuIndexOverride.ToString(CultureInfo.InvariantCulture));
                lines.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "PillLayout={0},{1},{2:0.##}",
                    this.PillX, this.PillY, this.PillScale));

                for (int i = 0; i < this.Gauges.Count; i++)
                {
                    MetricGaugeConfig g = this.Gauges[i];
                    lines.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "Gauge.{0}={1},{2},{3},{4}",
                        g.Id, g.X, g.Y, g.Size, g.Visible));
                    lines.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "LineGauge.{0}={1},{2},{3}",
                        g.Id, g.LineX, g.LineY, g.LineWidth));
                }

                File.WriteAllLines(GetSettingsFilePath(), lines.ToArray());
            }
            catch (Exception)
            {
                // Ignore save failures
            }
        }

        public void ResetAllLayouts(Rectangle screenBounds)
        {
            Dictionary<string, bool> prevVisibility = new Dictionary<string, bool>();
            for (int i = 0; i < this.Gauges.Count; i++)
            {
                prevVisibility[this.Gauges[i].Id] = this.Gauges[i].Visible;
            }

            this.Gauges.Clear();

            // Round layout: 4x3 centered grid
            int cols = 4;
            int rows = 3;
            int gaugeSize = Math.Max(150, Math.Min(230, Math.Min(screenBounds.Width / 6, screenBounds.Height / 4)));
            int gapX = Math.Max(24, gaugeSize / 5);
            int gapY = Math.Max(24, gaugeSize / 5);

            int totalW = cols * gaugeSize + (cols - 1) * gapX;
            int totalH = rows * gaugeSize + (rows - 1) * gapY;
            int startX = Math.Max(20, (screenBounds.Width - totalW) / 2);
            int startY = Math.Max(20, (screenBounds.Height - totalH) / 2);

            // Minimal Lines layout: clean 6x2 horizontal bar strip near bottom of screen (like minimalist Rainmeter/Wallpaper Engine setups)
            int lineCols = 6;
            int lineWidth = Math.Max(170, Math.Min(260, (screenBounds.Width - 180) / lineCols));
            int lineGapX = 22;
            int lineGapY = 58;
            int lineTotalW = lineCols * lineWidth + (lineCols - 1) * lineGapX;
            int lineStartX = Math.Max(24, (screenBounds.Width - lineTotalW) / 2);
            int lineStartY = Math.Max(40, screenBounds.Height - 195);

            // Black Pill default position: centered near top or bottom-center
            this.PillScale = 1.0f;
            this.PillX = Math.Max(20, (screenBounds.Width - 720) / 2);
            this.PillY = 34;

            string[,] spec = new string[,]
            {
                { "CpuLoad", "CPU LOAD", "%" },
                { "CpuTemp", "CPU TEMP", "°C" },
                { "CpuPower", "CPU POWER", "W" },
                { "CpuClock", "CPU CLOCK", "GHz" },

                { "GpuLoad", "GPU LOAD", "%" },
                { "GpuTemp", "GPU TEMP", "°C" },
                { "GpuHotSpot", "HOTSPOT", "°C" },
                { "GpuPower", "GPU POWER", "W" },

                { "Fps", "FPS", "" },
                { "AvgFps", "AVG FPS", "" },
                { "Vram", "VRAM", "GB" },
                { "Ram", "RAM", "GB" }
            };

            for (int idx = 0; idx < 12; idx++)
            {
                int r = idx / cols;
                int c = idx % cols;
                int x = startX + c * (gaugeSize + gapX);
                int y = startY + r * (gaugeSize + gapY);

                int lr = idx / lineCols;
                int lc = idx % lineCols;
                int lx = lineStartX + lc * (lineWidth + lineGapX);
                int ly = lineStartY + lr * lineGapY;

                MetricGaugeConfig g = new MetricGaugeConfig(spec[idx, 0], spec[idx, 1], spec[idx, 2], x, y, gaugeSize, lx, ly, lineWidth);
                bool vis;
                if (prevVisibility.TryGetValue(g.Id, out vis))
                {
                    g.Visible = vis;
                }
                this.Gauges.Add(g);
            }
        }

        private static bool TryParseDisplayStyle(string val, out DisplayStyle style)
        {
            style = DisplayStyle.Round;
            if (string.Equals(val, "Round", StringComparison.OrdinalIgnoreCase))
            {
                style = DisplayStyle.Round;
                return true;
            }
            if (string.Equals(val, "MinimalLines", StringComparison.OrdinalIgnoreCase))
            {
                style = DisplayStyle.MinimalLines;
                return true;
            }
            if (string.Equals(val, "BlackPill", StringComparison.OrdinalIgnoreCase))
            {
                style = DisplayStyle.BlackPill;
                return true;
            }
            return false;
        }

        private static bool TryParsePauseMode(string val, out PauseMode mode)
        {
            mode = PauseMode.PauseAnyWindow;
            if (string.Equals(val, "PauseAnyWindow", StringComparison.OrdinalIgnoreCase))
            {
                mode = PauseMode.PauseAnyWindow;
                return true;
            }
            if (string.Equals(val, "PauseFullscreen", StringComparison.OrdinalIgnoreCase))
            {
                mode = PauseMode.PauseFullscreen;
                return true;
            }
            if (string.Equals(val, "AlwaysActive", StringComparison.OrdinalIgnoreCase))
            {
                mode = PauseMode.AlwaysActive;
                return true;
            }
            return false;
        }

        private static string ColorToHex(Color c)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        private static bool TryParseColor(string hex, out Color color)
        {
            color = Color.Black;
            if (string.IsNullOrEmpty(hex) || hex[0] != '#' || hex.Length != 7)
            {
                return false;
            }
            try
            {
                int r = int.Parse(hex.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                int g = int.Parse(hex.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                int b = int.Parse(hex.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                color = Color.FromArgb(r, g, b);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
