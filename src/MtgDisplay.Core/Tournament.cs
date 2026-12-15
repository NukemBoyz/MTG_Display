using System.Globalization;
using System.Text.Json;

namespace MtgDisplay.Core;

public sealed class Entrant
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool Dropped { get; set; }
}

/// <summary>A table as it was before the tournament started, so ending the tournament can put everyone back.</summary>
public sealed class TableBefore
{
    public string Title { get; set; } = "";
    public bool Hidden { get; set; }
    public int Seats { get; set; } = GameState.CommanderSeats;
    public string[] Names { get; set; } = Array.Empty<string>();

    public static TableBefore Of(MatchState m) => new() { Title = m.Title, Hidden = m.Hidden, Seats = m.Seats, Names = m.Players.Select(p => p.Name).ToArray() };

    /// <summary>Gives a table its title, its place on the scoreboard, its seats and its players' names back (not their life totals).</summary>
    public void PutBack(MatchState m)
    {
        m.Title = Title; m.Hidden = Hidden; m.Seats = Seats;
        for (int p = 0; p < m.Players.Length && p < Names.Length; p++) m.Players[p].Name = Names[p];
    }
}

/// <summary>Two players at a table for one round. A player id of 0 is an empty side: the other player has a bye.</summary>
public sealed class Pairing
{
    public int Table { get; set; }      // 1..20; 0 when nobody sits down (a bye)
    public int P1 { get; set; }
    public int P2 { get; set; }
    public int Wins1 { get; set; }
    public int Wins2 { get; set; }
    public int Draws { get; set; }
    public bool Done { get; set; }

    public bool IsBye => P1 == 0 || P2 == 0;

    /// <summary>A game has been won, so there is a score to show: "1 – 0" while they play on.</summary>
    public bool Started => Wins1 + Wins2 > 0;

    /// <summary>The match has a score: it is over, or under way.</summary>
    public bool Scored => Done || Started;

    /// <summary>The player who won, or 0 (not played yet, or drawn).</summary>
    public int Winner => !Done ? 0 : IsBye ? Math.Max(P1, P2) : Wins1 > Wins2 ? P1 : Wins2 > Wins1 ? P2 : 0;

    public Pairing Clone() => (Pairing)MemberwiseClone();
}

public sealed class Round
{
    public List<Pairing> Pairings { get; } = new();
}

/// <summary>One line of the standings after the Swiss rounds played so far.</summary>
public sealed record Standing(int Rank, int Id, string Name, int Points, int Wins, int Losses, int Draws,
    double OpponentWin, double GameWin, double OpponentGameWin, bool Dropped)
{
    public string Record => Draws == 0 ? $"{Wins}-{Losses}" : $"{Wins}-{Losses}-{Draws}";
}

/// <summary>
/// A tournament the way Magic and Yu-Gi-Oh events are usually run: Swiss rounds (everybody plays every round, against
/// someone with a similar record), then the best players in a single-elimination bracket. With no Swiss rounds it is
/// a plain knockout bracket. Matches are best of three; the operator reports the games won.
///
/// The players are the people already sitting at the tables shown on the scoreboard, and the first round is those
/// tables as they sit, so every match of round one is played at once.
/// </summary>
public sealed class Tournament
{
    public const string Swiss = "swiss";            // Swiss rounds, then a top cut (or none)
    public const string Knockout = "bracket";       // straight to the bracket
    public const string PhaseSwiss = "swiss";
    public const string PhaseBracket = "bracket";
    public const string PhaseDone = "done";
    public const int MaxPlayers = GameState.MatchCount * 2;
    public const int GamesToWin = 2;                // best of three

    public string Name { get; set; } = "";
    public string Format { get; set; } = Swiss;
    public int SwissRounds { get; set; }
    public int TopCut { get; set; }                  // 0, 2, 4 or 8
    public string Phase { get; set; } = PhaseSwiss;
    public int Champion { get; set; }
    public List<Entrant> Players { get; } = new();
    public List<Round> Rounds { get; } = new();      // Swiss rounds
    public List<Round> Bracket { get; } = new();     // knockout rounds, first to final

    /// <summary>The tables (1 to 20) the tournament is played at, in order. Empty in older saves: tables 1, 2, 3 ...</summary>
    public List<int> Tables { get; } = new();

    /// <summary>All the tables as they were when the tournament started (empty in older saves and for typed-in players).</summary>
    public List<TableBefore> Before { get; } = new();

    // ---------------------------------------------------------------- reading it

    public string NameOf(int id) => id == 0 ? "" : Players.FirstOrDefault(p => p.Id == id)?.Name ?? "?";

    public Round? CurrentRound => Phase switch
    {
        PhaseSwiss => Rounds.LastOrDefault(),
        PhaseBracket => Bracket.LastOrDefault(),
        _ => null,
    };

    public bool CurrentRoundComplete => CurrentRound is { } round && round.Pairings.All(p => p.Done);

    /// <summary>"Round 2 of 4", "Semifinals", "Finished".</summary>
    public string StageName => Phase switch
    {
        PhaseSwiss => $"Round {Rounds.Count} of {SwissRounds}",
        PhaseBracket => Bracket.Count == 0 ? "Final" : BracketRoundName(Bracket[^1].Pairings.Count, plural: true, PlayersIn(Bracket[^1])),
        _ => "Finished",
    };

    /// <summary>The name of a bracket round with this many matches. <paramref name="players"/> is who is still in, when it is not twice the matches.</summary>
    public static string BracketRoundName(int pairings, bool plural = false, int players = 0) => pairings switch
    {
        1 => "Final",
        2 => plural ? "Semifinals" : "Semifinal",
        4 => plural ? "Quarterfinals" : "Quarterfinal",
        _ => "Round of " + (players > 0 ? players : pairings * 2).ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>How many players a round has (a bye is one player).</summary>
    public static int PlayersIn(Round round) => round.Pairings.Sum(p => (p.P1 != 0 ? 1 : 0) + (p.P2 != 0 ? 1 : 0));

    /// <summary>
    /// Which matches of a bracket round feed each match of the next: two each, in order. With an odd number one
    /// winner goes through without playing (Second is -1): the last one after the first round, then the first one,
    /// and so on in turn, so that the same player is not waved through twice.
    /// </summary>
    public static List<(int First, int Second)> Feeders(int matches, int round)
    {
        var pairs = new List<(int, int)>();
        if (matches <= 1) return pairs;
        bool odd = matches % 2 == 1, byeFirst = odd && round % 2 == 1;
        int i = 0;
        if (byeFirst) pairs.Add((i++, -1));
        for (; i + 1 < matches; i += 2) pairs.Add((i, i + 1));
        if (i < matches) pairs.Add((i, -1));
        return pairs;
    }

    /// <summary>How many matches each bracket round has, from a first round of this many to the final: 5, 3, 2, 1.</summary>
    public static List<int> BracketCounts(int firstRound)
    {
        var counts = new List<int> { firstRound };
        while (counts[^1] > 1) counts.Add((counts[^1] + 1) / 2);
        return counts;
    }

    /// <summary>A pairing on one line: "Ava  2–1  Ben", "Ava  v  Ben" before the first game, "Ava  –  bye".</summary>
    public string Line(Pairing p) => p.IsBye ? $"{NameOf(p.P1)}  –  bye"
        : p.Scored ? $"{NameOf(p.P1)}  {p.Wins1}–{p.Wins2}  {NameOf(p.P2)}" : $"{NameOf(p.P1)}  v  {NameOf(p.P2)}";

    /// <summary>What pressing the operator's big button does next, or null when the tournament is over.</summary>
    public string? NextStep
    {
        get
        {
            if (Phase == PhaseSwiss)
            {
                if (Rounds.Count < SwissRounds) return $"Start round {Rounds.Count + 1}";
                int cut = EffectiveCut();
                return cut > 2 ? $"Start the top {cut}" : cut == 2 ? "Start the final" : "Finish the tournament";
            }
            if (Phase == PhaseBracket && Bracket.Count > 0)
            {
                int now = Bracket[^1].Pairings.Count, next = (now + 1) / 2;
                return now == 1 ? "Finish the tournament" : "Start the " + BracketRoundName(next, plural: next > 1, players: now).ToLowerInvariant();
            }
            return null;
        }
    }

    /// <summary>The number of Swiss rounds events normally play for this many players.</summary>
    public static int SuggestedRounds(int players) => players switch { <= 2 => 1, <= 4 => 2, <= 8 => 3, <= 16 => 4, <= 32 => 5, _ => 6 };

    private int EffectiveCut() => Math.Min(TopCut, Players.Count(p => !p.Dropped));

    // ---------------------------------------------------------------- standings

    /// <summary>
    /// Standings from the Swiss results reported so far: 3 points a win, 1 a draw, then the usual tiebreakers
    /// (opponents' match-win percentage, own game-win percentage, opponents' game-win percentage; none below 33%).
    /// </summary>
    public List<Standing> Standings()
    {
        var tally = Players.ToDictionary(p => p.Id, _ => new Tally());
        foreach (var round in Rounds)
            foreach (var p in round.Pairings.Where(p => p.Done))
            {
                if (p.IsBye)
                {
                    if (tally.TryGetValue(Math.Max(p.P1, p.P2), out var lucky)) { lucky.Wins++; lucky.Matches++; lucky.GameWins += 2; lucky.Games += 2; }
                    continue;
                }
                if (!tally.TryGetValue(p.P1, out var a) || !tally.TryGetValue(p.P2, out var b)) continue;
                a.Opponents.Add(p.P2); b.Opponents.Add(p.P1);
                a.Matches++; b.Matches++;
                int games = p.Wins1 + p.Wins2 + p.Draws;
                a.Games += games; b.Games += games;
                a.GameWins += p.Wins1; b.GameWins += p.Wins2;
                a.GameDraws += p.Draws; b.GameDraws += p.Draws;
                if (p.Wins1 > p.Wins2) { a.Wins++; b.Losses++; }
                else if (p.Wins2 > p.Wins1) { b.Wins++; a.Losses++; }
                else { a.Draws++; b.Draws++; }
            }

        double MatchWin(Tally t) => t.Matches == 0 ? 0.33 : Math.Max(0.33, (t.Wins * 3 + t.Draws) / (3.0 * t.Matches));
        double GameWin(Tally t) => t.Games == 0 ? 0.33 : Math.Max(0.33, (t.GameWins * 3 + t.GameDraws) / (3.0 * t.Games));
        double Average(Tally t, Func<Tally, double> of) => t.Opponents.Count == 0 ? 0.33 : t.Opponents.Average(o => of(tally[o]));

        var rows = Players.Select((p, entered) =>
        {
            var t = tally[p.Id];
            return (Entered: entered, Row: new Standing(0, p.Id, p.Name, t.Wins * 3 + t.Draws, t.Wins, t.Losses, t.Draws,
                Average(t, MatchWin), GameWin(t), Average(t, GameWin), p.Dropped));
        })
        .OrderByDescending(x => x.Row.Points).ThenByDescending(x => x.Row.OpponentWin)
        .ThenByDescending(x => x.Row.GameWin).ThenByDescending(x => x.Row.OpponentGameWin).ThenBy(x => x.Entered)
        .Select((x, i) => x.Row with { Rank = i + 1 })
        .ToList();
        return rows;
    }

    private sealed class Tally
    {
        public int Wins, Losses, Draws, Matches, Games, GameWins, GameDraws;
        public List<int> Opponents { get; } = new();
    }

    // ---------------------------------------------------------------- running it

    /// <summary>
    /// A new tournament with its first round paired, or null with the reason it cannot start. With
    /// <paramref name="keepOrder"/> the first round is the players as listed, two by two (the tables as they sit);
    /// without it they are drawn at random. <paramref name="tables"/> are the tables it is played at.
    /// </summary>
    public static Tournament? Create(string? name, IEnumerable<string> playerNames, string format, int swissRounds, int topCut,
        bool keepOrder, Random random, out string? problem, IEnumerable<int>? tables = null)
    {
        var names = playerNames.Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
        problem = names.Count < 2 ? "A tournament needs at least two players."
            : names.Count > MaxPlayers ? $"There are {GameState.MatchCount} tables, so at most {MaxPlayers} players."
            : null;
        if (problem != null) return null;

        var t = new Tournament
        {
            Name = GameState.Text(name, "Tournament"),
            Format = format == Knockout ? Knockout : Swiss,
            TopCut = topCut is 2 or 4 or 8 ? topCut : 0,
        };
        for (int i = 0; i < names.Count; i++) t.Players.Add(new Entrant { Id = i + 1, Name = names[i] });
        if (tables != null) t.Tables.AddRange(tables.Where(n => n >= 1 && n <= GameState.MatchCount).Distinct());
        if (t.Format == Knockout)
        {
            var order = t.Players.Select(p => p.Id).ToList();
            if (!keepOrder) Shuffle(order, random);
            t.TopCut = 0;
            t.StartKnockout(order);
        }
        else
        {
            t.SwissRounds = Math.Clamp(swissRounds <= 0 ? SuggestedRounds(names.Count) : swissRounds, 1, 9);
            t.Rounds.Add(t.PairSwiss(random, shuffle: !keepOrder));
        }
        return t;
    }

    /// <summary>A pairing of the round being played that two players sit down for (not a bye), or null.</summary>
    private Pairing? Match(int pairing) =>
        CurrentRound is { } round && pairing >= 0 && pairing < round.Pairings.Count && !round.Pairings[pairing].IsBye ? round.Pairings[pairing] : null;

    /// <summary>Records the games won in a pairing of the round being played. Bracket matches need a winner.</summary>
    public bool Report(int pairing, int wins1, int wins2, int draws)
    {
        if (Match(pairing) is not { } p || wins1 < 0 || wins2 < 0 || draws < 0) return false;
        if (Phase == PhaseBracket && wins1 == wins2) return false;
        p.Wins1 = wins1; p.Wins2 = wins2; p.Draws = draws; p.Done = true;
        return true;
    }

    /// <summary>
    /// A game won by the first (1) or second (2) player of a pairing in the round being played. Matches are best of
    /// three, so the score can stand at 1-0 or 1-1 while they play on, and the match is over at two wins.
    /// </summary>
    public bool AddGame(int pairing, int player)
    {
        if (Match(pairing) is not { } p || p.Done || player is not (1 or 2)) return false;
        if (player == 1) p.Wins1++; else p.Wins2++;
        p.Done = Math.Max(p.Wins1, p.Wins2) >= GamesToWin;
        return true;
    }

    /// <summary>Out of time: the match ends with the score as it stands. Level is a draw, which a bracket match cannot be.</summary>
    public bool EndMatch(int pairing)
    {
        if (Match(pairing) is not { } p || p.Done || (Phase == PhaseBracket && p.Wins1 == p.Wins2)) return false;
        p.Done = true;
        return true;
    }

    /// <summary>Back to 0 – 0, not played yet: for a result entered by mistake.</summary>
    public bool ClearResult(int pairing)
    {
        if (Match(pairing) is not { } p) return false;
        p.Wins1 = p.Wins2 = p.Draws = 0; p.Done = false;
        return true;
    }

    /// <summary>A dropped player is not paired again (Swiss rounds) and cannot make the top cut.</summary>
    public bool Drop(int id, bool dropped)
    {
        var player = Players.FirstOrDefault(p => p.Id == id);
        if (player == null || Phase != PhaseSwiss) return false;
        player.Dropped = dropped;
        return true;
    }

    /// <summary>Next Swiss round, the top cut, the next bracket round or the end. Needs every result of the current round.</summary>
    public bool Advance(Random random)
    {
        if (!CurrentRoundComplete) return false;
        if (Phase == PhaseSwiss)
        {
            if (Rounds.Count < SwissRounds && Players.Count(p => !p.Dropped) >= 2) { Rounds.Add(PairSwiss(random, shuffle: false)); return true; }
            int cut = EffectiveCut();
            var standings = Standings();
            if (cut >= 2) StartBracket(standings.Where(s => !s.Dropped).Take(cut).Select(s => s.Id).ToList());
            else { Phase = PhaseDone; Champion = standings.FirstOrDefault(s => !s.Dropped)?.Id ?? 0; }
            return true;
        }
        if (Phase == PhaseBracket)
        {
            var last = Bracket[^1].Pairings;
            if (last.Count == 1) { Phase = PhaseDone; Champion = last[0].Winner; return true; }
            var next = new Round();
            foreach (var (first, second) in Feeders(last.Count, Bracket.Count - 1))
                next.Pairings.Add(BracketPairing(last[first].Winner, second < 0 ? 0 : last[second].Winner));
            Bracket.Add(next);
            NumberTables(next);
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- pairing

    private Round PairSwiss(Random random, bool shuffle)
    {
        // Before anything is played the standings are the players as listed, so round one pairs the tables as they sit.
        var order = Standings().Where(s => !s.Dropped).Select(s => s.Id).ToList();
        if (Rounds.Count == 0 && shuffle) Shuffle(order, random);

        var played = new HashSet<(int, int)>();
        var hadBye = new HashSet<int>();
        foreach (var p in Rounds.SelectMany(r => r.Pairings))
        {
            if (p.IsBye) hadBye.Add(Math.Max(p.P1, p.P2));
            else { played.Add((p.P1, p.P2)); played.Add((p.P2, p.P1)); }
        }

        int bye = 0;
        if (order.Count % 2 == 1)
        {
            // The bye goes to the lowest-placed player who has not had one.
            int at = order.FindLastIndex(id => !hadBye.Contains(id));
            if (at < 0) at = order.Count - 1;
            bye = order[at];
            order.RemoveAt(at);
        }

        var pairs = new List<(int, int)>();
        int budget = 200_000;
        if (!Solve(order, played, pairs, ref budget))
        {
            // Everyone left has already met (small events with many rounds): pair down the standings anyway.
            pairs.Clear();
            for (int i = 0; i + 1 < order.Count; i += 2) pairs.Add((order[i], order[i + 1]));
        }

        var round = new Round();
        foreach (var (a, b) in pairs) round.Pairings.Add(new Pairing { P1 = a, P2 = b });
        if (bye != 0) round.Pairings.Add(new Pairing { P1 = bye, Wins1 = 2, Done = true });
        NumberTables(round);
        return round;
    }

    /// <summary>Pairs the first player with the highest-placed player they have not met, backing up when that leaves others stuck.</summary>
    private static bool Solve(List<int> left, HashSet<(int, int)> played, List<(int, int)> pairs, ref int budget)
    {
        if (left.Count == 0) return true;
        if (--budget < 0) return false;
        int first = left[0];
        for (int i = 1; i < left.Count; i++)
        {
            int other = left[i];
            if (played.Contains((first, other))) continue;
            var rest = new List<int>(left.Count - 2);
            for (int k = 1; k < left.Count; k++) if (k != i) rest.Add(left[k]);
            pairs.Add((first, other));
            if (Solve(rest, played, pairs, ref budget)) return true;
            pairs.RemoveAt(pairs.Count - 1);
        }
        return false;
    }

    /// <summary>
    /// A knockout from the start: the players two by two in this order, so with two players at every table everyone
    /// plays in the first round. Only an odd player out goes through without a match.
    /// </summary>
    private void StartKnockout(List<int> order)
    {
        var round = new Round();
        for (int i = 0; i < order.Count; i += 2) round.Pairings.Add(BracketPairing(order[i], i + 1 < order.Count ? order[i + 1] : 0));
        Bracket.Clear();
        Bracket.Add(round);
        NumberTables(round);
        Phase = PhaseBracket;
    }

    /// <summary>The top cut for these players, best first: 1 plays the lowest seed, and 1 and 2 can only meet in the final.</summary>
    private void StartBracket(List<int> seeds)
    {
        int size = 2;
        while (size < seeds.Count) size *= 2;
        var order = new List<int> { 1, 2 };
        while (order.Count < size)
        {
            int total = order.Count * 2 + 1;
            order = order.SelectMany(s => new[] { s, total - s }).ToList();
        }
        int Seed(int number) => number <= seeds.Count ? seeds[number - 1] : 0;

        var round = new Round();
        for (int i = 0; i < size; i += 2) round.Pairings.Add(BracketPairing(Seed(order[i]), Seed(order[i + 1])));
        Bracket.Clear();
        Bracket.Add(round);
        NumberTables(round);
        Phase = PhaseBracket;
    }

    private static Pairing BracketPairing(int a, int b)
    {
        if (a == 0) (a, b) = (b, a);
        return new Pairing { P1 = a, P2 = b, Done = b == 0 };      // an empty side: the player goes through
    }

    /// <summary>Gives each match of a round its table: the tournament's own tables in order, then any others.</summary>
    private void NumberTables(Round round)
    {
        var free = Tables.Concat(Enumerable.Range(1, GameState.MatchCount).Where(n => !Tables.Contains(n))).ToList();
        int next = 0;
        foreach (var p in round.Pairings) p.Table = p.IsBye || next >= free.Count ? 0 : free[next++];
    }

    private static void Shuffle(List<int> list, Random random)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // ---------------------------------------------------------------- copy, save, load

    public Tournament Clone()
    {
        var copy = new Tournament { Name = Name, Format = Format, SwissRounds = SwissRounds, TopCut = TopCut, Phase = Phase, Champion = Champion };
        copy.Players.AddRange(Players.Select(p => new Entrant { Id = p.Id, Name = p.Name, Dropped = p.Dropped }));
        copy.Tables.AddRange(Tables);
        copy.Before.AddRange(Before.Select(b => new TableBefore { Title = b.Title, Hidden = b.Hidden, Seats = b.Seats, Names = (string[])b.Names.Clone() }));
        copy.Rounds.AddRange(Rounds.Select(CloneRound));
        copy.Bracket.AddRange(Bracket.Select(CloneRound));
        return copy;
    }

    private static Round CloneRound(Round round)
    {
        var copy = new Round();
        copy.Pairings.AddRange(round.Pairings.Select(p => p.Clone()));
        return copy;
    }

    /// <summary>Everything a screen shows of the tournament, as one string: while it stays the same nothing needs drawing again.</summary>
    public string Signature()
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer)) Write(w);
        return Convert.ToBase64String(buffer.ToArray());
    }

    /// <param name="forSave">The save file also keeps the tables as they were before the tournament.</param>
    public void Write(Utf8JsonWriter w, bool forSave = false)
    {
        w.WriteStartObject();
        w.WriteString("name", Name);
        w.WriteString("format", Format);
        w.WriteNumber("swissRounds", SwissRounds);
        w.WriteNumber("topCut", TopCut);
        w.WriteString("phase", Phase);
        w.WriteString("stage", StageName);
        w.WriteNumber("champion", Champion);
        w.WriteStartArray("players");
        foreach (var p in Players)
        {
            w.WriteStartObject();
            w.WriteNumber("id", p.Id);
            w.WriteString("name", p.Name);
            w.WriteBoolean("dropped", p.Dropped);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("tables");
        foreach (int table in Tables) w.WriteNumberValue(table);
        w.WriteEndArray();
        WriteRounds(w, "rounds", Rounds);
        WriteRounds(w, "bracket", Bracket);
        if (forSave && Before.Count > 0)
        {
            w.WriteStartArray("before");
            foreach (var b in Before)
            {
                w.WriteStartObject();
                w.WriteString("title", b.Title);
                w.WriteBoolean("hidden", b.Hidden);
                w.WriteNumber("seats", b.Seats);
                w.WriteStartArray("names");
                foreach (string name in b.Names) w.WriteStringValue(name);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }

    private static void WriteRounds(Utf8JsonWriter w, string name, List<Round> rounds)
    {
        w.WriteStartArray(name);
        foreach (var round in rounds)
        {
            w.WriteStartArray();
            foreach (var p in round.Pairings)
            {
                w.WriteStartObject();
                w.WriteNumber("table", p.Table);
                w.WriteNumber("p1", p.P1);
                w.WriteNumber("p2", p.P2);
                w.WriteNumber("wins1", p.Wins1);
                w.WriteNumber("wins2", p.Wins2);
                w.WriteNumber("draws", p.Draws);
                w.WriteBoolean("done", p.Done);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        w.WriteEndArray();
    }

    /// <summary>The tournament from a save file, or null when there is none or it does not make sense.</summary>
    public static Tournament? FromJson(JsonElement src)
    {
        if (src.ValueKind != JsonValueKind.Object) return null;
        var players = GameState.Property(src, "players");
        if (players.ValueKind != JsonValueKind.Array) return null;
        var t = new Tournament
        {
            Name = GameState.Text(GameState.Property(src, "name"), "Tournament"),
            Format = GameState.Text(GameState.Property(src, "format"), Swiss) == Knockout ? Knockout : Swiss,
            SwissRounds = Math.Clamp(GameState.Whole(GameState.Property(src, "swissRounds"), 0), 0, 9),
            TopCut = GameState.Whole(GameState.Property(src, "topCut"), 0) switch { 2 => 2, 4 => 4, 8 => 8, _ => 0 },
            Champion = GameState.Whole(GameState.Property(src, "champion"), 0),
        };
        foreach (var p in players.EnumerateArray())
        {
            int id = GameState.Whole(GameState.Property(p, "id"), 0);
            if (id <= 0 || t.Players.Any(x => x.Id == id) || t.Players.Count >= MaxPlayers) continue;
            t.Players.Add(new Entrant
            {
                Id = id,
                Name = GameState.Text(GameState.Property(p, "name"), "Player " + id.ToString(CultureInfo.InvariantCulture)),
                Dropped = GameState.Property(p, "dropped").ValueKind == JsonValueKind.True,
            });
        }
        if (t.Players.Count < 2) return null;
        if (GameState.Property(src, "tables") is { ValueKind: JsonValueKind.Array } tables)
            foreach (var table in tables.EnumerateArray())
                if (GameState.Whole(table, 0) is int n && n >= 1 && n <= GameState.MatchCount && !t.Tables.Contains(n)) t.Tables.Add(n);
        if (GameState.Property(src, "before") is { ValueKind: JsonValueKind.Array } before && before.GetArrayLength() == GameState.MatchCount)
            foreach (var b in before.EnumerateArray())
            {
                var names = GameState.Property(b, "names");
                t.Before.Add(new TableBefore
                {
                    Title = GameState.Text(GameState.Property(b, "title"), GameState.DefaultTitle(t.Before.Count)),
                    Hidden = GameState.Property(b, "hidden").ValueKind == JsonValueKind.True,
                    Seats = Math.Clamp(GameState.Whole(GameState.Property(b, "seats"), GameState.CommanderSeats), 2, GameState.CommanderSeats),
                    Names = names.ValueKind == JsonValueKind.Array
                        ? names.EnumerateArray().Take(GameState.MaxSeats).Select((n, seat) => GameState.Text(n, GameState.DefaultName(seat))).ToArray()
                        : Array.Empty<string>(),
                });
            }
        var known = t.Players.Select(p => p.Id).ToHashSet();
        ReadRounds(GameState.Property(src, "rounds"), t.Rounds, known);
        ReadRounds(GameState.Property(src, "bracket"), t.Bracket, known);
        string phase = GameState.Text(GameState.Property(src, "phase"), PhaseSwiss);
        t.Phase = phase == PhaseDone ? PhaseDone : phase == PhaseBracket && t.Bracket.Count > 0 ? PhaseBracket : PhaseSwiss;
        if (t.Phase == PhaseSwiss && t.Rounds.Count == 0) return null;
        if (t.Phase == PhaseSwiss) t.SwissRounds = Math.Max(t.SwissRounds, t.Rounds.Count);
        return t;
    }

    private static void ReadRounds(JsonElement src, List<Round> into, HashSet<int> known)
    {
        if (src.ValueKind != JsonValueKind.Array) return;
        foreach (var roundSrc in src.EnumerateArray())
        {
            if (roundSrc.ValueKind != JsonValueKind.Array) continue;
            var round = new Round();
            foreach (var p in roundSrc.EnumerateArray())
            {
                int Player(string name) => GameState.Whole(GameState.Property(p, name), 0) is int id && known.Contains(id) ? id : 0;
                round.Pairings.Add(new Pairing
                {
                    Table = Math.Clamp(GameState.Whole(GameState.Property(p, "table"), 0), 0, GameState.MatchCount),
                    P1 = Player("p1"),
                    P2 = Player("p2"),
                    Wins1 = Math.Max(0, GameState.Whole(GameState.Property(p, "wins1"), 0)),
                    Wins2 = Math.Max(0, GameState.Whole(GameState.Property(p, "wins2"), 0)),
                    Draws = Math.Max(0, GameState.Whole(GameState.Property(p, "draws"), 0)),
                    Done = GameState.Property(p, "done").ValueKind == JsonValueKind.True,
                });
            }
            into.Add(round);
        }
    }
}
