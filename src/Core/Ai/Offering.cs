using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace DesktopPet.Core.Ai;

public sealed record Offering(string Message, byte[]? Jpeg = null) : IDisposable
{
    public const int TextLimit = 8192, PictureLimit = 5 * 1024 * 1024, LongEdge = 1536;
    public const string Caption = "请看这张由我主动分享的图片，简单说说感受。看不到就直说。";
    static readonly UTF8Encoding Utf8 = new(false, true);
    public static Offering Text(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > TextLimit || Utf8.GetByteCount(text) > TextLimit)
            throw new InvalidDataException();
        foreach (char c in text)
            if (char.IsControl(c) && c is not ('\t' or '\n' or '\r')) throw new InvalidDataException();
        return new(text);
    }
    public static string Decode(byte[] bytes) => bytes.Length > TextLimit ? throw new InvalidDataException() :
        Text(Utf8.GetString(bytes).TrimStart('\uFEFF')).Message;

    public static byte[] Read(string path, out string type)
    {
        type = Path.GetExtension(path).ToLowerInvariant();
        if (type is not (".txt" or ".jpg" or ".jpeg" or ".png") || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\") || path.StartsWith("//") || path.AsSpan(2).Contains(':') ||
            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new InvalidDataException();
        using var stream = File.OpenRead(path);
        if (stream.Length < 1 || stream.Length > (type == ".txt" ? TextLimit : PictureLimit))
            throw new InvalidDataException();
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    // Only an 8-bit still image. Reject compressed ancillary metadata before the native decoder.
    public static (int Width, int Height) Inspect(ReadOnlySpan<byte> data, bool png)
    {
        if (data.Length is < 12 or > PictureLimit) throw new InvalidDataException();
        if (png)
        {
            if (!data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) throw new InvalidDataException();
            int w = 0, h = 0;
            bool pixels = false;
            for (int i = 8; i <= data.Length - 12;)
            {
                int n = BinaryPrimitives.ReadInt32BigEndian(data[i..]);
                if (n < 0 || n > data.Length - i - 12) throw new InvalidDataException();
                var kind = data.Slice(i + 4, 4);
                if (i == 8)
                {
                    if (!kind.SequenceEqual("IHDR"u8) || n != 13 || data[i + 16] != 8 ||
                        data[i + 17] is not (0 or 2 or 3 or 4 or 6) || data[i + 20] != 0) throw new InvalidDataException();
                    (w, h) = Check(BinaryPrimitives.ReadInt32BigEndian(data[(i + 8)..]),
                        BinaryPrimitives.ReadInt32BigEndian(data[(i + 12)..]));
                }
                else if (kind.SequenceEqual("IDAT"u8)) pixels = true;
                else if (kind.SequenceEqual("IEND"u8) && pixels && n == 0 && i + 12 == data.Length) return (w, h);
                else if (kind.SequenceEqual("IHDR"u8) || kind.SequenceEqual("acTL"u8) || kind.SequenceEqual("iCCP"u8) ||
                    kind.SequenceEqual("zTXt"u8) || kind.SequenceEqual("iTXt"u8)) throw new InvalidDataException();
                i += n + 12;
            }
        }
        else if (data[0] == 255 && data[1] == 216 && data[^2] == 255 && data[^1] == 217)
        {
            // Limit to one baseline frame and one scan. Ignore SOF-like bytes in EXIF thumbnails.
            (int Width, int Height) size = default;
            int pos = 2;
            while (pos < data.Length - 3)
            {
                if (data[pos++] != 255) break;
                while (pos < data.Length && data[pos] == 255) pos++;
                if (pos > data.Length - 3) break;
                byte marker = data[pos++];
                int n = BinaryPrimitives.ReadUInt16BigEndian(data[pos..]);
                if (n < 2 || n > data.Length - pos) break;
                if (marker == 0xc0 && size == default && n >= 11 && data[pos + 2] == 8 &&
                    data[pos + 7] is 1 or 3 && n == 8 + 3 * data[pos + 7])
                    size = Check(BinaryPrimitives.ReadUInt16BigEndian(data[(pos + 5)..]),
                        BinaryPrimitives.ReadUInt16BigEndian(data[(pos + 3)..]));
                else if (marker == 0xda && size != default && n >= 8)
                {
                    for (int i = pos + n; i < data.Length - 2; i++)
                        if (data[i] == 255 && data[i + 1] is not (0 or 255 or >= 0xd0 and <= 0xd7))
                            throw new InvalidDataException();
                    return size;
                }
                else if (marker is not (0xc4 or 0xdb or 0xdd or 0xfe or >= 0xe0 and <= 0xef)) break;
                pos += n;
            }
        }
        throw new InvalidDataException();
    }
    static (int, int) Check(int w, int h) => w is > 0 and <= 8192 && h is > 0 and <= 8192 &&
        (long)w * h * 4 <= 32 * 1024 * 1024 ? (w, h) : throw new InvalidDataException();

    public AiSettings Isolate(AiSettings s) => s with { Titles = false, Vision = false, ShareState = false,
        Context = false, OfferingOnly = true };
    public void Dispose() { if (Jpeg != null) Array.Clear(Jpeg); }
    public override string ToString() => nameof(Offering);
}

public sealed class PictureUnavailableException : Exception { }
