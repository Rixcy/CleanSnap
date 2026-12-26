using System.Diagnostics;
using System.IO;

namespace CleanSnap.Services;

/// <summary>Reads Deskflow's log to tell whether this keyboard is controlling another computer.</summary>
internal static class Deskflow
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Deskflow", "deskflow-daemon.log");

    public static bool IsControllingAnotherComputer()
    {
        try
        {
            using var log = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // If Deskflow stopped while it was away, the keyboard is back here but the log doesn't say so.
            return HasLeft(log) && Process.GetProcessesByName("deskflow-core").Length > 0;
        }
        catch
        {
            return false; // No Deskflow, or no readable log
        }
    }

    /// <summary>Whether the last switch in the log left this computer.</summary>
    internal static bool HasLeft(Stream log)
    {
        // The log grows without limit and this runs during a key press, so read back from its end.
        long length = log.Length;
        for (long size = 64 * 1024; ; size *= 4)
        {
            long start = Math.Max(0, length - size);
            var text = new byte[length - start];
            log.Position = start;
            log.ReadExactly(text);

            int left = text.AsSpan().LastIndexOf("leaving computer"u8);
            int entered = text.AsSpan().LastIndexOf("entering computer"u8);
            if (left != entered) return left > entered;
            if (start == 0) return false;
        }
    }
}
