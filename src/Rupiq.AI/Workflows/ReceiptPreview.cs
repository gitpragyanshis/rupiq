using PDFtoImage;
using SkiaSharp;

namespace Rupiq.AI.Workflows;

public static class ReceiptPreview
{
    public static (string Type, byte[] Jpeg) Create(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith("%PDF-"u8))
        {
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
            {
                return RenderPdf(bytes);
            }

            throw new PlatformNotSupportedException();
        }

        using var stream = new MemoryStream(bytes);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException();
        var type = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Png => "image/png",
            _ => throw new InvalidDataException()
        };
        var info = codec.Info;
        if ((long)info.Width * info.Height > 50_000_000)
        {
            throw new InvalidDataException();
        }

        using var image = SKBitmap.Decode(codec) ?? throw new InvalidDataException();
        var ratio = Math.Min(1d, 1440d / Math.Max(info.Width, info.Height));
        using var small = image.Resize(new SKImageInfo(Math.Max(1, (int)(info.Width * ratio)),
            Math.Max(1, (int)(info.Height * ratio))), SKSamplingOptions.Default)
            ?? throw new InvalidDataException();
        return (type, Encode(small));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static (string Type, byte[] Jpeg) RenderPdf(byte[] bytes)
    {
        if (Conversion.GetPageCount(bytes) is < 1 or > 5)
        {
            throw new InvalidDataException("Choose a PDF with 1–5 pages.");
        }

        var size = Conversion.GetPageSize(bytes, 0);
        var scale = 1440d / Math.Max(size.Width, size.Height);
        int width = (int)(size.Width * scale), height = (int)(size.Height * scale);
        if (width is < 1 or > 1440 || height is < 1 or > 1440)
        {
            throw new InvalidDataException();
        }

        using var page = Conversion.ToImage(bytes, options: new RenderOptions(Width: width, Height: height));
        return ("application/pdf", Encode(page));
    }

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 88);
        return encoded.ToArray();
    }
}
