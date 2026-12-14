using System.Globalization;
using System.Text.Json;

namespace MtgDisplay.Core;

/// <summary>
/// The one copy of the matches and the tournament. Phones (through <see cref="WebServer"/>), the operator window and
/// the scoreboard all change and read it here; every change is saved at once and announced with <see cref="Changed"/>.
/// </summary>
public sealed class StateStore
{
    private readonly object _gate = new();
    private readonly string? _file;
    private readonly Random _random;
    private GameState _state;

    /// <summary>Raised after every change, on the thread that made it (a phone request or the UI).</summary>
    public event Action? Changed;

    /// <summary>The save folder: %LOCALAPPDATA%\MTG_Display, the same one the earlier versions used.</summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MTG_Display");

    /// <param name="folder">Where state.json lives; null keeps the matches in memory only (tests).</param>
    /// <param name="random">Decides first-round pairings; tests pass a seeded one.</param>
    public StateStore(string? folder, Random? random = null)
    {
        _file = folder == null ? null : Path.Combine(folder, "state.json");
        _random = random ?? new Random();
        _state = Load();
    }

    public string? FilePath => _file;

    private GameState Load()
    {
        try
        {
            if (_file != null && File.Exists(_file)) return GameState.FromJson(File.ReadAllText(_file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new GameState();
    }

    private void Save()
    {
        if (_file == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            string tmp = Path.ChangeExtension(_file, ".tmp");
            File.WriteAllBytes(tmp, _state.ToJsonBytes(indented: true, forSave: true));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // keep playing; the next change tries again
    }

    public GameState Snapshot()
    {
        lock (_gate) return _state.Clone();
    }

    private GameState Change(Action<GameState> change)
    {
        GameState after;
        lock (_gate)
        {
            change(_state);
            _state.Stamp();
            Save();
            after = _state.Clone();
        }
        Changed?.Invoke();
        return after;
    }

    private static bool Valid(int match) => match >= 0 && match < GameState.MatchCount;

    /// <summary>Players are numbered from 1; anything outside 1 to 6 is player 1 (what earlier versions did).</summary>
    private static int Seat(int player) => player >= 1 && player <= GameState.MaxSeats ? player - 1 : 0;

    // ---------------------------------------------------------------- life and names

    public GameState Adjust(int match, int player, int delta) => !Valid(match) ? Snapshot() : Change(s =>
    {
        var p = s.Matches[match].Players[Seat(player)];
        Put(s, match, Seat(player), GameState.Clamp((long)p.Life + delta));
    });

    public GameState SetLife(int match, int player, int life) => !Valid(match) ? Snapshot() : Change(s =>
        Put(s, match, Seat(player), life));

    /// <summary>Two-Headed Giant: the two heads of a team share one life total, so it is written to both.</summary>
    private static void Put(GameState s, int match, int seat, int life)
    {
        var players = s.Matches[match].Players;
        players[seat].Life = life;
        if (s.LifeMode == GameState.Giant && seat < 4) players[seat ^ 1].Life = life;
    }

    /// <summary>
    /// Commander: damage this player took from another seat's commander. It comes off the life total as well, and
    /// taking some back gives that life back; the count never goes below zero.
    /// </summary>
    public GameState AdjustCommanderDamage(int match, int player, int from, int delta)
    {
        if (!Valid(match) || from < 1 || from > GameState.CommanderSeats || Seat(player) == from - 1 || Seat(player) >= GameState.CommanderSeats) return Snapshot();
        return Change(s =>
        {
            var p = s.Matches[match].Players[Seat(player)];
            int before = p.CommanderDamage[from - 1];
            int after = (int)Math.Clamp((long)before + delta, 0, 999);
            p.CommanderDamage[from - 1] = after;
            p.Life = GameState.Clamp((long)p.Life - (after - before));
        });
    }

    /// <summary>Players at a Commander table, 2 to 4.</summary>
    public GameState SetSeats(int match, int seats) => !Valid(match) ? Snapshot() : Change(s =>
        s.Matches[match].Seats = Math.Clamp(seats, 2, GameState.CommanderSeats));

    public GameState SetNames(int match, string? player1, string? player2) => !Valid(match) ? Snapshot() : Change(s =>
    {
        s.Matches[match].Players[0].Name = GameState.Text(player1, GameState.DefaultName(0));
        s.Matches[match].Players[1].Name = GameState.Text(player2, GameState.DefaultName(1));
    });

    public GameState SetName(int match, int player, string? name) => !Valid(match) ? Snapshot() : Change(s =>
        s.Matches[match].Players[Seat(player)].Name = GameState.Text(name, GameState.DefaultName(Seat(player))));

    public GameState SetTitle(int match, string? title) => !Valid(match) ? Snapshot() : Change(s =>
        s.Matches[match].Title = GameState.Text(title, GameState.DefaultTitle(match)));

    public GameState SetHidden(int match, bool hidden) => !Valid(match) ? Snapshot() : Change(s =>
        s.Matches[match].Hidden = hidden);

    public GameState SetHidden(IEnumerable<int> matches, bool hidden) => Change(s =>
    {
        foreach (int m in matches) if (Valid(m)) s.Matches[m].Hidden = hidden;
    });

    public GameState ShowAll() => Change(s => { foreach (var m in s.Matches) m.Hidden = false; });

    private static void ResetTable(MatchState match, int life)
    {
        foreach (var p in match.Players)
        {
            p.Life = life;
            Array.Clear(p.CommanderDamage);
        }
    }

    /// <summary>Every player of these matches back to the starting life of the game being played.</summary>
    public GameState ResetLife(IEnumerable<int> matches) => Change(s =>
    {
        int life = GameState.StartingLife(s.LifeMode);
        foreach (int m in matches) if (Valid(m)) ResetTable(s.Matches[m], life);
    });

    public GameState ResetLife(int match) => ResetLife(new[] { match });

    /// <summary>Which game is played. Changing it sets every match to the new starting life.</summary>
    public GameState SetLifeMode(string mode)
    {
        if (!GameState.IsLifeMode(mode)) return Snapshot();
        lock (_gate)
        {
            if (_state.LifeMode == mode) return _state.Clone();
            // Tournament tables seat two: Commander and the team games have to wait until the tournament is over.
            if (_state.Tournament != null && !GameState.IsDuel(mode)) return _state.Clone();
        }
        return Change(s =>
        {
            s.LifeMode = mode;
            int life = GameState.StartingLife(mode);
            foreach (var m in s.Matches) ResetTable(m, life);
        });
    }

    /// <summary>Titles, names, life and hidden matches back to how a new install starts; the game being played stays.</summary>
    public GameState ResetEverything() => Change(s =>
    {
        int life = GameState.StartingLife(s.LifeMode);
        for (int i = 0; i < GameState.MatchCount; i++)
        {
            var m = s.Matches[i];
            m.Title = GameState.DefaultTitle(i); m.Hidden = false; m.Seats = GameState.CommanderSeats;
            for (int p = 0; p < GameState.MaxSeats; p++) m.Players[p].Name = GameState.DefaultName(p);
            ResetTable(m, life);
        }
        s.Tournament = null;
    });

    /// <summary>Take over titles, hidden flags and the first two players of every match (what earlier browser pages post).</summary>
    public GameState Replace(JsonElement payload)
    {
        var next = GameState.FromJson(payload);
        return Change(s =>
        {
            if (s.Tournament == null || GameState.IsDuel(next.LifeMode)) s.LifeMode = next.LifeMode;
            for (int i = 0; i < GameState.MatchCount; i++)
            {
                var from = next.Matches[i]; var to = s.Matches[i];
                to.Title = from.Title; to.Hidden = from.Hidden;
                for (int p = 0; p < 2; p++) { to.Players[p].Name = from.Players[p].Name; to.Players[p].Life = from.Players[p].Life; }
            }
        });
    }

    // ---------------------------------------------------------------- tournament

    /// <summary>
    /// Starts a tournament and seats round one: each pairing gets a table with the players' names and fresh life
    /// totals, and the tables not in use are hidden. Returns why it could not start, or null.
    /// </summary>
    public string? StartTournament(string? name, IEnumerable<string> players, string format, int swissRounds, int topCut, bool keepOrder)
    {
        string? problem = null;
        Change(s =>
        {
            if (!GameState.IsDuel(s.LifeMode))
            {
                problem = "Tournaments are for two-player Magic or Yu-Gi-Oh. Switch the game first.";
                return;
            }
            var t = Tournament.Create(name, players, format, swissRounds, topCut, keepOrder, _random, out problem);
            if (t == null) return;
            s.Tournament = t;
            SeatRound(s);
        });
        return problem;
    }

    public GameState ReportResult(int pairing, int wins1, int wins2, int draws) => Change(s => s.Tournament?.Report(pairing, wins1, wins2, draws));

    public GameState ClearResult(int pairing) => Change(s => s.Tournament?.ClearResult(pairing));

    public GameState DropPlayer(int id, bool dropped) => Change(s => s.Tournament?.Drop(id, dropped));

    /// <summary>The next round, the top cut or the end, once every result of this round is in.</summary>
    public GameState AdvanceTournament() => Change(s =>
    {
        if (s.Tournament != null && s.Tournament.Advance(_random)) SeatRound(s);
    });

    /// <summary>Forgets the tournament. The tables keep the names and life totals they have.</summary>
    public GameState EndTournament() => Change(s => s.Tournament = null);

    private static void SeatRound(GameState s)
    {
        var t = s.Tournament;
        var round = t?.CurrentRound;
        if (t == null || round == null) return;     // finished: the last tables stay as they are
        int life = GameState.StartingLife(s.LifeMode);
        foreach (var m in s.Matches) m.Hidden = true;
        foreach (var p in round.Pairings.Where(p => !p.IsBye && p.Table >= 1 && p.Table <= GameState.MatchCount))
        {
            var m = s.Matches[p.Table - 1];
            m.Hidden = false;
            m.Title = t.Phase == Tournament.PhaseBracket
                ? Tournament.BracketRoundName(round.Pairings.Count)
                : "Round " + t.Rounds.Count.ToString(CultureInfo.InvariantCulture);
            m.Players[0].Name = t.NameOf(p.P1);
            m.Players[1].Name = t.NameOf(p.P2);
            ResetTable(m, life);
        }
    }
}
