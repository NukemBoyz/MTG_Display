using System.Globalization;
using System.Text;
using QRCoder;

namespace MtgDisplay.Core;

/// <summary>
/// QR codes for the web-page scoreboard, drawn here as SVG so the page needs no internet and no address ever goes
/// to an outside QR service.
/// </summary>
public static class QrSvg
{
    /// <summary>The dark colour of each match's codes, the same five the app's scoreboard uses.</summary>
    private static readonly string[] Colors = { "#0E3A8A", "#8B1323", "#14683A", "#9B4800", "#4E1D73" };

    public static string ColorFor(int match) => Colors[((match % Colors.Length) + Colors.Length) % Colors.Length];

    public static byte[] For(string text, string color)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var modules = data.ModuleMatrix;
        int size = modules.Count;
        var svg = new StringBuilder(size * size / 2);
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size} {size}\" shape-rendering=\"crispEdges\">");
        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"{size}\" height=\"{size}\" fill=\"#fff\"/><path fill=\"{color}\" d=\"");
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (!modules[y][x]) continue;
                int run = 1;
                while (x + run < size && modules[y][x + run]) run++;        // one rectangle for each run of dark squares
                svg.Append(CultureInfo.InvariantCulture, $"M{x} {y}h{run}v1h-{run}z");
                x += run - 1;
            }
        svg.Append("\"/></svg>");
        return Encoding.UTF8.GetBytes(svg.ToString());
    }
}
