#nullable enable
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CleanSnap.Models;
using CleanSnap.Services;

/// <summary>Checks the work that runs beside the UI thread. Leaves the clipboard alone.</summary>
static class BackgroundWorkTests
{
    public static void Run()
    {
        VerifyQuitFinishesQueuedWork();
        VerifySaves();
        VerifyKeysPassWhileUiIsBusy();
        Console.WriteLine("Saves finish in order in the background, and a busy UI does not hold up the keyboard.");
    }

    private static void VerifyQuitFinishesQueuedWork()
    {
        var worker = new DispatcherThread("Quit");
        var work = Enumerable.Range(0, 3).Select(_ => worker.Run(() => { Thread.Sleep(20); return true; })).ToArray();
        worker.Dispose();
        Expect(work.All(w => w.IsCompletedSuccessfully), "Quitting dropped queued work.");
    }

    private static void VerifySaves()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"CleanSnap-test-{Guid.NewGuid():N}");
        var settings = new AppSettings { SaveFolder = folder, AutoSave = true };
        try
        {
            // Same second, so both want the same file name
            var time = DateTime.Now;
            var first = CreateCapture(1600, 900, time);
            var second = CreateCapture(320, 200, time);
            var saves = new[] { first, second }.Select(c => ScreenshotStorageService.SaveInBackground(c, settings)).ToArray();

            // Asking for the file while it is still being saved must not write a second one
            string firstPath = ScreenshotStorageService.EnsureFileOnDisk(first, settings);
            string secondPath = ScreenshotStorageService.EnsureFileOnDisk(second, settings);
            Expect(Task.WhenAll(saves).Result.All(saved => saved), "A save failed.");
            Expect(firstPath != secondPath && Directory.GetFiles(folder).Length == 2, "Two captures did not make two files.");
            Expect(ReadWidth(firstPath) == 1600 && ReadWidth(secondPath) == 320, "A file holds the wrong capture.");

            var drag = ScreenshotStorageService.CreateFileDragData(second, settings);
            var files = drag.GetFileDropList();
            Expect(files.Count == 1 && files[0] == secondPath, "A drag must offer just the selected screenshot file.");
            Expect(!drag.ContainsImage() && !drag.GetDataPresent("PNG"), "A drag also offered an inline image.");

            // Deleting straight after a capture must also catch the save in progress
            var discarded = CreateCapture(1600, 900, time);
            ScreenshotStorageService.SaveInBackground(discarded, settings);
            ScreenshotStorageService.DeleteInBackground(discarded).Wait();
            Expect(discarded.SavedFilePath is not null && Directory.GetFiles(folder).Length == 2, "A deleted capture came back.");

            // An unusable name is reported, not thrown
            settings.ImageFormat = "PNG";
            settings.FileNamePrefix = new string('x', 400);
            Expect(!ScreenshotStorageService.SaveInBackground(discarded, settings).Result, "A failed save was reported as saved.");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static void VerifyKeysPassWhileUiIsBusy()
    {
        // The newest hook runs first, so the observer sees a key only after CleanSnap's hook lets it go.
        using var observerThread = new DispatcherThread("Observer");
        using var hookThread = new DispatcherThread("Keyboard hook", ThreadPriority.Highest);
        using var seen = new ManualResetEventSlim();
        NativeMethods.LowLevelKeyboardProc observe = (code, message, data) =>
        {
            if (code >= 0 && Marshal.ReadInt32(data) == NativeMethods.VK_MASK_KEY) seen.Set();
            return NativeMethods.CallNextHookEx(0, code, message, data);
        };
        var observer = observerThread.Wait(() => NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, observe,
            NativeMethods.GetModuleHandle(null), 0));
        var hook = new GlobalHotkeyHook();
        try
        {
            Expect(observer != 0 && hookThread.Wait(hook.Install), "Could not install the keyboard hooks.");
            // This thread stands in for the UI: it installed the hook, and from here on it only blocks.
            var clock = Stopwatch.StartNew();
            NativeMethods.SendWinMaskKey(); // an unassigned key, so nothing on screen reacts
            Expect(seen.Wait(2000), "The key never arrived.");
            Expect(clock.ElapsedMilliseconds < 200, $"The key took {clock.ElapsedMilliseconds} ms.");
        }
        finally
        {
            hookThread.Wait(hook.Dispose);
            observerThread.Wait(() => NativeMethods.UnhookWindowsHookEx(observer));
            GC.KeepAlive(observe);
        }
    }

    private static CaptureResult CreateCapture(int width, int height, DateTime time)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = i % 4 == 3 ? (byte)255 : (byte)(i * 31 / 7);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        image.Freeze();
        return new CaptureResult { Image = image, PixelWidth = width, PixelHeight = height, CapturedAt = time };
    }

    private static int ReadWidth(string path)
    {
        using var stream = File.OpenRead(path);
        return BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].PixelWidth;
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
