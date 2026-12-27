using System.Buffers.Binary;
using System.IO;
using CleanSnap.Models;

namespace CleanSnap.Services;

// QuickTime's PNG video track preserves RGBA without a separate encoder installation.
// Write one contiguous chunk of independently decodable frames, then its sample table.
internal sealed class PngMovie
{
    private readonly Stream _file;
    private readonly long _dataStart;
    private readonly List<int> _sizes = [];

    public PngMovie(Stream file)
    {
        _file = file;
        Atom("ftyp", () => _file.Write("qt  \0\0\0\0qt  "u8));
        // A lossless recording can exceed 4 GiB. Reserve the extended mdat size.
        Int(1);
        _file.Write("mdat"u8);
        _file.Write(new byte[8]);
        _dataStart = file.Position;
    }

    public void AddFrame(byte[] png)
    {
        _file.Write(png);
        _sizes.Add(png.Length);
    }

    public void Finish(int width, int height)
    {
        long end = _file.Position;
        _file.Position = _dataStart - 8;
        Span<byte> size = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(size, end - _dataStart + 16);
        _file.Write(size);
        _file.Position = end;

        const int rate = RecordingLayout.FramesPerSecond;
        int count = _sizes.Count;
        Atom("moov", () =>
        {
            Atom("mvhd", () =>
            {
                // Time scale, duration, normal playback rate, full volume, next track ID 2.
                Int(0, 0, 0, rate, count, 1 << 16, 1 << 24, 0, 0);
                IdentityMatrix();
                Int(0, 0, 0, 0, 0, 0, 2);
            });
            Atom("trak", () =>
            {
                Atom("tkhd", () =>
                {
                    // Enabled video track 1. Dimensions in the track header are 16.16 fixed point.
                    Int(3, 0, 0, 1, 0, count, 0, 0, 0, 0);
                    IdentityMatrix();
                    Int(width << 16, height << 16);
                });
                Atom("mdia", Media);
            });
        });

        void Media()
        {
            Atom("mdhd", () => Int(0, 0, 0, rate, count, 0));
            Atom("hdlr", () => Handler("mhlrvide"u8));
            Atom("minf", () =>
            {
                Atom("vmhd", () => Int(1, 0, 0));
                Atom("hdlr", () => Handler("dhlrurl "u8));
                Atom("dinf", () => Atom("dref", () =>
                {
                    Int(0, 1);
                    Atom("url ", () => Int(1)); // Data in this file.
                }));
                Atom("stbl", SampleTable);
            });
        }

        void SampleTable()
        {
            Atom("stsd", () =>
            {
                Int(0, 1);
                Atom("png ", () =>
                {
                    Int(0, 1, 0, 0, 0, 0, width << 16 | height, 72 << 16, 72 << 16, 0);
                    _file.Write("\0\u0001\u0003PNG"u8); // One frame, Pascal string compressor name.
                    _file.Write(new byte[28]);
                    Int(32 << 16 | 0xffff); // 32-bit pixels, no color table.
                });
            });
            Atom("stts", () => Int(0, 1, count, 1)); // One tick per frame.
            Atom("stsc", () => Int(0, 1, 1, count, 1)); // All frames share one chunk.
            Atom("stsz", () =>
            {
                Int(0, 0, count);
                foreach (int length in _sizes) Int(length);
            });
            Atom("stco", () => Int(0, 1, checked((int)_dataStart)));
        }
    }

    private void IdentityMatrix() => Int(1 << 16, 0, 0, 0, 1 << 16, 0, 0, 0, 1 << 30);

    private void Handler(ReadOnlySpan<byte> type)
    {
        Int(0);
        _file.Write(type);
        Int(0, 0, 0);
        _file.WriteByte(0);
    }

    private void Atom(string type, Action write)
    {
        long start = _file.Position;
        Int(0);
        _file.Write(System.Text.Encoding.ASCII.GetBytes(type));
        write();
        long end = _file.Position;
        _file.Position = start;
        Int(checked((int)(end - start)));
        _file.Position = end;
    }

    private void Int(params int[] values)
    {
        Span<byte> bytes = stackalloc byte[4];
        foreach (int value in values)
        {
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            _file.Write(bytes);
        }
    }
}
