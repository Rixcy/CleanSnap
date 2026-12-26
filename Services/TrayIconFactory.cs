using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CleanSnap.Services;

public static class TrayIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    /// <summary>
    /// Loads the embedded CleanSnap multi-resolution app icon for the system tray,
    /// falling back to a dynamically drawn icon if the resource cannot be loaded.
    /// </summary>
    public static Icon CreateTrayIcon()
    {
        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/CleanSnap.ico", UriKind.Absolute));
            if (streamInfo?.Stream is not null)
            {
                using var s = streamInfo.Stream;
                return new Icon(s, new Size(32, 32));
            }
        }
        catch { }

        return CreateFallbackIcon();
    }

    private static Icon CreateFallbackIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Dark rounded backdrop
        using var bgPath = CreateRoundedRect(new Rectangle(2, 2, 28, 28), 7);
        using var bgBrush = new SolidBrush(Color.FromArgb(255, 17, 24, 39));
        using var borderPen = new Pen(Color.FromArgb(220, 56, 189, 248), 1.8f);
        g.FillPath(bgBrush, bgPath);
        g.DrawPath(borderPen, bgPath);

        // Clean viewfinder corner brackets
        using var bracketPen = new Pen(Color.White, 2.2f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        // Top-left
        g.DrawLine(bracketPen, 8, 12, 8, 8);
        g.DrawLine(bracketPen, 8, 8, 12, 8);
        // Top-right
        g.DrawLine(bracketPen, 20, 8, 24, 8);
        g.DrawLine(bracketPen, 24, 8, 24, 12);
        // Bottom-left
        g.DrawLine(bracketPen, 8, 20, 8, 24);
        g.DrawLine(bracketPen, 8, 24, 12, 24);
        // Bottom-right
        g.DrawLine(bracketPen, 20, 24, 24, 24);
        g.DrawLine(bracketPen, 24, 24, 24, 20);

        // Cyan accent center dot
        using var dotBrush = new SolidBrush(Color.FromArgb(255, 56, 189, 248));
        g.FillEllipse(dotBrush, 13, 13, 6, 6);

        return CopyIcon(bmp);
    }

    public static Icon CreateRecordingIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bmp);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.FillEllipse(Brushes.White, 1, 1, 30, 30);
        graphics.FillEllipse(Brushes.Crimson, 3, 3, 26, 26);
        graphics.FillRectangle(Brushes.White, 10, 10, 12, 12);
        return CopyIcon(bmp);
    }

    private static Icon CopyIcon(Bitmap bmp)
    {
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
