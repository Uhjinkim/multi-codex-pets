using SkiaSharp;

namespace MultiCodexPets.Core;

public static class PetImages
{
    /// <summary>Decodes the sheet once into premultiplied BGRA pixels.</summary>
    public static SKBitmap? Sheet(PetPackage pet)
    {
        try
        {
            using var data = SKData.CreateCopy(pet.SheetData ?? File.ReadAllBytes(pet.SheetPath));
            using var codec = SKCodec.Create(data);
            if (codec is null || PetAtlas.Version((codec.Info.Width, codec.Info.Height)) != pet.Version) return null;
            var bitmap = new SKBitmap(new SKImageInfo(
                codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
            if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success) return bitmap;
            bitmap.Dispose();
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Copies one cell as tightly packed premultiplied BGRA rows.</summary>
    public static byte[] Cell(SKBitmap sheet, AnimationFrame frame, bool mirrored = false)
    {
        const int stride = PetAtlas.CellWidth * 4;
        var pixels = sheet.GetPixelSpan();
        var cell = new byte[stride * PetAtlas.CellHeight];
        for (var y = 0; y < PetAtlas.CellHeight; y++)
        {
            var row = cell.AsSpan(y * stride, stride);
            pixels.Slice((frame.Row * PetAtlas.CellHeight + y) * sheet.RowBytes + frame.Column * stride, stride).CopyTo(row);
            if (mirrored) System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(row).Reverse();
        }
        return cell;
    }
}
