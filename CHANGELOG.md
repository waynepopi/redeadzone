# Changelog

All notable changes to Deadzone will be documented in this file.

## [2.1.2] · Local test build

### Multiple controllers
- Each connected pad has its own profile, live preview, idle calibration timer and optional virtual Xbox output. One pad can recalibrate while another is in use.
- The controller menu changes which pad you edit. Switching the preview leaves active outputs running. Disconnecting one pad stops only its output. Reconnecting always starts with output off.
- Reconnection uses exact device keys. When identical pads are hard to distinguish, choose a profile, select **Identify pad**, release **A** and press it on the intended pad. Held buttons and input from an already assigned pad are ignored.
- Deadzone checks Windows device information to avoid reading its virtual outputs as physical input. Some XInput connections may appear only after you stop all outputs, wait a few seconds and refresh.

### Performance
- Deadzone sends each changed Xbox report on the poll that detects it and refreshes an unchanged report every 100 ms. A new output always sends its first sample. Stopping output or unplugging a pad still releases held controls immediately.
- Stick calibration keeps running while the preview is minimized or hidden. The window suspends its refresh timer and draws the latest values on restore.
- The input loop reuses frame storage, stick thresholds and unchanged results. An A press updates the pad indicator without rebuilding the controller menu.

### Dependencies
- Multi-controller support uses the existing SDL3 and HIDMaestro components, .NET and Windows Configuration Manager. It adds no third-party packages or drivers.

## [2.1.0]

### Stick response
- Both sticks now have a radial outer zone. A 10% outer zone reaches full response at 90% travel.
- Each stick can adjust its inner zone at rest. The shared wait defaults to eight seconds and the automatic limit defaults to 15%. Manual settings act as minimums.
- Existing profiles keep their previous response. Automatic learning is off by default and learned corrections expire when the session or settings change.

### Interface and performance
- A new Deadzone symbol and custom wordmark connect the app header, Windows icon, system tray and repository banner.
- Reworked the window around controller selection, output status, live input and output indicators, independent adjustments and one-click resets.
- Added an interactive offline preview with mouse and keyboard support.
- Drift tests now use elapsed time, support cancellation and present a separate action to apply the result.
- Cached drawing resources and unchanged frames reduce work while idle. The UI skips rendering when hidden.
- Switching or unplugging a controller stops output and resets the idle timer. The last selected profile is restored on reconnect.
- HIDMaestro initialization now waits until the user starts output. Input monitoring still works if output setup fails.

### Packaging
- Added a ZIP-only packaging option, checks for runtime license files and expanded third-party notices. No new runtime libraries.
- The installer makes the optional HidHide driver opt-in.

## [0.1.0] - 2026-09-22

### Initial open-source release

**Application**
- WPF desktop utility targeting Windows 10/11 x64
- Requires administrator privileges (UAC elevation via application manifest)

**Controller input**
- Physical game controller input via SDL3 (ppy.SDL3-CS 2026.722.0)
- Controller selection dropdown listing all connected SDL gamepads
- Preferred controller memory — reconnects to the last used controller on startup or reconnection
- Manual refresh to re-enumerate connected gamepads

**Deadzone processing**
- Independent radial inner deadzone for left and right sticks (0 %–100 %)
- Per-controller settings — each controller remembers its own left and right deadzone values

**Drift analysis**
- 3-second drift sampling with live visualization of raw stick samples
- Automatic suggested deadzone calculation based on observed drift magnitude
- One-click apply of suggested deadzone value

**Live visualization**
- Circular stick visualizer showing raw (unprocessed) and processed positions
- Real-time numeric X/Y readout for both raw and processed stick values

**Virtual output**
- HIDMaestro virtual Xbox Series X|S controller output (HIDMaestro.Core.dll v2.0.3)
- Manual Enable / Disable — virtual output is off by default and must be explicitly started
- Virtual controller uses the `xbox-series-xs-bt` profile

**System integration**
- System tray support — optional minimize to tray; double-click to restore; right-click context menu
- Start with Windows — optional elevated logon task via Windows Task Scheduler
- Start Minimized to Tray — suppresses the main window on `--startup` launch

**Settings**
- All settings persisted to `%LOCALAPPDATA%\Deadzone\settings.json`
- Settings include per-controller deadzone values, preferred controller, tray preferences, and startup options

**Distribution**
- Self-contained Windows x64 installer (Inno Setup 7)
- Self-contained standalone ZIP build
- SHA-256 checksums for all release assets
