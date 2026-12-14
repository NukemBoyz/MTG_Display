using System.Text.Json;

namespace MtgDisplay.Core;

/// <summary>What the scoreboard screen is showing right now.</summary>
/// <param name="View">Life counters, the tournament (pairings and standings, or the bracket) or a rules sheet.</param>
/// <param name="Rules">The rules sheet picked ("mtg", "commander", "yugioh").</param>
/// <param name="Page">The page of life counters, from 0.</param>
public sealed record DisplaySnapshot(string View, string Rules, int Page, int CycleSeconds)
{
    public const string Life = "life";
    public const string Tournament = "tournament";
    public const string RulesView = "rules";
}

/// <summary>
/// The operator's choice of what the scoreboard shows, kept where the web server can read it so the web-page
/// scoreboard follows the app's own scoreboard window.
/// </summary>
public sealed class DisplayState
{
    private volatile DisplaySnapshot _current = new(DisplaySnapshot.Life, "mtg", 0, 0);

    public DisplaySnapshot Current { get => _current; set => _current = value; }
}

/// <summary>One rules sheet: a title, a line saying what it covers, and short sections of points.</summary>
public sealed record RuleSheet(string Id, string Title, string Summary, IReadOnlyList<RuleSection> Sections);

public sealed record RuleSection(string Heading, IReadOnlyList<string> Points);

/// <summary>The quick-reference rules sheets carried in the program (web/rules.json), shown in the app and on the web pages.</summary>
public static class Rules
{
    private static readonly Lazy<IReadOnlyList<RuleSheet>> Loaded = new(Load);
    private static string _note = "";

    /// <summary>The line under every sheet: these are reminders, not the official rules.</summary>
    public static string Note { get { _ = Loaded.Value; return _note; } }

    public static IReadOnlyList<RuleSheet> Sheets => Loaded.Value;

    public static RuleSheet? Sheet(string? id) => Sheets.FirstOrDefault(s => s.Id == id) ?? Sheets.FirstOrDefault();

    /// <summary>The sheet that goes with the game being played.</summary>
    public static string SheetFor(string lifeMode) => Sheets.Any(s => s.Id == lifeMode) ? lifeMode : GameState.Magic;

    private static IReadOnlyList<RuleSheet> Load()
    {
        var sheets = new List<RuleSheet>();
        byte[]? data = WebAssets.Read("rules.json");
        if (data == null) return sheets;
        try
        {
            using var doc = JsonDocument.Parse(data);
            _note = GameState.Text(GameState.Property(doc.RootElement, "note"), "");
            foreach (var s in GameState.Property(doc.RootElement, "sheets").EnumerateArray())
            {
                var sections = new List<RuleSection>();
                foreach (var sec in GameState.Property(s, "sections").EnumerateArray())
                    sections.Add(new RuleSection(GameState.Text(GameState.Property(sec, "heading"), ""),
                        GameState.Property(sec, "points").EnumerateArray().Select(p => p.GetString() ?? "").Where(p => p.Length > 0).ToList()));
                sheets.Add(new RuleSheet(GameState.Text(GameState.Property(s, "id"), ""), GameState.Text(GameState.Property(s, "title"), ""),
                    GameState.Text(GameState.Property(s, "summary"), ""), sections));
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        return sheets;
    }
}
