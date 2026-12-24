namespace CleanSnap.Services;

internal static class ColorCorrection
{
    public static void Apply(Span<byte> bgra)
    {
        if (bgra.IsEmpty) return;

        Span<int> histogram = stackalloc int[3 * 256];
        histogram.Clear();
        for (int i = 0; i < bgra.Length; i += 4)
        {
            histogram[bgra[i]]++;
            histogram[256 + bgra[i + 1]]++;
            histogram[512 + bgra[i + 2]]++;
        }

        // Ignore the outer 0.5% at each end so a few extreme pixels don't set the levels.
        int trim = (bgra.Length / 4) / 200;
        Span<byte> levels = stackalloc byte[3 * 256];
        for (int channel = 0; channel < 3; channel++)
        {
            var counts = histogram.Slice(channel * 256, 256);
            int black = 0, white = 255;
            int shadows = 0, highlights = 0;
            while (shadows + counts[black] <= trim) shadows += counts[black++];
            while (highlights + counts[white] <= trim) highlights += counts[white--];

            // Without both shadows and highlights, a flat UI or dominant color can
            // look like a cast. Leave the whole selection alone in that case.
            const int endpointRange = 64;
            if (black > endpointRange || white < 255 - endpointRange) return;

            // Limit the stretch to avoid crushing detail in intentionally muted images.
            const int maxShift = 32;
            black = Math.Min(black, maxShift);
            white = Math.Max(white, 255 - maxShift);
            for (int value = 0; value < 256; value++)
            {
                double adjusted = (value - black) * 255.0 / (white - black);
                levels[channel * 256 + value] = (byte)Math.Clamp(Math.Round(adjusted), 0, 255);
            }
        }

        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = levels[bgra[i]];
            bgra[i + 1] = levels[256 + bgra[i + 1]];
            bgra[i + 2] = levels[512 + bgra[i + 2]];
        }
    }
}
