using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CleanSnap.Services;

static class WindowCaptureTests
{
    public static async Task RunAsync()
    {
        using var ui = new DispatcherThread("Window capture test");
        await ui.Run(VerifyAsync).Unwrap().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task VerifyAsync()
    {
        var target = TestWindow(Brushes.Lime);
        var cover = TestWindow(Brushes.Red);
        try
        {
            await ShowAsync(target);
            var hwnd = new WindowInteropHelper(target).Handle;
            var selected = WindowPicker.Snapshot().Single(w => w.Window == hwnd);
            cover.Owner = target;
            await ShowAsync(cover);

            var capture = await ScreenCaptureService.CaptureWindowAsync(selected.Window, autoCorrectColors: false, shadow: false);
            int width = capture.PixelWidth, height = capture.PixelHeight;
            if (width != selected.Bounds.Width || height != selected.Bounds.Height)
                throw new Exception($"Captured {width} x {height} instead of the full window {selected.Bounds.Size}.");
            var center = new byte[4];
            capture.Image.CopyPixels(new Int32Rect(width / 2, height / 2, 1, 1), center, 4, 0);
            if (!capture.Image.IsFrozen || center[1] < 200 || center[2] > 50 || center[3] != 255)
                throw new Exception($"Expected the green window behind the red one, got BGRA {Convert.ToHexString(center)}.");

            // Recordings open the same window on a background thread, with the cursor enabled.
            await Task.Run(async () =>
            {
                using var recording = new WindowCapture(hwnd, recording: true, shadow: true);
                var frame = await recording.ReadAsync(CancellationToken.None);
                if (recording.Size.Width <= width || recording.Size.Height <= height ||
                    frame?.Length != recording.Size.Width * recording.Size.Height * 4)
                    throw new Exception("The recording did not receive the window and its shadow.");
            });
            Console.WriteLine($"Captured the covered green window ({width} x {height}) and read a recording frame.");
        }
        finally
        {
            cover.Close();
            target.Close();
        }
    }

    private static Task ShowAsync(Window window)
    {
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.ContentRendered += (_, _) => rendered.TrySetResult();
        window.Show();
        return rendered.Task;
    }

    private static Window TestWindow(Brush color) => new()
    {
        Width = 180, Height = 120, Left = 50, Top = 50,
        Content = new System.Windows.Controls.Border { Background = color },
        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
        ShowActivated = false, ShowInTaskbar = false
    };
}
