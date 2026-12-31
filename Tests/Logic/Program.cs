using System.Drawing;
using System.Text;
using CleanSnap.Models;
using CleanSnap.Services;

var shot = new CaptureShortcut(0x34, false, true, false, true);
var record = new CaptureShortcut(0x35, true, false, false, true);
var keys = new CaptureKeys { Screenshot = shot };
Check(shot.ScreenshotError == null && record.ScreenshotError != null, "reserve only the recording chord");
Check(!keys.TryPress(record with { Alt = true }) && !keys.TryPress(record with { Win = false }),
    "leave other applications' shortcuts alone");
Check(keys.TryPress(record) && keys.ConsumeKey(0x35, false) && !keys.TryPress(record),
    "holding 5 must not stop a new recording");
Check(keys.TryPress(shot) && keys.ConsumeKey(0x34, true), "custom screenshot key remains independent");
Check(keys.ConsumeKey(0x35, true) && keys.TryPress(record), "release and press again to stop");

const int escape = 0x1B, space = 0x20;
var input = new List<SelectionKey>();
Check(!keys.ConsumeKey(escape, false) && !keys.ConsumeKey(space, false) && !keys.ConsumeKey(space, true),
    "leave Escape and Space alone outside selection");
keys.BeginSelection(input.Add);
Check(keys.ConsumeKey(space, false) && keys.ConsumeKey(space, false) && keys.ConsumeKey(space, true)
    && input.SequenceEqual([SelectionKey.SpaceDown, SelectionKey.SpaceUp]) && keys.EndSelection(),
    "without overlay focus, deliver Space once through the hook and keep the selection open");
input.Clear();
keys.BeginSelection(input.Add);
Check(keys.ConsumeKey(space, false) && keys.ConsumeKey(escape, false) && !keys.EndSelection()
    && input.SequenceEqual([SelectionKey.SpaceDown, SelectionKey.Escape]),
    "Escape without window focus must defeat a pending mouse-up");
input.Clear();
keys.BeginSelection(input.Add);
Check(keys.ConsumeKey(escape, false) && keys.ConsumeKey(escape, true)
    && keys.ConsumeKey(space, false) && keys.ConsumeKey(space, true) && input.Count == 0,
    "consume repeats and releases without forwarding them to the next selection");
Check(keys.EndSelection() && !keys.ConsumeKey(escape, false),
    "the next selection can finish and Escape then passes through");

Check(MenuLabel.IsPaste("Paste", "") && MenuLabel.IsPaste("&Paste", "Ctrl+V") && MenuLabel.IsPaste("Paste Ctrl+V", "")
    && MenuLabel.IsPaste("Paste Ctrl+Shift+V", "") && MenuLabel.IsPaste("Einfügen", "Strg+V"),
    "recognize Paste with its shortcut in the name, separate or missing");
Check(!MenuLabel.IsPaste("Copy", "Ctrl+C") && !MenuLabel.IsPaste("Paste as plain text Ctrl+Shift+V", "")
    && !MenuLabel.IsPaste("Paste Special...", "Ctrl+Alt+V") && !MenuLabel.IsPaste("", ""),
    "other menu items leave the preview open");

var mode = new CaptureSelectionMode();
mode.PressSpace(false);
mode.ReleaseSpace();
Check(mode.PickingWindow, "window mode persists after Space is released");
mode.PressSpace(false);
mode.ReleaseSpace();
Check(!mode.PickingWindow, "return to dragging");
mode.PressSpace(true);
mode.PointerMoved();
Check(mode.Moving, "hold and move");
mode.ReleaseSpace();
Check(!mode.PickingWindow && !mode.Moving, "continue resizing a moved region");
mode.PressSpace(true);
mode.ReleaseSpace();
Check(mode.PickingWindow && !mode.Moving, "tap while dragging to switch to window selection");

var desktop = new Rectangle(-1920, -120, 4480, 1560);
var front = new CaptureTarget(new Rectangle(-100, 0, 400, 350), 1);
var back = new CaptureTarget(new Rectangle(-2100, -200, 2400, 800), 2);
CaptureTarget? Hit(int x, int y) => CaptureTarget.WindowAt([front, back], new Point(x, y), desktop);
Check(Hit(-50, 100) == front, "frontmost overlapping window across displays");
Check(Hit(-1800, -90) == back with { Bounds = new Rectangle(-1920, -120, 2220, 720) },
    "clip a partially offscreen window without losing its handle");
Check(Hit(300, 0) == null && Hit(500, 500) == null, "right edge and empty desktop are not targets");

var layout = new RecordingLayout(new Size(65, 67));
var pixels = Enumerable.Repeat((byte)170, 65 * 67 * 4).ToArray();
var padded = layout.Pad(pixels);
Check(layout.Width == 66 && layout.Height == 68, "round odd dimensions up");
for (int y = 0; y < layout.Height; y++)
{
    for (int x = 0; x < layout.Width; x++)
    {
        byte expected = x < 65 && y < 67 ? (byte)170 : (byte)0;
        if (padded.AsSpan((y * layout.Width + x) * 4, 4).ContainsAnyExcept(expected))
            throw new Exception($"Incorrect frame padding at {x},{y}.");
    }
}
Check(new RecordingLayout(new Size(4, 5)).Pad(new byte[80]).Length == 64 * 64 * 4,
    "pad a tiny capture to encoder size");

foreach (bool recording in new[] { false, true })
{
    var source = new Size(107, 65);
    var shadow = new WindowShadow(source, recording);
    var window = new byte[source.Width * source.Height * 4];
    window.AsSpan(4).Fill(255); // One transparent corner, otherwise white.
    var image = shadow.Render(window);
    int left = (shadow.Size.Width - source.Width) / 2, top = (shadow.Size.Height - source.Height) / 2;
    byte Blue(int x, int y) => image[(y * shadow.Size.Width + x) * 4];
    int bottom = top + source.Height;
    Check(Blue(left, top) > 150 && Blue(left, top) < 255 && Blue(left + 1, top) == 255 &&
        Blue(left + source.Width - 1, bottom - 1) == 255, "blend the transparent corner and keep all window pixels");
    Check(Blue(left + 50, bottom) < Blue(left + 50, top - 1) && Blue(left + 50, top - 1) < Blue(0, 0),
        "shadow fades toward the outside and is darker underneath");
    Check(!recording || (shadow.Size.Width % 2 == 0 && shadow.Size.Height % 2 == 0 && image[^4] == image[0]),
        "fill the even recording frame to the last pixel");
}

var duration = TimeSpan.FromSeconds(9);
var range = new ClipRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6));
Check(range.IsValid(duration) && range.Length == TimeSpan.FromSeconds(4), "trim both ends");
Check(range.PlayFrom(TimeSpan.Zero) == range.Start && range.PlayFrom(range.End) == range.Start
    && range.PlayFrom(TimeSpan.FromSeconds(4)) == TimeSpan.FromSeconds(4), "play only inside the selected interval");
Check(range.SourceFrames(duration) == (48, 96) && range.FrameAt(range.End, duration) == 143
    && range.FrameAt(TimeSpan.FromSeconds(7), duration) == 168, "brush the last included frame at the trim end and seek beyond it");
var trimmed = new ClipRange(TimeSpan.FromMilliseconds(510), TimeSpan.FromMilliseconds(1030));
Check(trimmed.SourceFrames(duration) == (12, 12) && trimmed.FrameAt(trimmed.Start, duration) == 12
    && trimmed.FrameAt(trimmed.End, duration) == 23, "preview the same source frames as a fractional-frame export");
Check(!new ClipRange(-duration, range.End).IsValid(duration) && !new ClipRange(range.End, range.Start).IsValid(duration)
    && !new ClipRange(range.Start, duration + TimeSpan.FromTicks(1)).IsValid(duration), "reject out-of-bounds trims");
Check(!new ClipRange(TimeSpan.Zero, TimeSpan.FromMilliseconds(41)).IsValid(duration)
    && new ClipRange(TimeSpan.Zero, TimeSpan.FromMilliseconds(42)).IsValid(duration), "retain at least one 24 fps frame");

const string leave = "INFO: leaving computer\n", enter = "INFO: entering computer\n";
string filler = string.Concat(Enumerable.Repeat("INFO: computer updated clipboard 1\n", 10_000));
bool HasLeft(string log) => Deskflow.HasLeft(new MemoryStream(Encoding.UTF8.GetBytes(log)));
Check(HasLeft(enter + leave) && !HasLeft(leave + enter), "the last switch says which computer has the keyboard");
Check(HasLeft(enter + leave + filler) && !HasLeft(leave + enter + filler), "find a switch far back in the log");
Check(!HasLeft("") && !HasLeft(filler), "stay here when the log has no switch");
Console.WriteLine("Passed shortcut, paste menu, mode switching, window hit testing, frame padding, trim and Deskflow checks.");

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
