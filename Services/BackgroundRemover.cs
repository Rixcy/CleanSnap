using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CleanSnap.Models;
using Microsoft.ML.OnnxRuntime;

namespace CleanSnap.Services;

// Reuse a single session for preview and export. No model stays in the tray after editing.
internal sealed class BackgroundRemover : IDisposable
{
    private const int Side = 320;
    private const int Plane = Side * Side;
    private readonly InferenceSession _session;
    private readonly byte[] _sample = new byte[Plane * 4];
    private readonly float[] _input = new float[Plane * 3];
    private readonly byte[] _mask = new byte[Plane];

    public BackgroundRemover()
    {
        // Opt out before the native runtime initializes, including its startup event.
        Environment.SetEnvironmentVariable("ORT_DISABLE_TELEMETRY", "1");
        using var stream = typeof(BackgroundRemover).Assembly.GetManifestResourceStream("silueta.onnx")!;
        var model = new byte[stream.Length];
        stream.ReadExactly(model);
        try
        {
            OrtEnv.Instance().DisableTelemetryEvents();
            using var options = new SessionOptions
            {
                IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount),
                EnableCpuMemArena = false // Release temporary tensors while the editor is idle.
            };
            _session = new InferenceSession(model, options);
        }
        catch (Exception error) when (error.GetBaseException() is DllNotFoundException)
        {
            throw new InvalidOperationException("Install the Microsoft Visual C++ x64 Redistributable to remove backgrounds.", error);
        }
    }

    public Cutout Remove(BitmapSource source)
    {
        int width = source.PixelWidth, height = source.PixelHeight;
        if (source.Format != PixelFormats.Pbgra32)
            source = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);

        // Silueta (quantized U²-Net) takes three normalized RGB planes and returns a foreground mask.
        var small = new TransformedBitmap(source, new ScaleTransform((double)Side / width, (double)Side / height));
        small.CopyPixels(_sample, Side * 4, 0);
        int peak = 1;
        for (int i = 0; i < _sample.Length; i += 4)
            peak = Math.Max(peak, Math.Max(_sample[i], Math.Max(_sample[i + 1], _sample[i + 2])));
        for (int i = 0; i < Plane; i++)
        {
            _input[i] = (_sample[4 * i + 2] / (float)peak - 0.485f) / 0.229f;
            _input[i + Plane] = (_sample[4 * i + 1] / (float)peak - 0.456f) / 0.224f;
            _input[i + 2 * Plane] = (_sample[4 * i] / (float)peak - 0.406f) / 0.225f;
        }
        using var input = OrtValue.CreateTensorValueFromMemory(_input, [1, 3, Side, Side]);
        using var options = new RunOptions();
        using var results = _session.Run(options, _session.InputNames, [input], [_session.OutputNames[0]]);
        var probabilities = results[0].GetTensorDataAsSpan<float>();
        // Keep soft edges, but don't stretch near-zero noise into a subject in empty frames.
        for (int i = 0; i < Plane; i++)
            _mask[i] = (byte)Math.Clamp((probabilities[i] - 0.1f) * (255 / 0.8f), 0, 255);

        var mask = BitmapSource.Create(Side, Side, 96, 96, PixelFormats.Gray8, null, _mask, Side);
        var scaled = new TransformedBitmap(mask, new ScaleTransform((double)width / Side, (double)height / Side));
        var alpha = new byte[checked(width * height)];
        scaled.CopyPixels(alpha, width, 0);
        var pixels = new byte[checked(alpha.Length * 4)];
        source.CopyPixels(pixels, width * 4, 0);
        var automatic = new byte[pixels.Length];
        bool hasSubject = false;
        for (int i = 0; i < alpha.Length; i++)
        {
            int p = 4 * i;
            int opacity = alpha[i];
            hasSubject |= opacity > 127 && pixels[p + 3] != 0;
            for (int c = p; c < p + 4; c++)
                automatic[c] = (byte)((pixels[c] * opacity + 127) / 255);
        }
        return new Cutout(width, pixels, automatic, hasSubject);
    }

    public void Dispose() => _session.Dispose();
}
