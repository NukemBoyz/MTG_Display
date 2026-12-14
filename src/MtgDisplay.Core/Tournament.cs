using System.Globalization;
using System.Text.Json;

namespace MtgDisplay.Core;

public sealed class Entrant
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool Dropped { get; set; }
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
/// </summary>
public sealed class Tournament
{
    public const string Swiss = "swiss";            // Swiss rounds, then a top cut (or none)
    public const string Knockout = "bracket";       // straight to the bracket
    public const string PhaseSwiss = "swiss";
    public const string PhaseBracket = "bracket";
    public const string PhaseDone = "done";
    public const int MaxPlayers = GameState.MatchCount * 2;

    public string Name { get; set; } = "";
    public string Format { get; set; } = Swiss;
    public int SwissRounds { get; set; }
    public int TopCut { get; set; }                  // 0, 2, 4 or 8
    public string Phase { get; set; } = PhaseSwiss;
    public int Champion { get; set; }
    public List<Entrant> Players { get; } = new();
    public List<Round> Rounds { get; } = new();      // Swiss rounds
    public List<Round> Bracket { get; } = new();     // knockout rounds, first to final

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
        PhaseBracket => BracketRoundName(Bracket.Count == 0 ? 1 : Bracket[^1].Pairings.Count, plural: true),
        _ => "Finished",
    };

    public static string BracketRoundName(int pairings, bool plural = false) => pairings switch
    {
        1 => "Final",
        2 => plural ? "Semifinals" : "Semifinal",
        4 => plural ? "Quarterfinals" : "Quarterfinal",
        _ => "Round of " + (pairings * 2).ToString(CultureInfo.InvariantCulture),
    };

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
                int now = Bracket[^1].Pairings.Count;
                return now == 1 ? "Finish the tournament" : "Start the " + BracketRoundName(now / 2, plural: now / 2 > 1).ToLowerInvariant();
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

    /// <summary>A new tournament with its first round paired, or null with the reason it cannot start.</summary>
    public static Tournament? Create(string? name, IEnumerable<string> playerNames, string format, int swissRounds, int topCut,
        bool keepOrder, Random random, out string? problem)
    {
        var names = playerNames.Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
        problem = names.Count < 2 ? "Enter at least two players, one name on each line."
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
        if (t.Format == Knockout)
        {
            var seeds = t.Players.Select(p => p.Id).ToList();
            if (!keepOrder) Shuffle(seeds, random);
            t.TopCut = 0;
            t.StartBracket(seeds);
        }
        else
        {
            t.SwissRounds = Math.Clamp(swissRounds <= 0 ? SuggestedRounds(names.Count) : swissRounds, 1, 9);
            t.Rounds.Add(t.PairSwiss(random));
        }
        return t;
    }

    /// <summary>Records the games won in a pairing of the round being played. Bracket matches need a winner.</summary>
    public bool Report(int pairing, int wins1, int wins2, int draws)
    {
        var round = CurrentRound;
        if (round == null || pairing < 0 || pairing >= round.Pairings.Count) return false;
        var p = round.Pairings[pairing];
        if (p.IsBye || wins1 < 0 || wins2 < 0 || draws < 0) return false;
        if (Phase == PhaseBracket && wins1 == wins2) return false;
        p.Wins1 = wins1; p.Wins2 = wins2; p.Draws = draws; p.Done = true;
        return true;
    }

    public bool ClearResult(int pairing)
    {
        var round = CurrentRound;
        if (round == null || pairing < 0 || pairing >= round.Pairings.Count || round.Pairings[pairing].IsBye) return false;
        var p = round.Pairings[pairing];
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
            if (Rounds.Count < SwissRounds && Players.Count(p => !p.Dropped) >= 2) { Rounds.Add(PairSwiss(random)); return true; }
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
            for (int i = 0; i < last.Count; i += 2) next.Pairings.Add(BracketPairing(last[i].Winner, last[i + 1].Winner));
            Bracket.Add(next);
            NumberTables(next);
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- pairing

    private Round PairSwiss(Random random)
    {
        var order = Standings().Where(s => !s.Dropped).Select(s => s.Id).ToList();
        if (Rounds.Count == 0) Shuffle(order, random);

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

    /// <summary>The bracket for these players, best first: 1 plays the lowest seed, and 1 and 2 can only meet in the final.</summary>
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

    private static void NumberTables(Round round)
    {
        int table = 0;
        foreach (var p in round.Pairings) p.Table = p.IsBye ? 0 : ++table;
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

    public void Write(Utf8JsonWriter w)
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
        WriteRounds(w, "rounds", Rounds);
        WriteRounds(w, "bracket", Bracket);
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
