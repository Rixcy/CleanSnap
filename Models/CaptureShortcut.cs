namespace CleanSnap.Models;

public readonly record struct CaptureShortcut(int Key, bool Win, bool Ctrl, bool Alt, bool Shift)
{
    public static readonly CaptureShortcut Record = new(0x35, true, false, false, true);
    public const string RecordLabel = "Win + Shift + 5";

    public string? ScreenshotError => this == Record
        ? $"{RecordLabel} is reserved for recording."
        : !Win && !Ctrl && !Alt && !Shift && Key is not (0x2C or >= 0x70 and <= 0x87)
            ? "Include a modifier or use a function key or PrtSc."
            : null;
}

internal sealed class CaptureKeys
{
    private readonly HashSet<int> _held = new();
    public CaptureShortcut Screenshot { get; set; }

    public bool ConsumeHeld(int key, bool released) => released ? _held.Remove(key) : _held.Contains(key);

    public bool TryPress(CaptureShortcut keys)
    {
        if (keys != CaptureShortcut.Record && keys != Screenshot) return false;
        return _held.Add(keys.Key);
    }
}
