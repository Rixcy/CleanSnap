#nullable enable
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CleanSnap.Models;
using CleanSnap.Services;
using CleanSnap.Windows;

/// <summary>Clicks a real Quick Access card without moving the pointer. Windows appear briefly on screen.</summary>
static class PreviewClickTests
{
    /// <param name="shotFolder">Optional folder for pictures of the card and the zoomed window.</param>
    public static void Run(string? shotFolder)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { VerifyClicks(shotFolder); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new Exception("Preview click check failed: " + failure.Message, failure);
        Console.WriteLine("A click zooms the preview, keeps its card visible, and a double-click pins it.");
    }

    private static void VerifyClicks(string? shotFolder)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var manager = new OverlayManager();
        var settings = new AppSettings();

        // A settled card: one click opens a zoomed window and leaves the card where it was
        manager.ShowCapture(CreateCapture(240, 150), settings, null);
        Wait(500);
        var card = Open<QuickAccessOverlayWindow>().Single();
        double left = card.Left, top = card.Top;
        Click(card);
        Wait(500);
        Expect(card.Opacity == 1, $"The clicked card has opacity {card.Opacity}.");
        Expect(Math.Abs(card.Left - left) < 1 && Math.Abs(card.Top - top) < 1, "The clicked card moved.");
        var zoomed = Open<PinnedWindow>().Single();
        Expect(zoomed.PinnedImage.ActualWidth > card.PreviewImage.ActualWidth * 1.5,
            $"The zoomed image is {zoomed.PinnedImage.ActualWidth} wide; the thumbnail is {card.PreviewImage.ActualWidth}.");
        SaveShot(card, shotFolder, "card-after-click.png");
        SaveShot(zoomed, shotFolder, "zoomed.png");

        // Another click reuses that window
        Click(card);
        Wait(400);
        Expect(Open<PinnedWindow>().Single() == zoomed, "A second click opened another window.");
        zoomed.Close();

        // A double-click pins: the card goes and exactly one window stays
        Click(card);
        Click(card);
        Wait(400);
        Expect(!Open<QuickAccessOverlayWindow>().Any(), "Double-click left the card open.");
        Expect(Open<PinnedWindow>().Count() == 1, "Double-click did not leave one pinned window.");
        manager.CloseAllPins();

        // A click during the entrance animation must not strand or hide the card
        manager.ShowCapture(CreateCapture(1600, 900), settings, null);
        Wait(60);
        card = Open<QuickAccessOverlayWindow>().Single();
        Click(card);
        Wait(500);
        Expect(card.Opacity == 1 && Math.Abs(card.Left - left) < 1, "A click during the entrance hid or moved the card.");
        double bottomGap = SystemParameters.WorkArea.Bottom - card.Top - card.ActualHeight;
        Expect(Math.Abs(bottomGap - 12) < 1.5, $"The card stopped {bottomGap} from the edge.");
        Expect(Open<PinnedWindow>().Single().Width < SystemParameters.WorkArea.Width, "A large capture opened off screen.");

        manager.CloseAllPins();
        manager.DismissAllOverlays();
    }

    private static IEnumerable<T> Open<T>() where T : Window => Application.Current.Windows.OfType<T>();

    private static void Click(QuickAccessOverlayWindow card)
    {
        foreach (var routedEvent in new[] { UIElement.MouseLeftButtonDownEvent, UIElement.MouseLeftButtonUpEvent })
        {
            if (!card.IsLoaded) return;
            card.PreviewSurface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = routedEvent
            });
        }
    }

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    /// <summary>A made-up picture, so no real screen content reaches the test or its pictures.</summary>
    private static CaptureResult CreateCapture(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Colors.SteelBlue, Colors.MediumPurple, 30), null, new Rect(0, 0, width, height));
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(width * 0.15, height * 0.2, width * 0.7, height * 0.6), 8, 8);
            dc.DrawRectangle(Brushes.SlateGray, null, new Rect(width * 0.22, height * 0.32, width * 0.4, height * 0.06));
            dc.DrawRectangle(Brushes.LightSlateGray, null, new Rect(width * 0.22, height * 0.46, width * 0.55, height * 0.05));
            dc.DrawRectangle(Brushes.LightSlateGray, null, new Rect(width * 0.22, height * 0.57, width * 0.5, height * 0.05));
        }
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return new CaptureResult { Image = image, PixelWidth = width, PixelHeight = height };
    }

    private static void SaveShot(Window window, string? folder, string name)
    {
        if (folder is null) return;
        Directory.CreateDirectory(folder);
        var dpi = VisualTreeHelper.GetDpi(window);
        var image = new RenderTargetBitmap((int)(window.ActualWidth * dpi.DpiScaleX), (int)(window.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render((Visual)window.Content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(folder, name));
        encoder.Save(stream);
    }
}
