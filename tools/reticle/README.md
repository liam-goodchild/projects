# Reticle

Reticle (`Reticle.exe`) is a portable, single-file Windows 10/11 system-tray utility for local screenshot capture, inline Lightshot-style annotation, and silent H.264 `.mp4` screen recording. It runs under standard user permissions (`asInvoker`) with zero network or cloud dependencies.

## Features

- **Portable & Non-Admin:** Self-contained `win-x64` single-file executable requiring no MSI installer, no pre-installed `.NET` runtime, and no administrator elevation.
- **Multi-Monitor `PerMonitorV2` Capture:** Captures the full virtual desktop at 1:1 physical pixel resolution with drag creation, inside-drag move, 8-handle resize, live `W × H` pixel readout, optional `KeepSelection`, and optional cursor capture.
- **Top Mode Toggle (`Screenshot` / `Video`):** Switch seamlessly between frozen-screen screenshot annotation and live-region `.mp4` video recording without leaving the selection overlay.
- **Inline Annotations:** Edge-flipping docked toolbars for **Pen**, **Line**, **Arrow**, **Rectangle**, **Highlighter**, **Text**, and **Blur / Pixelate** redaction, plus **Color picker**, scroll-wheel stroke/font sizing, and multi-step **Undo** (`Ctrl+Z`).
- **Screenshot Export:** Copy to clipboard (`Ctrl+C`), Save (`Ctrl+S` in `.png`, `.jpg` with quality `1–100`, or `.bmp`), Print (`Ctrl+P`), and clickable tray notifications that highlight saved files in Windows Explorer.
- **Silent H.264 `.mp4` Screen Recording:** Uses built-in Windows Media Foundation (`IMFSinkWriter`) with configurable frame rate (default 30 FPS), pause/resume timestamp compensation, and capture-excluded (`WDA_EXCLUDEFROMCAPTURE`) outer region border and floating control bar.
- **Quick Video Preview & Clipboard Drop:** Post-recording preview with playback/scrubbing, **Copy to Clipboard** (`CF_HDROP` file list ready to paste directly into Microsoft Teams, Slack, Outlook, or Explorer), **Save As**, and automatic 24-hour rolling cache cleanup.
- **Strict Local Boundary:** Zero cloud upload, account sign-in, telemetry, reverse image search, social sharing, or outbound network calls.

## Default Shortcuts

| Action | Shortcut | Notes |
| --- | --- | --- |
| Capture Screenshot (Global) | `Shift+P` | Enabled by default; configurable in **Options → Hotkeys** |
| Record Screen (Global) | `Ctrl+Shift+R` | Enabled by default; configurable in **Options → Hotkeys** |
| Instant Fullscreen Save (Global) | `PrintScreen` | Disabled by default; enable in **Options → Hotkeys** |
| Select Fullscreen (Overlay) | `Ctrl+A` | Selects the entire virtual desktop |
| Undo Annotation (Overlay) | `Ctrl+Z` | Removes the most recent annotation item |
| Copy Screenshot / Video | `Ctrl+C` | Copies composited bitmap (Overlay) or `CF_HDROP` `.mp4` (Preview) |
| Save Screenshot / Video | `Ctrl+S` | Opens Save / Save As dialog remembering the last folder |
| Print Screenshot (Overlay) | `Ctrl+P` | Aspect-aware print dialog |
| Resize Tool / Font (Overlay) | `Mouse Wheel` | Scales stroke width, text size, or pixelation block size |
| Cancel / Close | `Esc` / `Right-Click` | Cancels selection or closes preview |

## User Data Locations

- **Settings:** `%APPDATA%\Reticle\settings.json`
- **Temporary Video Cache (24h retention):** `%LOCALAPPDATA%\Reticle\Captures\Reticle_<timestamp>.mp4`
- **Optional Startup Registration:** `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Reticle`

## Build, Test, and Publish

Requires the `.NET 8.0 SDK` on Windows.

```powershell
# Run automated unit and integration tests
dotnet test Reticle.sln --configuration Release --nologo

# Build with warnings treated as errors
dotnet build Reticle.sln --configuration Release --nologo -warnaserror

# Check code formatting
dotnet format Reticle.sln --verify-no-changes --no-restore

# Publish portable self-contained single-file win-x64 executable
dotnet publish src/Reticle.App/Reticle.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o artifacts/publish
```

The standalone portable executable is emitted to `artifacts/publish/Reticle.exe`.
