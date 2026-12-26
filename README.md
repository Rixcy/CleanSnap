<div align="center">

![CleanSnap — Fast, native CleanShot-style screenshots for Windows](docs/images/banner.jpg)

<br/>

[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?style=for-the-badge&logo=windows&logoColor=white)](#download--install)
[![macOS 14+](https://img.shields.io/badge/macOS-14%2B-111827?style=for-the-badge&logo=apple)](#macos)
[![.NET 8 WPF](https://img.shields.io/badge/.NET%208-WPF-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](#build-from-source)
[![Latest Release](https://img.shields.io/github/v/release/Rixcy/CleanSnap?style=for-the-badge&color=0284C7&label=Download)](https://github.com/Rixcy/CleanSnap/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-38BDF8?style=for-the-badge)](LICENSE)

**A fast, lightweight, native Windows and Mac screenshot tool, with Windows screen recording, inspired by CleanShot X.**

[Mac setup and shortcuts](#macos) · [Windows setup](#download--install)

Instant `Win + Shift + S` (Windows) or `Control + Option + S` (Mac) region capture with crosshair guidelines & an 8× magnifier loupe, a Quick Access overlay in any screen corner with swipe-to-dismiss, drag-to-pin zoomable floating windows, and local MP4 video capture on Windows.

</div>

---

![CleanSnap Features — Capture & Align, Quick Access, Drag to Pin & Zoom](docs/images/features.jpg)

## macOS

CleanSnap runs in the menu bar on macOS 14 or later. One universal app supports Apple silicon and Intel.

1. Get **CleanSnap-x.x.x-macos-universal.zip** from [Releases](https://github.com/Rixcy/CleanSnap/releases/latest). Compare `shasum -a 256` on the ZIP with the release's `SHA256SUMS.txt`.
2. Unzip, move CleanSnap to Applications and launch it. The app has an ad hoc signature without Developer ID or notarization. macOS may block the first launch. See [Apple's guidance on opening apps](https://support.apple.com/en-us/102445) or build from source below.
3. Allow CleanSnap under **System Settings → Privacy & Security → Screen Recording** (also called **Screen & System Audio Recording**). Retry in setup or quit and reopen if prompted. Updates may require fresh consent.
4. Choose a shortcut, folder, file format, preview corner and login preference. The defaults copy the image and save a PNG in **Pictures → CleanSnap**. Reopen **Settings** from the menu bar to change these choices.

| Action | Mac controls |
|---|---|
| Select an area on one display | Control + Option + S or **Capture Region** in the menu bar, then drag. Choose **Change** if the shortcut is taken. |
| Adjust selection | Shift for a square, Space to reposition while dragging, arrows for one pixel or Shift + arrows for ten. Return sets the first corner and Return again captures. |
| Sample a color or cancel | C copies the hex color. Escape or right-click cancels. |
| Use a preview | Click to copy, swipe toward the edge to dismiss, drag inward into another app or Command-drag to pin. Right-click to save or reveal in Finder. |
| Use a pin | Drag to move, scroll to zoom, Option-drag to pan and Shift-scroll to change opacity. Double-click toggles zoom. Escape or right-click closes the pin. |

**Recent Captures** holds the last ten images for this session. Dismissing a preview keeps its file. Saving, revealing or dragging an unsaved capture creates a file in the selected folder. Set a dismissal timer in Quick Access if desired. The Mac app does not monitor paste shortcuts.

### Build on a Mac

With Xcode 15 or later and the macOS 14 SDK or later, run the following from the repository root.

```bash
bash macOS/build.sh
open dist/CleanSnap-1.0.0-macos-universal.zip
```

The script runs the capture model tests, builds both architectures, verifies the bundle signature before and after extraction and prints the ZIP checksum. Pass a version such as `v1.2.3` to build a versioned archive. To run only the model tests with Swift installed, use `cat macOS/Sources/CaptureModel.swift macOS/Tests/main.swift | swift -`.

## Windows features

### Precision Region Capture
- **Global `Win + Shift + S` capture** *(fully customizable)* — intercepts the shortcut cleanly via a low-level Windows keyboard hook (`WH_KEYBOARD_LL`) with Start-Menu suppression, requiring no administrator privileges or registry edits.
- **Per-Monitor DPI v2 aware** — captures all monitors at exact 1:1 physical pixels even on mixed-DPI multi-monitor setups.
- **Crosshair & alignment guidelines** — full-screen dual-contrast aiming crosshairs, edge-extension alignment guides, subtle rule-of-thirds grid, and a live physical pixel dimension pill (`W × H`).
- **8× pixel magnifier loupe** — crisp nearest-neighbor pixel grid centered on the cursor with live cursor coordinates and `#RRGGBB` hex readout (press `C` while aiming to copy the hex color).
- **Optional color correction** — turn on **Auto-correct colors and contrast in captures** under **Settings → Capture & Quick Access** to reduce color casts and faded contrast in the selected region. Saves, clipboard copies, previews, and pins use the same corrected image. The magnifier and hex picker always show the original screen colors.

### Screen recording and window capture
- Press **Win + Shift + 5** or choose **Record Region** in the tray. Drag and release to start. Press the shortcut again or click the red tray icon to stop and save. Quitting from the tray finishes the file first.
- For a screenshot or video, **tap Space** before or during a drag. Hover to highlight a window and click to capture it. Space returns to region mode. Windows captures the window itself, even where other windows cover it. A recording follows a moving window and ends if it closes or changes size.
- Recordings include the cursor and save as silent H.264 MP4 files in your configured captures folder, even when screenshot auto-save is off. Very small or odd dimensions get black padding without capturing outside the selection.
- Recording uses Windows media support. The recording shortcut is reserved. If you previously assigned it to screenshots, the screenshot shortcut returns to Win + Shift + S.

### Quick Access Overlay
- **Pick any corner** — dock previews in **Bottom-Left**, **Bottom-Right**, **Top-Left**, or **Top-Right** from Settings or the system tray menu, stacking up to 4 recent captures cleanly.
- **Click to zoom** — click a preview and the screenshot grows into a large, zoomable window. The card stays in its corner, and `Esc` closes the zoomed view.
- **Swipe to dismiss** — click-and-flick toward the screen edge (or two-finger horizontal swipe on a trackpad) to whoosh a preview away while keeping the saved file.
- **Drag straight into apps** — drag a preview card inward to drop the screenshot directly into browsers, Slack, Discord, or Explorer (dismisses the card when accepted).
- **Hover for actions** — the card is just your screenshot until you mouse over it, then it dims and shows **Copy** (closes the card; `Alt + click` keeps it) and **Save**, plus corner icons to dismiss, pin, show in Explorer, or delete the file.
- **Pin anywhere** — click the pin icon, double-click the card, or `Ctrl + Drag` it onto your desktop to turn it into an always-on-top zoomable floating window.
- **CleanShot-style right-click menu** — Copy Image, Copy File, Copy File Path, Pin to Screen, Save As, Open in Default Viewer, Show in Explorer, Delete File & Dismiss, Dismiss.

### Zoomable Pinned Floating Windows
- **Always on top** with a minimal hover-only toolbar so pinned references stay clean and unobstructed.
- **Smooth zoom (20%–800%)** — scroll the mouse wheel to scale the window up to 85% of your screen, then seamlessly zoom and pan inside the viewport (switches to sharp nearest-neighbor pixel rendering above 220%).
- **`Ctrl + Scroll`** zooms inside the current window frame without resizing it.
- **`Shift + Scroll`** adjusts window opacity (`20%`–`100%`) for overlaying designs or specs.
- **Double-click** toggles `100%` / `200%`; **`Esc`** or **Middle-click** closes the pin.

### Auto-Save & System Tray
- Saves automatically to `%USERPROFILE%\screenshots` (`C:\Users\<You>\screenshots`) by default — customizable to any folder in Settings, with configurable PNG/JPEG format and filename prefix.
- Optional auto-copy puts a bitmap and lossless PNG on the clipboard. If you copy something else while CleanSnap saves a screenshot, the newer copy takes priority. Use **Copy Image** in Recent Captures to copy the screenshot again.
- In Settings, enable **Hide Quick Access preview after paste (Ctrl+V)** to dismiss only the preview for the image still on the clipboard. The shortcut triggers dismissal even if the target app rejects the paste. Menu pastes leave previews open.
- **Sharing a keyboard through [Deskflow](https://github.com/deskflow/deskflow)?** Turn on **Leave the shortcut to the other computer while Deskflow controls it** in Settings, so the same keys can take a screenshot there. This needs Deskflow's background service on this PC.
- **Pasting Mac images on Windows** — CleanSnap recognizes the [bitmap format sent by Deskflow 1.27](https://github.com/deskflow/deskflow/issues/10368) that some apps cannot paste. For image-only copies marked by Deskflow, it keeps the original bitmap and adds a Windows-compatible version on the clipboard. It skips mixed copies such as images with text or files. If large images never arrive, check the [server's clipboard size limit](https://github.com/deskflow/deskflow/blob/master/docs/Configuration.md#server).
- Single-instance system tray app with **Recent Captures** history and a **Start with Windows** toggle.

---

## Windows shortcuts & gestures

| Context | Action | Shortcut / Gesture |
|---|---|---|
| **Global** | Start region capture | `Win + Shift + S` *(customizable)* or left-click tray icon |
| **Global** | Select a recording area / stop and save | `Win + Shift + 5` |
| **Screenshot or video** | Switch between region and window selection | Tap `Space`, then click a highlighted window or drag a region |
| **Region Capture** | Reposition selection while dragging | Hold `Space` and move the mouse |
| **Region Capture** | Lock 1:1 square aspect ratio | Hold `Shift` |
| **Region Capture** | Precision cursor nudge (1px / 10px) | `Arrow keys` / `Shift + Arrow keys` |
| **Region Capture** | Copy `#RRGGBB` hex color under cursor | `C` |
| **Region Capture** | Cancel capture | `Esc` or `Right-click` |
| **Quick Access Card** | Zoom the screenshot | `Click` (`Esc` to close) |
| **Quick Access Card** | Drop image into Slack / Discord / browser / Explorer | Drag card inward into target app |
| **Quick Access Card** | Dismiss preview (keeps file) | Swipe toward screen edge (or click `✕`) |
| **Quick Access Card** | Pin to screen at drop location | `Ctrl + Drag` inward (or `Double-click` / pin button) |
| **Quick Access Card** | Full actions menu | `Right-click` |
| **Pinned Window** | Zoom window / zoom inside frame | `Mouse wheel` / `Ctrl + Mouse wheel` |
| **Pinned Window** | Adjust transparency (20%–100%) | `Shift + Mouse wheel` |
| **Pinned Window** | Reset to 100% / Toggle 200% | `0` / `Double-click` |
| **Pinned Window** | Close pin | `Esc` or `Middle-click` |

---

## Download & Install

For macOS, see [Mac installation](#macos). For Windows, grab the latest release from the [**Releases page**](https://github.com/Rixcy/CleanSnap/releases/latest) — **no .NET runtime or compilation required**:

1. **Windows Installer (Recommended):** Download **`CleanSnap-Setup-x.x.x.exe`** and run it.
   - Installs per-user (no Administrator prompt needed), creates Start Menu / Desktop shortcuts, and launches a guided **Welcome Setup** wizard on first run so you can pick your capture shortcut, screenshots folder, Quick Access corner, and Windows startup preference.
2. **Portable ZIP:** Download **`CleanSnap-x.x.x-win-x64-portable.zip`**, extract, and run `CleanSnap.exe` directly.

> **Windows SmartScreen note:** Because CleanSnap is an unsigned open-source app, Windows Defender SmartScreen may display *"Windows protected your PC"* on first launch. Click **More info → Run anyway** (or verify checksums in `SHA256SUMS.txt` / compile from source below).

---

## Build from Source

### Windows requirements
- Windows 10 version 2004 or later, or Windows 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
git clone https://github.com/Rixcy/CleanSnap.git
cd CleanSnap
dotnet build -c Release
```

Run the compiled app:
```powershell
.\bin\Release\net8.0-windows10.0.19041.0\CleanSnap.exe
```

### Update your own copy
```powershell
powershell -ExecutionPolicy Bypass -File scripts\update-windows.ps1
```
This builds the checkout into `%LOCALAPPDATA%\CleanSnap\builds` and starts the new version. It takes over from the running one once recording stops and its previews, pins and windows are closed, and updates **Start with Windows** if you use it. To update after every change, run it as your deploy or post-merge command.

### Capture checks

Run `dotnet run --project Tests/Logic/Logic.csproj` on any .NET 8 host for shortcut, selection, hit testing, padding, and Deskflow checks. On Windows, `dotnet run --project Tests/CaptureTests.csproj` also checks screenshot pixels, Deskflow images, window capture and handing over to an update, clicks a preview card (windows appear briefly) and encodes and reopens a short synthetic video.

Append `-- --window` to check capture of a covered test window on an interactive Windows desktop, or `-- --deskflow` to check Mac bitmap handling in memory without changing the clipboard.

### Publish a self-contained single-file executable
```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\publish\win-x64
```

> **Note on Windows 11's built-in `Win + Shift + S`:** While CleanSnap is running, its low-level hook intercepts `Win + Shift + S` before Windows' built-in `ScreenClippingHost.exe` sees it. Enable **Start CleanSnap automatically when signing in to Windows** in Settings to keep it active across restarts.

---

## Project Structure

```text
CleanSnap/
├── App.xaml(.cs)                     # Single-instance tray app & capture orchestration
├── macOS/                           # Native Swift menu bar app, tests and packaging
├── Models/
│   ├── AppSettings.cs                # Persistent JSON preferences (%APPDATA%\CleanSnap)
│   └── CaptureResult.cs              # Virtual desktop snapshot & cropped capture models
├── Services/
│   ├── Deskflow.cs                   # Tells when Deskflow has moved the keyboard elsewhere
│   ├── DeskflowClipboard.cs          # Makes Deskflow's Mac bitmaps pasteable on Windows
│   ├── DispatcherThread.cs           # Own threads for the keyboard hook and for saving and copying
│   ├── GlobalHotkeyHook.cs           # WH_KEYBOARD_LL hook with Win-key mask & recorder
│   ├── NativeMethods.cs              # Win32 P/Invoke declarations
│   ├── OverlayManager.cs             # 4-corner Quick Access stack & pinned window manager
│   ├── ScreenCaptureService.cs       # Virtual desktop snapshot and screenshot crops
│   ├── RegionFrame.cs                # Physical pixel capture shared by screenshots and video
│   ├── VideoRecorder.cs              # MP4 encoding through Windows MediaTranscoder
│   ├── WindowPicker.cs               # Window bounds in desktop stacking order
│   ├── WindowCapture.cs              # Isolated window frames from Windows Graphics Capture
│   ├── ScreenshotStorageService.cs   # Auto-save, clipboard (DIB+PNG), OLE drag-and-drop
│   ├── SingleInstance.cs             # One running copy, and handing over to a newer one
│   ├── StartupManager.cs             # HKCU Run key integration for Start with Windows
│   └── TrayIconFactory.cs            # Embedded multi-resolution tray icon loader
├── Windows/
│   ├── CaptureOverlayWindow.xaml(.cs)# Fullscreen guidelines, selection & 8× loupe
│   ├── QuickAccessOverlayWindow.xaml # Corner preview card, swipe-to-dismiss, drag-to-pin
│   ├── PinnedWindow.xaml(.cs)        # Always-on-top zoom/pan/opacity floating window
│   ├── OnboardingWindow.xaml(.cs)    # 3-step first-run setup wizard (shortcut, folder, corner)
│   └── SettingsWindow.xaml(.cs)      # Dark-mode preferences, hotkey recorder & 4-corner picker
├── installer/
│   └── CleanSnap.iss                 # Inno Setup 6 per-user Windows installer script
├── .github/workflows/
│   └── release.yml                   # Automated GitHub Actions release pipeline
├── site/
│   └── README.md                     # The website: how to run, test and publish it
└── Assets/
    ├── CleanSnap.ico                 # Multi-resolution app & tray icon (16px–256px)
    └── CleanSnap.png                 # 512×512 transparent master icon
```

---

## Privacy

CleanSnap runs 100% locally on your machine — no telemetry, no analytics, no accounts, and no network requests.

---

## License

Released under the [MIT License](LICENSE).
