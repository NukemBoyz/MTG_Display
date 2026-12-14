using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MtgDisplay.Core;

/// <summary>One player of a match.</summary>
public sealed class PlayerState
{
    public string Name { get; set; } = "";
    public int Life { get; set; }
}

/// <summary>One of the twenty matches. <see cref="Hidden"/> matches are left off the scoreboard.</summary>
public sealed class MatchState
{
    public string Title { get; set; } = "";
    public bool Hidden { get; set; }
    public PlayerState[] Players { get; } = { new(), new() };
}

/// <summary>
/// Everything that is saved and sent to phones and OBS. The JSON shape (lifeMode, matches[title, hidden,
/// players[name, life]], updated_at) is the contract the phone page and the OBS overlay read: do not change it.
/// </summary>
public sealed class GameState
{
    public const int MatchCount = 20;
    public const string Magic = "mtg";
    public const string YuGiOh = "yugioh";

    public string LifeMode { get; set; } = Magic;
    public MatchState[] Matches { get; } = new MatchState[MatchCount];
    public string UpdatedAt { get; set; } = "";

    public GameState()
    {
        for (int i = 0; i < MatchCount; i++) Matches[i] = DefaultMatch(i, StartingLife(Magic));
        Stamp();
    }

    public static bool IsLifeMode(string? mode) => mode is Magic or YuGiOh;
    public static int StartingLife(string? mode) => mode == YuGiOh ? 8000 : 20;
    public static string DefaultTitle(int index) => "#" + (index + 1).ToString(CultureInfo.InvariantCulture);
    public static string DefaultName(int player) => player == 1 ? "Player 2" : "Player 1";

    /// <summary>True while the match still has the title it started with ("#3").</summary>
    public static bool IsDefaultTitle(string title, int index) => title == DefaultTitle(index);

    public static MatchState DefaultMatch(int index, int life)
    {
        var m = new MatchState { Title = DefaultTitle(index) };
        m.Players[0].Name = DefaultName(0); m.Players[0].Life = life;
        m.Players[1].Name = DefaultName(1); m.Players[1].Life = life;
        return m;
    }

    public void Stamp() => UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffzzz", CultureInfo.InvariantCulture);

    public GameState Clone()
    {
        var copy = new GameState { LifeMode = LifeMode, UpdatedAt = UpdatedAt };
        for (int i = 0; i < MatchCount; i++)
        {
            var from = Matches[i]; var to = copy.Matches[i];
            to.Title = from.Title; to.Hidden = from.Hidden;
            for (int p = 0; p < 2; p++) { to.Players[p].Name = from.Players[p].Name; to.Players[p].Life = from.Players[p].Life; }
        }
        return copy;
    }

    // ---- reading: forgiving, anything missing or wrong falls back to the default ----

    public static string Text(JsonElement value, string fallback) =>
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString()!.Trim() : fallback;

    public static string Text(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    /// <summary>A life total from JSON: a whole number, a number with a fraction (cut off) or digits in text; anything else is 20.</summary>
    public static int Life(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                if (value.TryGetInt64(out long whole)) return Clamp(whole);
                if (value.TryGetDouble(out double d) && !double.IsNaN(d) && !double.IsInfinity(d)) return Clamp((long)Math.Clamp(Math.Truncate(d), int.MinValue, int.MaxValue));
                break;
            case JsonValueKind.String:
                if (long.TryParse(value.GetString()!.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long parsed)) return Clamp(parsed);
                break;
            case JsonValueKind.True: return 1;
            case JsonValueKind.False: return 0;
        }
        return 20;
    }

    public static int Clamp(long life) => (int)Math.Clamp(life, int.MinValue, int.MaxValue);

    private static JsonElement Property(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) ? value : default;

    /// <summary>A whole state from JSON (the save file, or the browser scoreboard posting its copy).</summary>
    public static GameState FromJson(JsonElement payload)
    {
        var state = new GameState();
        var matches = Property(payload, "matches");
        if (matches.ValueKind != JsonValueKind.Array) return state;
        var mode = Property(payload, "lifeMode");
        if (mode.ValueKind == JsonValueKind.String && IsLifeMode(mode.GetString())) state.LifeMode = mode.GetString()!;
        int count = matches.GetArrayLength();
        for (int i = 0; i < MatchCount; i++)
        {
            var src = i < count ? matches[i] : default;
            var players = Property(src, "players");
            var to = state.Matches[i];
            to.Title = Text(Property(src, "title"), DefaultTitle(i));
            var hidden = Property(src, "hidden");
            to.Hidden = hidden.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.Number => hidden.TryGetDouble(out double n) && n != 0,
                JsonValueKind.String => hidden.GetString()!.Length > 0,
                JsonValueKind.Array => hidden.GetArrayLength() > 0,
                JsonValueKind.Object => hidden.EnumerateObject().Any(),
                _ => false,
            };
            for (int p = 0; p < 2; p++)
            {
                var player = players.ValueKind == JsonValueKind.Array && players.GetArrayLength() > p ? players[p] : default;
                to.Players[p].Name = Text(Property(player, "name"), DefaultName(p));
                var life = Property(player, "life");
                to.Players[p].Life = life.ValueKind == JsonValueKind.Undefined ? 20 : Life(life);
            }
        }
        return state;
    }

    public static GameState FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return FromJson(doc.RootElement);
    }

    // ---- writing ----

    public byte[] ToJsonBytes(bool indented = false)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
        {
            w.WriteStartObject();
            w.WriteString("lifeMode", LifeMode);
            w.WriteStartArray("matches");
            foreach (var m in Matches)
            {
                w.WriteStartObject();
                w.WriteString("title", m.Title);
                w.WriteBoolean("hidden", m.Hidden);
                w.WriteStartArray("players");
                foreach (var p in m.Players)
                {
                    w.WriteStartObject();
                    w.WriteString("name", p.Name);
                    w.WriteNumber("life", p.Life);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteString("updated_at", UpdatedAt);
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    public string ToJson(bool indented = false) => Encoding.UTF8.GetString(ToJsonBytes(indented));
}
