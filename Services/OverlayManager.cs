using System.Windows;
using CleanSnap.Models;
using CleanSnap.Windows;

namespace CleanSnap.Services;

/// <summary>
/// Manages bottom-left Quick Access overlays (stacking them neatly above the taskbar),
/// recent captures history, and active floating pinned windows.
/// </summary>
public sealed class OverlayManager
{
    private const int MaxStackedOverlays = 4;
    private const double CornerMarginX = 12;
    private const double CornerMarginY = 12;
    private const double StackGap = 6;

    private readonly List<QuickAccessOverlayWindow> _overlays = new();
    private readonly List<PinnedWindow> _pinnedWindows = new();
    private readonly List<CaptureResult> _recentCaptures = new();
    private AppSettings? _lastSettings;

    public IReadOnlyList<CaptureResult> RecentCaptures => _recentCaptures;
    public int ActivePinnedCount => _pinnedWindows.Count;

    /// <summary>Adds the capture's preview card and returns it, or null when previews are turned off.</summary>
    public QuickAccessOverlayWindow? ShowCapture(CaptureResult capture, AppSettings settings)
    {
        _lastSettings = settings;
        _recentCaptures.Insert(0, capture);
        if (_recentCaptures.Count > 10)
            _recentCaptures.RemoveAt(_recentCaptures.Count - 1);

        if (!settings.ShowQuickAccessOverlay)
            return null;

        // Keep the corner stack tidy (oldest dismisses when exceeding MaxStackedOverlays)
        while (_overlays.Count >= MaxStackedOverlays)
        {
            var oldest = _overlays[^1];
            _overlays.RemoveAt(_overlays.Count - 1);
            oldest.Close();
        }

        var overlay = new QuickAccessOverlayWindow(capture, settings);
        overlay.ZoomRequested += ov => ZoomFromCard(ov, settings);
        overlay.PreviewResized += () => ReflowOverlays(_lastSettings, animate: false);
        overlay.PinRequested += (ov, dropPos) => PinFromCard(ov, settings, dropPos);
        overlay.Dismissed += ov =>
        {
            if (_overlays.Remove(ov))
                ReflowOverlays(settings, animate: true);
        };

        _overlays.Insert(0, overlay); // newest sits right at the anchor corner
        overlay.Show();
        overlay.UpdateLayout();

        ReflowOverlays(settings, animate: true, newlyAdded: overlay);
        return overlay;
    }

    public void ReflowForSettings(AppSettings settings)
    {
        _lastSettings = settings;
        ReflowOverlays(settings, animate: true);
    }

    public void PinCapture(CaptureResult capture, AppSettings settings) =>
        ShowPinned(new PinnedWindow(capture, settings));

    private PinnedWindow? FindPinned(CaptureResult capture) =>
        _pinnedWindows.FirstOrDefault(pin => ReferenceEquals(pin.Capture, capture));

    /// <summary>Opens the screenshot large, growing out of its card. The card stays docked.</summary>
    private void ZoomFromCard(QuickAccessOverlayWindow card, AppSettings settings)
    {
        if (FindPinned(card.Capture) is { } open)
            open.Activate();
        else
            ShowPinned(new PinnedWindow(card.Capture, settings, growFrom: card.ThumbnailBounds, enlarge: true));
    }

    /// <summary>Pins the card's screenshot. A double-click has already zoomed it, so that window becomes the pin.</summary>
    private void PinFromCard(QuickAccessOverlayWindow card, AppSettings settings, System.Windows.Point? dropLocation)
    {
        var open = FindPinned(card.Capture);
        if (dropLocation is null && open is not null)
        {
            open.Activate();
            return;
        }

        open?.Close();
        ShowPinned(dropLocation is null
            ? new PinnedWindow(card.Capture, settings, growFrom: card.ThumbnailBounds)
            : new PinnedWindow(card.Capture, settings, dropLocation));
    }

    private void ShowPinned(PinnedWindow pinned)
    {
        pinned.Closed += (_, _) => _pinnedWindows.Remove(pinned);
        _pinnedWindows.Add(pinned);
        pinned.Show();
        pinned.Activate();
    }

    public void DismissPreviewForImage(System.Windows.Media.Imaging.BitmapSource image)
    {
        _overlays.FirstOrDefault(overlay => ReferenceEquals(overlay.Capture.Image, image))?.CloseAndNotify();
    }

    public void DismissAllOverlays()
    {
        foreach (var ov in _overlays.ToList())
            ov.Close();
        _overlays.Clear();
    }

    public void CloseAllPins()
    {
        foreach (var pin in _pinnedWindows.ToList())
            pin.Close();
        _pinnedWindows.Clear();
    }

    private void ReflowOverlays(AppSettings? settings, bool animate, QuickAccessOverlayWindow? newlyAdded = null)
    {
        var activeSettings = settings ?? _lastSettings;
        bool isRight = activeSettings?.IsRightCorner ?? false;
        bool isTop = activeSettings?.IsTopCorner ?? false;

        var workArea = SystemParameters.WorkArea;
        double x = CornerMarginX, y = CornerMarginY, columnWidth = 0;

        for (int i = 0; i < _overlays.Count; i++)
        {
            var ov = _overlays[i];
            double w = ov.ActualWidth > 0 ? ov.ActualWidth : ov.Width;
            double h = ov.ActualHeight > 0 ? ov.ActualHeight : 230;

            // Start another column rather than covering older previews as a card grows.
            if (y + h > workArea.Height - CornerMarginY && columnWidth > 0)
            {
                x += columnWidth + StackGap;
                y = CornerMarginY;
                columnWidth = 0;
            }
            double inset = Math.Min(x, workArea.Width - w - CornerMarginX);
            double targetLeft = isRight ? workArea.Right - w - inset : workArea.Left + inset;
            double targetTop = isTop ? workArea.Top + y : workArea.Bottom - y - h;

            if (ReferenceEquals(ov, newlyAdded))
            {
                ov.PlayEntranceAnimation(targetLeft, targetTop, fromTop: isTop);
            }
            else
            {
                ov.SetDockedPosition(targetLeft, targetTop, animate);
            }

            columnWidth = Math.Max(columnWidth, w);
            y += h + StackGap;
        }
    }
}
