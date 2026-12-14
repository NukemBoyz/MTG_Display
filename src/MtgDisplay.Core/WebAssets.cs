using System.Reflection;

namespace MtgDisplay.Core;

/// <summary>The files in the repository's web folder, carried inside the program (phone counter, browser scoreboard, backdrops).</summary>
public static class WebAssets
{
    private static readonly Assembly Home = typeof(WebAssets).Assembly;
    private static readonly Dictionary<string, string> Names = Home.GetManifestResourceNames()
        .Where(n => n.StartsWith("web/", StringComparison.Ordinal))
        .ToDictionary(n => n.Substring(4).Replace('\\', '/'), n => n, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<string> Paths => Names.Keys;

    /// <summary>The file at this path below web ("match.html", "Pictures/MTG.png"), or null.</summary>
    public static byte[]? Read(string path)
    {
        if (!Names.TryGetValue(path.TrimStart('/'), out var name)) return null;
        using var stream = Home.GetManifestResourceStream(name);
        if (stream == null) return null;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".svg" => "image/svg+xml",
        ".ico" => "image/x-icon",
        _ => "application/octet-stream",
    };
}
