# PcMonitorWallpaper

A lightweight, zero-`localhost` Windows desktop hardware monitoring overlay powered directly by **MSI Afterburner** and **RivaTuner Statistics Server (RTSS)** shared memory—designed to float cleanly over any **Wallpaper Engine** wallpaper (or run standalone).

---

## Features

- **Zero `localhost`, Zero Disk Logs:** Reads `MAHMSharedMemory` (MSI Afterburner) and `RTSSSharedMemoryV2` (RivaTuner) straight from Windows RAM.
- **Three Switchable Visual Styles** (with independent saved layouts in `settings.ini`):
  1. **Round Gauges (Rings):** Animated double-ring circular gauges with progress arcs.
  2. **Minimal Lines:** Clean borderless labels and values with thin horizontal progress bars and live history sparklines.
  3. **Black Pill (Numbers Only):** Compact rounded black capsule (`CPU`, `GPU`, `FPS`, `RAM`) with color-coded group labels and crisp white numbers.
- **Auto-Pause When Apps Are Open (Desktop-Only Mode):**
  - Automatically pauses telemetry polling and ring animations (`~0%` CPU) whenever any non-minimized window is open, and immediately resumes when all windows are minimized.
  - Configurable from the menu (**Auto-Pause Behavior**: `Pause When Any Window Is Open`, `Pause Only In Fullscreen / Maximized`, or `Always Active`).
- **Optimized for Low-End PCs:**
  - Persistent top-down GDI DIB section (`CreateDIBSection`) with zero per-frame bitmap churn.
  - Tight bounding-box layered window sizing (`UpdateLayeredWindow` + `HWND_BOTTOM`) so only your widgets are drawn and empty space is 100% click-through.
  - Dirty-check frame skipping when sensor values have not changed.
  - Zero external runtime dependencies (targets built-in Windows .NET Framework 4.x).
- **Multi-GPU / APU Support:** Automatically selects your discrete GPU (e.g., Radeon RX 7600 over integrated Vega graphics) when multiple GPUs are present in Afterburner.
- **Interactive Controls:** Drag widgets anywhere, resize from the edge/corner (or mouse wheel to scale in Black Pill mode), toggle individual metrics or the **Compact Preset**, enable **Lock Gauges (Click-Through)**, and toggle **Start with Windows** from the system tray icon.

---

## Quick Start

1. Keep **MSI Afterburner** and **RivaTuner Statistics Server (RTSS)** running in the background.
2. In MSI Afterburner (**Settings → Monitoring**), check the sensors you want to display (`CPU usage`, `CPU temperature`, `CPU power`, `CPU clock`, `GPU usage`, `GPU temperature`, `GPU temperature 2` / HotSpot, `Power`, `Memory usage`, `RAM usage`).
3. Run `PcMonitorWallpaper.exe`.
4. **Right-click** any widget (or the **PC** tray icon) to switch styles, set refresh rate (`250 ms` / `500 ms` / `1000 ms`), toggle **Visible Gauges**, inspect raw sensors via **Show Sensor Diagnostics**, lock click-through, or enable **Start with Windows**.

---

## Building from Source

No Visual Studio or `.NET SDK` install is required—Windows 10/11 includes the `csc.exe` compiler used by `build.bat`:

```bat
build.bat
```

Verify shared-memory connectivity from the command line without opening the UI:

```powershell
.\PcMonitorWallpaper.exe --self-test
```

---

## Repository Structure

```text
.
├── .github/workflows/build.yml   # Windows CI build + self-test workflow
├── native/
│   ├── Program.cs                # Entry point & --self-test CLI
│   ├── SharedMemoryReaders.cs    # MAHMSharedMemory & RTSSSharedMemoryV2 readers + Win32 P/Invoke
│   ├── WallpaperForm.cs          # Layered DIB renderer, styles, tray menu & interactions
│   └── WidgetConfig.cs           # Per-style layout & settings.ini persistence
├── build.bat                     # Compiles PcMonitorWallpaper.exe using built-in csc.exe
├── PcMonitorWallpaper.exe        # Prebuilt executable
├── preview.jpg                   # Preview image
├── project.json                  # Metadata
├── .gitattributes
├── .gitignore
└── LICENSE
```
