using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace MtgDisplay.App;

/// <summary>QR codes drawn by the program itself (no internet needed), in the match's colour on white.</summary>
public static class QrCode
{
    private const int PixelsPerModule = 10;
    private static readonly Dictionary<(string, Color), ImageSource> Cache = new();

    public static ImageSource Image(string text, Color dark)
    {
        if (Cache.TryGetValue((text, dark), out var cached)) return cached;
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var modules = data.ModuleMatrix;   // includes the white margin a scanner needs
        int count = modules.Count, size = count * PixelsPerModule, stride = size * 4;
        var pixels = new byte[stride * size];
        for (int y = 0; y < size; y++)
        {
            var row = modules[y / PixelsPerModule];
            for (int x = 0; x < size; x++)
            {
                bool on = row[x / PixelsPerModule];
                int at = y * stride + x * 4;
                pixels[at] = on ? dark.B : (byte)255;
                pixels[at + 1] = on ? dark.G : (byte)255;
                pixels[at + 2] = on ? dark.R : (byte)255;
                pixels[at + 3] = 255;
            }
        }
        var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        image.Freeze();
        if (Cache.Count > 200) Cache.Clear();
        Cache[(text, dark)] = image;
        return image;
    }
}
