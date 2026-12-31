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

internal enum SelectionKey { Escape, SpaceDown, SpaceUp }

internal sealed class CaptureKeys
{
    private const int Escape = 0x1B, Space = 0x20;
    private readonly HashSet<int> _held = new();
    public CaptureShortcut Screenshot { get; set; }
    private Action<SelectionKey>? _selection;
    private Action<SelectionKey>? _spaceOwner;

    public void BeginSelection(Action<SelectionKey> handle) => Interlocked.Exchange(ref _selection, handle);

    // The hook and mouse-up race for the same selection. Only one can finish it.
    public bool EndSelection() => Interlocked.Exchange(ref _selection, null) != null;

    public bool ConsumeKey(int key, bool released)
    {
        if (released)
        {
            if (!_held.Remove(key)) return false;
            // A drag can finish before Space is released. Don't send its release to a new overlay.
            if (key == Space && _spaceOwner is { } owner)
            {
                _spaceOwner = null;
                if (ReferenceEquals(owner, Volatile.Read(ref _selection))) owner(SelectionKey.SpaceUp);
            }
            return true;
        }
        if (_held.Contains(key)) return true;

        if (key == Space && Volatile.Read(ref _selection) is { } selection)
        {
            _spaceOwner = selection;
            selection(SelectionKey.SpaceDown);
        }
        else if (key == Escape && Interlocked.Exchange(ref _selection, null) is { } cancel)
        {
            cancel(SelectionKey.Escape);
        }
        else return false;
        _held.Add(key);
        return true;
    }

    public bool TryPress(CaptureShortcut keys)
    {
        if (keys != CaptureShortcut.Record && keys != Screenshot) return false;
        return _held.Add(keys.Key);
    }
}
