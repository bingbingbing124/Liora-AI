using System;
using System.IO;
using DesktopPet.Core.Ai;
using Godot;

namespace DesktopPet.Companion;

internal static class OfferingReader
{
    // Worker owns its private Image objects. Only the re-encoded preview crosses into the scene.
    public static Offering Load(string path)
    {
        byte[] data = Offering.Read(path, out string type);
        try
        {
            if (type == ".txt") return Offering.Text(Offering.Decode(data));
            bool png = type == ".png";
            var (w, h) = Offering.Inspect(data, png);
            using var image = new Image();
            if ((png ? image.LoadPngFromBuffer(data) : image.LoadJpgFromBuffer(data)) != Error.Ok ||
                image.GetWidth() != w || image.GetHeight() != h) throw new InvalidDataException();
            double scale = Math.Min(1, (double)Offering.LongEdge / Math.Max(w, h));
            int width = Math.Max(1, (int)Math.Round(w * scale)), height = Math.Max(1, (int)Math.Round(h * scale));
            // Composite before resizing so hidden RGB in transparent pixels cannot leak.
            image.Convert(Image.Format.Rgba8);
            using var flat = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
            flat.Fill(Colors.White);
            flat.BlendRect(image, new Rect2I(0, 0, w, h), Vector2I.Zero);
            flat.Resize(width, height, Image.Interpolation.Bilinear);
            flat.Convert(Image.Format.Rgb8);
            var bytes = flat.SaveJpgToBuffer(.88f);
            if (bytes.Length is 0 or > Offering.PictureLimit) throw new InvalidDataException();
            return new(Offering.Caption, bytes);
        }
        finally { Array.Clear(data); }
    }
}
