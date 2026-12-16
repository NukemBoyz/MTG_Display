using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace MtgDisplay.Core;

public static class AppInfo
{
    /// <summary>The version from Directory.Build.props ("2.2.1"), shown in the app and on the web pages.</summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        string? text = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(text)) return "0.0.0";
        int plus = text.IndexOf('+');        // the build adds "+<commit>"
        return plus > 0 ? text.Substring(0, plus) : text;
    }
}

/// <summary>One player at a table.</summary>
public sealed class PlayerState
{
    public string Name { get; set; } = "";
    public int Life { get; set; }

    /// <summary>Commander games: combat damage taken from the commander of each seat (own seat stays 0).</summary>
    public int[] CommanderDamage { get; } = new int[GameState.CommanderSeats];
}

/// <summary>
/// One of the twenty tables. Two players in Magic and Yu-Gi-Oh; a Commander table seats <see cref="Seats"/> (2 to 4);
/// Two-Headed Giant seats four (two teams of two) and Kings six (two teams of a king and two lords).
/// <see cref="Hidden"/> tables are left off the scoreboard.
/// </summary>
public sealed class MatchState
{
    public string Title { get; set; } = "";
    public bool Hidden { get; set; }
    public int Seats { get; set; } = GameState.CommanderSeats;
    public PlayerState[] Players { get; } = { new(), new(), new(), new(), new(), new() };
}

/// <summary>
/// Everything that is saved and sent to phones and OBS. The JSON shape (lifeMode, matches[title, hidden,
/// players[name, life]], updated_at) is the contract the phone page and the OBS overlay read: only ever add to it.
/// </summary>
public sealed class GameState
{
    public const int MatchCount = 20;
    public const int MaxSeats = 6;
    public const int CommanderSeats = 4;
    public const int CommanderLethal = 21;
    public const string Magic = "mtg";
    public const string YuGiOh = "yugioh";
    public const string Commander = "commander";

    /// <summary>Two-Headed Giant: two teams of two, each team sharing one life total of 30. Seats 1 and 2 against 3 and 4.</summary>
    public const string Giant = "giant";

    /// <summary>
    /// Kings (Emperor): two teams of three. Seat 1 is the first team's king and seats 2 and 3 its lords; seat 4 is the
    /// other king and seats 5 and 6 its lords. A king cannot be attacked while one of their lords still stands, and
    /// the team loses when its king falls.
    /// </summary>
    public const string Kings = "kings";

    public string LifeMode { get; set; } = Magic;
    public MatchState[] Matches { get; } = new MatchState[MatchCount];
    public Tournament? Tournament { get; set; }

    /// <summary>The scoreboard (the app's window and the web page) leaves the phone QR codes out.</summary>
    public bool HideCodes { get; set; }
    public string UpdatedAt { get; set; } = "";

    public GameState()
    {
        for (int i = 0; i < MatchCount; i++) Matches[i] = DefaultMatch(i, StartingLife(Magic));
        Stamp();
    }

    public static bool IsLifeMode(string? mode) => mode is Magic or YuGiOh or Commander or Giant or Kings;
    public static int StartingLife(string? mode) => mode switch { YuGiOh => 8000, Commander => 40, Giant => 30, _ => 20 };
    public static string GameName(string? mode) => mode switch
    {
        YuGiOh => "Yu-Gi-Oh", Commander => "Commander", Giant => "Two-Headed Giant", Kings => "Kings", _ => "Magic",
    };

    /// <summary>The games that are always one against one.</summary>
    public static bool IsDuel(string? mode) => mode is not (Commander or Giant or Kings);

    /// <summary>A tournament is one against one: Magic, Yu-Gi-Oh, or Commander played with two at a table.</summary>
    public static bool HasTournaments(string? mode) => mode is not (Giant or Kings);

    /// <summary>
    /// The players a tournament started now would have: everyone sitting at a table that is shown on the scoreboard,
    /// table by table. A seat that still has its starting name ("Player 2") gets a number of its own.
    /// </summary>
    public List<(string Name, int Table)> TournamentSeats()
    {
        var seats = new List<(string, int)>();
        for (int i = 0; i < MatchCount; i++)
        {
            if (Matches[i].Hidden) continue;
            for (int p = 0; p < SeatsAt(i); p++)
            {
                string name = Matches[i].Players[p].Name;
                seats.Add((name == DefaultName(p) ? "Player " + (seats.Count + 1).ToString(CultureInfo.InvariantCulture) : name, i + 1));
            }
        }
        return seats;
    }

    /// <summary>Two teams face each other at every table (Two-Headed Giant and Kings).</summary>
    public static bool IsTeamGame(string? mode) => mode is Giant or Kings;

    /// <summary>The team (1 or 2) a seat plays for in a team game; 0 in the other games.</summary>
    public static int TeamOf(string? mode, int seat) => mode switch
    {
        Giant => seat < 2 ? 1 : seat < 4 ? 2 : 0,
        Kings => seat < 3 ? 1 : seat < 6 ? 2 : 0,
        _ => 0,
    };

    /// <summary>Kings: seats 1 and 4 are the two kings.</summary>
    public static bool IsKing(int seat) => seat is 0 or 3;
    public static string DefaultTitle(int index) => "#" + (index + 1).ToString(CultureInfo.InvariantCulture);
    public static string DefaultName(int seat) => "Player " + (seat + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>True while the match still has the title it started with ("#3").</summary>
    public static bool IsDefaultTitle(string title, int index) => title == DefaultTitle(index);

    /// <summary>How many players sit at this table in the game being played.</summary>
    public int SeatsAt(int match) => LifeMode switch
    {
        Commander => Math.Clamp(Matches[match].Seats, 2, CommanderSeats),
        Giant => 4,
        Kings => 6,
        _ => 2,
    };

    /// <summary>
    /// A Commander player is out at 0 life or with 21 damage from one commander; a Kings player and a
    /// Two-Headed Giant team at 0 life.
    /// </summary>
    public bool IsOut(PlayerState player) => LifeMode switch
    {
        Commander => player.Life <= 0 || player.CommanderDamage.Any(d => d >= CommanderLethal),
        Giant or Kings => player.Life <= 0,
        _ => false,
    };

    /// <summary>Kings: a team's king cannot be attacked while one of its two lords is still in the game.</summary>
    public bool KingProtected(int match, int team)
    {
        if (LifeMode != Kings || team is not (1 or 2)) return false;
        var players = Matches[match].Players;
        int king = team == 1 ? 0 : 3;
        return players[king + 1].Life > 0 || players[king + 2].Life > 0;
    }

    /// <summary>The team (1 or 2) that has lost at this table: its king has fallen, or its shared life is gone. 0 while both stand.</summary>
    public int LosingTeam(int match)
    {
        var players = Matches[match].Players;
        int second = LifeMode == Kings ? 3 : LifeMode == Giant ? 2 : -1;
        if (second < 0) return 0;
        return players[0].Life <= 0 ? 1 : players[second].Life <= 0 ? 2 : 0;
    }

    public static MatchState DefaultMatch(int index, int life)
    {
        var m = new MatchState { Title = DefaultTitle(index) };
        for (int p = 0; p < MaxSeats; p++) { m.Players[p].Name = DefaultName(p); m.Players[p].Life = life; }
        return m;
    }

    public void Stamp() => UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffzzz", CultureInfo.InvariantCulture);

    public GameState Clone()
    {
        var copy = new GameState { LifeMode = LifeMode, UpdatedAt = UpdatedAt, Tournament = Tournament?.Clone(), HideCodes = HideCodes };
        for (int i = 0; i < MatchCount; i++)
        {
            var from = Matches[i]; var to = copy.Matches[i];
            to.Title = from.Title; to.Hidden = from.Hidden; to.Seats = from.Seats;
            for (int p = 0; p < MaxSeats; p++)
            {
                to.Players[p].Name = from.Players[p].Name; to.Players[p].Life = from.Players[p].Life;
                Array.Copy(from.Players[p].CommanderDamage, to.Players[p].CommanderDamage, CommanderSeats);
            }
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

    internal static JsonElement Property(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) ? value : default;

    internal static int Whole(JsonElement value, int fallback) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n : fallback;

    /// <summary>A whole state from JSON (the save file, or a browser posting its copy).</summary>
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
            to.Seats = Math.Clamp(Whole(Property(src, "seats"), CommanderSeats), 2, CommanderSeats);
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
            for (int p = 0; p < MaxSeats; p++)
            {
                var player = players.ValueKind == JsonValueKind.Array && players.GetArrayLength() > p ? players[p] : default;
                to.Players[p].Name = Text(Property(player, "name"), DefaultName(p));
                var life = Property(player, "life");
                // Seats 3 to 6 are missing from files written before the games that use them: they start at the game's life.
                to.Players[p].Life = life.ValueKind != JsonValueKind.Undefined ? Life(life) : p < 2 && IsDuel(state.LifeMode) ? 20 : StartingLife(state.LifeMode);
                var damage = Property(player, "commanderDamage");
                if (damage.ValueKind == JsonValueKind.Array)
                    for (int from = 0; from < CommanderSeats && from < damage.GetArrayLength(); from++)
                        to.Players[p].CommanderDamage[from] = Math.Max(0, Whole(damage[from], 0));
            }
        }
        state.Tournament = Tournament.FromJson(Property(payload, "tournament"));
        state.HideCodes = Property(payload, "hideCodes").ValueKind == JsonValueKind.True;
        return state;
    }

    public static GameState FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return FromJson(doc.RootElement);
    }

    // ---- writing ----

    /// <param name="forSave">
    /// The save file keeps all six seats of every table. Phones and OBS get the players in play: exactly two in
    /// Magic and Yu-Gi-Oh (the shape earlier versions sent), the table's seats in Commander, four in Two-Headed
    /// Giant and six in Kings (each with its team, and in Kings its role).
    /// </param>
    public byte[] ToJsonBytes(bool indented = false, bool forSave = false)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
            Write(w, forSave);
        return buffer.ToArray();
    }

    public void Write(Utf8JsonWriter w, bool forSave = false)
    {
        bool commander = LifeMode == Commander;
        bool teams = IsTeamGame(LifeMode);
        w.WriteStartObject();
        w.WriteString("lifeMode", LifeMode);
        w.WriteStartArray("matches");
        for (int i = 0; i < MatchCount; i++)
        {
            var m = Matches[i];
            int seats = forSave ? MaxSeats : SeatsAt(i);
            w.WriteStartObject();
            w.WriteString("title", m.Title);
            w.WriteBoolean("hidden", m.Hidden);
            if (forSave || commander) w.WriteNumber("seats", Math.Clamp(m.Seats, 2, CommanderSeats));
            else if (teams)
            {
                w.WriteNumber("seats", seats);
                w.WriteNumber("loser", LosingTeam(i));
            }
            w.WriteStartArray("players");
            for (int p = 0; p < seats; p++)
            {
                var player = m.Players[p];
                w.WriteStartObject();
                w.WriteString("name", player.Name);
                w.WriteNumber("life", player.Life);
                if (forSave || commander)
                {
                    w.WriteStartArray("commanderDamage");
                    for (int from = 0; from < Math.Min(seats, CommanderSeats); from++) w.WriteNumberValue(player.CommanderDamage[from]);
                    w.WriteEndArray();
                    if (commander) w.WriteBoolean("out", IsOut(player));
                }
                else if (teams)
                {
                    int team = TeamOf(LifeMode, p);
                    w.WriteNumber("team", team);
                    if (LifeMode == Kings)
                    {
                        w.WriteString("role", IsKing(p) ? "king" : "lord");
                        if (IsKing(p)) w.WriteBoolean("protected", KingProtected(i, team));
                    }
                    w.WriteBoolean("out", IsOut(player));
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (Tournament != null)
        {
            w.WritePropertyName("tournament");
            Tournament.Write(w, forSave);
        }
        if (forSave) w.WriteBoolean("hideCodes", HideCodes);       // phones and OBS keep the shape they know; the scoreboard page reads it from /api/board
        w.WriteString("updated_at", UpdatedAt);
        w.WriteEndObject();
    }

    public string ToJson(bool indented = false, bool forSave = false) => Encoding.UTF8.GetString(ToJsonBytes(indented, forSave));
}
