# CleanSnap guide

[Mark up a screenshot](#mark-up-a-screenshot) · [Remove a background](#remove-a-background) · [macOS](#macos) · [Windows setup](#download--install) · [Edit a recording](#edit-a-recording) · [Windows shortcuts](#windows-shortcuts--gestures) · [Build on Windows](#build-from-source)

## Window shadows

Tap **Space** and click a window to capture it with a soft shadow on a light grey background. The shadow appears in pasted screenshots, saved images and recordings. Dragging to select an area leaves it unframed.

For just the window, turn off **Add a shadow to window captures** in **Settings → Capture & Quick Access** on Windows or **Settings → Capture** on Mac. The change applies to future captures.

## Mark up a screenshot

On Windows or Mac, right-click a screenshot preview or pin and choose **Mark Up & Export…**. You can also find this action under **Recent Captures**, even after dismissing the preview.

1. Choose a color. Drag with **Pen** to draw or **Circle** to outline an area. For **Text**, type a label, then click where you want it. **Undo** removes the last mark.
2. Compare PNG with JPEG at 92%, 70% and 45% quality. Each size comes from encoding the current image, including its marks. Select a format to see the exact byte count. You can skip drawing and just compare sizes.
3. Choose **Save a copy…**. CleanSnap writes the selected bytes at the original pixel dimensions, leaving the capture and your auto-save preferences alone.

## Remove a background

Open **Mark Up & Export…** for a screenshot on Windows or Mac, or stop a [Windows recording](#edit-a-recording) to open the video editor. Choose **Remove background**. The checkerboard shows which areas will be transparent. For best results, capture a clear subject that stands out from its surroundings.

Use the **Edge brush** to clean up the cutout. Adjust **Size** in pixels, then click or drag with **Erase** to clear leftover background or **Restore** to bring back original detail. Your annotations stay on top. With either brush selected, **Undo** (Ctrl+Z on Windows, ⌘Z on Mac) removes the last brush stroke visible here. Select a drawing tool to undo a mark instead.

For fine edges, use **+** and **−** to zoom up to 16×, or scroll over the detail on Windows or pinch on Mac. Choose **Pan** and drag to move around. To pan without switching brushes, hold Alt on Windows or Option on Mac while dragging. **Fit** shows the whole image again. Zoom changes only the preview: brush size stays in original pixels and the saved copy keeps the full frame.

For video, pause on the frame you want to fix. **This frame** is selected by default. Choose **All frames** before brushing to fix the same spot throughout the recording. The brush stays in place, so use **This frame** for moving edges. Trimming keeps each touch-up on its original frame.

Choose **Save a copy…** to keep the cutout, or **Restore background** to return to the original background and format. Both options keep your marks and trim. Removing the background again in the same editor brings back your brush strokes. Processing stays on your device and never changes the original file.

- Screenshots save as transparent PNGs at the original dimensions. JPEG cannot store transparency.
- Recordings save as silent MOV files with transparent PNG frames. The preview may skip frames, but export processes the whole selection at 24 fps. Trim first to save time and disk space, or choose **Cancel** during export. Use an editor that supports PNG video in MOV to see the transparency.

Windows uses a built-in model. If CleanSnap asks for the [Microsoft Visual C++ x64 Redistributable](https://aka.ms/vs/17/release/vc_redist.x64.exe), install it and restart CleanSnap. The Mac app uses Apple Vision.

## macOS

CleanSnap runs in the menu bar on macOS 14 or later. One universal app supports Apple silicon and Intel.

1. [Build the ZIP on a Mac](#build-on-a-mac) or download `CleanSnap-x.x.x-macos-universal.zip` if it’s available in the [latest release](https://github.com/Rixcy/CleanSnap/releases/latest). For downloads, compare `shasum -a 256` on the ZIP with the release’s `SHA256SUMS.txt`.
2. Unzip, move CleanSnap to Applications and launch it. Releases after 1.0.6 are signed and notarized by Apple. macOS may block earlier ones and your own builds the first time. See [Apple's guidance on opening apps](https://support.apple.com/en-us/102445).
3. Allow CleanSnap under **System Settings → Privacy & Security → Screen Recording** (also called **Screen & System Audio Recording**). Retry in setup or quit and reopen if prompted. Updating from 1.0.6 or earlier needs fresh consent, because the app’s signature changed.
4. Choose a shortcut, folder, file format, preview corner and login preference. The defaults copy each screenshot and save a PNG in **Pictures → CleanSnap**. Reopen **Settings** from the menu bar to change these choices.

| Action | Mac controls |
|---|---|
| Select an area on one display | Control + Option + S or **Capture Region** in the menu bar, then drag. Choose **Change** if the shortcut is taken. |
| Adjust selection | Shift for a square, Space to reposition while dragging, arrows for one pixel or Shift + arrows for ten. Return sets the first corner and Return again captures. |
| Capture a window | Tap Space before or during a drag, then click the highlighted window. You get the whole window, even where others cover it. Space returns to area selection. |
| Record | Control + Option + 5 or **Record Region** in the menu bar, then select an area or window. Press the shortcut again or click the red menu bar icon to stop. |
| Sample a color or cancel | C copies the hex color. Escape or right-click cancels. |
| Use a preview | Scroll up or down over a preview to make it larger or smaller. Click to copy, swipe toward the edge to dismiss, drag inward into another app or Command-drag to pin. Right-click to save or reveal in Finder. |
| Use a pin | Drag to move, scroll to zoom, Option-drag to pan and Shift-scroll to change opacity. Double-click toggles zoom. Press Escape or right-click and choose **Close Pin**. |
| Edit a screenshot | [Mark Up & Export](#mark-up-a-screenshot). Command + Z undoes a mark. Command + S saves a copy. |
| Inspect a cutout | Pinch or press `⌘=` / `⌘−` to zoom. Option-drag to pan. Press `⌘0` to fit. |

**Recent Captures** holds the last ten images for this session. Dismissing a preview keeps its file. Saving, revealing or dragging an unsaved capture creates a file in the selected folder. Set a dismissal timer in Quick Access if desired. The Mac app does not monitor paste shortcuts.

Recordings include the cursor and save as silent H.264 MP4 files in your captures folder, even when screenshot auto-save is off. Quitting finishes the file first. A window recording follows the window as it moves and ends if it closes or changes size. Areas larger than 4096 × 2304 pixels shrink to fit. Right-click the preview and choose **Open** to watch or trim it in your video player. The editor and background removal for recordings are only on Windows.

### Build on a Mac

With Xcode 15 or later and the macOS 14 SDK or later, run the following from the repository root.

```bash
bash macOS/build.sh
open dist/CleanSnap-1.0.0-macos-universal.zip
```

The script tests selection, markup and saved image files, builds both architectures, verifies the bundle signature before and after extraction and prints the ZIP checksum. Pass a version such as `v1.2.3` to build a versioned archive.

To sign and notarize with a Developer ID Application certificate in your keychain, set `ASC_KEY_PATH`, `ASC_KEY_ID` and `ASC_ISSUER_ID` for an App Store Connect API key, then add `--notarize` after the version. GitHub Actions builds only the Windows files for a release. `bash scripts/deploy.sh` publishes the next version from main. It stops before tagging if the notarized Mac ZIP for that version isn’t in `dist`, and adds the ZIP to the release once the Windows build finishes. If that last step fails, run `bash scripts/release-mac.sh v1.2.3`.

For just the tests on a Mac, run `cat macOS/Sources/{CaptureModel,Markup,WindowShadow}.swift macOS/Tests/main.swift | swift -`.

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

### Edit a recording

When you stop recording, CleanSnap saves the original MP4 and opens it in the editor. Quitting during recording saves the original and exits without opening the editor.

1. Click the timeline or drag the playhead to the first moment to keep and choose **Set start**. Move to the last moment and choose **Set end**. **Reset trim** restores the full duration.
2. Use **Play** or Space to preview the selection. Draw with **Pen**, **Circle** or **Text**. Marks stay visible throughout the selected clip. **Undo** removes the last mark without changing the trim.
3. Choose **Save a copy…** to write an MP4, or [remove the background](#remove-a-background) first to save a transparent MOV. Close the editor without saving to keep only the original.

### Quick Access Overlay
- **Pick any corner** — dock previews in **Bottom-Left**, **Bottom-Right**, **Top-Left**, or **Top-Right** from Settings or the system tray menu, stacking up to 4 recent captures cleanly.
- **Scroll to resize** a preview in place. Scroll up to enlarge it or down to shrink it. Move away and back to show the action buttons again.
- **Click to zoom** — click a preview and the screenshot grows into a large, zoomable window. The card stays in its corner, and `Esc` closes the zoomed view.
- **Swipe to dismiss** — click-and-flick toward the screen edge (or two-finger horizontal swipe on a trackpad) to whoosh a preview away while keeping the saved file.
- **Drag straight into apps** — drag a preview card inward to drop the screenshot directly into browsers, Slack, Discord, or Explorer (dismisses the card when accepted).
- **Hover for actions** — the card is just your screenshot until you mouse over it, then it dims and shows **Copy** (closes the card; `Alt + click` keeps it) and **Save**, plus corner icons to dismiss, pin, show in Explorer, or delete the file.
- **Pin anywhere** — click the pin icon, double-click the card, or `Ctrl + Drag` it onto your desktop to turn it into an always-on-top zoomable floating window.
- **Right-click menu**: Copy Image, Copy File, Copy File Path, [Mark Up & Export](#mark-up-a-screenshot), Pin to Screen, Save As, Open in Default Viewer, Show in Explorer, Delete File & Dismiss, Dismiss.

### Zoomable Pinned Floating Windows
- **Always on top** with a minimal hover-only toolbar so pinned references stay clean and unobstructed.
- **Smooth zoom (20%–800%)** — scroll the mouse wheel to scale the window up to 85% of your screen, then seamlessly zoom and pan inside the viewport (switches to sharp nearest-neighbor pixel rendering above 220%).
- **`Ctrl + Scroll`** zooms inside the current window frame without resizing it.
- **`Shift + Scroll`** adjusts window opacity (`20%`–`100%`) for overlaying designs or specs.
- **Double-click** toggles `100%` / `200%`; **`Esc`** or **Middle-click** closes the pin.

### Auto-Save & System Tray
- Saves automatically to `%USERPROFILE%\screenshots` (`C:\Users\<You>\screenshots`) by default — customizable to any folder in Settings, with configurable PNG/JPEG format and filename prefix.
- Optional auto-copy to clipboard (writes both DIB and lossless PNG streams so pasted screenshots stay crisp everywhere).
- In Settings, enable **Hide Quick Access preview after paste** to dismiss only the preview for the image still on the clipboard. This works with Ctrl+V and with clicking Paste in a right-click menu, even if the target app rejects the paste. Toolbar buttons, Office’s paste option icons and menu items chosen with the keyboard leave previews open, as do apps that do not name their menu items to Windows accessibility tools.
- **Sharing a keyboard through [Deskflow](https://github.com/deskflow/deskflow)?** Turn on **Leave the shortcut to the other computer while Deskflow controls it** in Settings, so the same keys can take a screenshot there. This needs Deskflow's background service on this PC.
- Single-instance system tray app with **Recent Captures** history and a **Start with Windows** toggle.

---

## Windows shortcuts & gestures

| Context | Action | Shortcut / Gesture |
|---|---|---|
| **Global** | Start region capture | `Win + Shift + S` *(customizable)* or left-click tray icon |
| **Global** | Select a recording area / stop and save | `Win + Shift + 5` |
| **Editor** | Undo a mark / save a copy | `Ctrl + Z` / `Ctrl + S` |
| **Cutout** | Zoom in or out / pan / fit | `Mouse wheel` or `Ctrl + =` and `Ctrl + -` / `Alt + Drag` / `Ctrl + 0` |
| **Video editor** | Play or pause | `Space` |
| **Screenshot or video** | Switch between region and window selection | Tap `Space`, then click a highlighted window or drag a region |
| **Region Capture** | Reposition selection while dragging | Hold `Space` and move the mouse |
| **Region Capture** | Lock 1:1 square aspect ratio | Hold `Shift` |
| **Region Capture** | Precision cursor nudge (1px / 10px) | `Arrow keys` / `Shift + Arrow keys` |
| **Region Capture** | Copy `#RRGGBB` hex color under cursor | `C` |
| **Region Capture** | Cancel capture | `Esc` or `Right-click` |
| **Quick Access Card** | Enlarge or shrink one preview in place | `Mouse wheel` |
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

The first build downloads the [Silueta model](../Assets/silueta.LICENSE) (44 MB) from the rembg GitHub release into `obj/silueta.onnx`. The build verifies its SHA-256 checksum and embeds it in the app. No model download is needed at runtime.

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

Run `dotnet run --project Tests/Logic/Logic.csproj` on any .NET 8 host for shortcut, paste menu, selection, hit testing, padding, trim and Deskflow checks. On Windows, `dotnet run --project Tests/CaptureTests.csproj` also checks screenshot pixels and handing over to an update, clicks a preview card (windows appear briefly) and runs the export checks. Use `dotnet run --project Tests/CaptureTests.csproj -- --editor` to check image and video exports. It reopens a transparent screenshot and checks a moving subject, trim and stationary marks in MP4 and transparent MOV copies.

### Publish a self-contained single-file executable
```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\publish\win-x64
```

> **Note on Windows 11's built-in `Win + Shift + S`:** While CleanSnap is running, its low-level hook intercepts `Win + Shift + S` before Windows' built-in `ScreenClippingHost.exe` sees it. Enable **Start CleanSnap automatically when signing in to Windows** in Settings to keep it active across restarts.
