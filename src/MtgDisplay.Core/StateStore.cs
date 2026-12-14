using System.Text.Json;

namespace MtgDisplay.Core;

/// <summary>
/// The one copy of the matches. Phones (through <see cref="WebServer"/>), the operator window and the scoreboard all
/// change and read it here; every change is saved at once and announced with <see cref="Changed"/>.
/// </summary>
public sealed class StateStore
{
    private readonly object _gate = new();
    private readonly string? _file;
    private GameState _state;

    /// <summary>Raised after every change, on the thread that made it (a phone request or the UI).</summary>
    public event Action? Changed;

    /// <summary>The save folder: %LOCALAPPDATA%\MTG_Display, the same one the earlier versions used.</summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MTG_Display");

    /// <param name="folder">Where state.json lives; null keeps the matches in memory only (tests).</param>
    public StateStore(string? folder)
    {
        _file = folder == null ? null : Path.Combine(folder, "state.json");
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
            File.WriteAllBytes(tmp, _state.ToJsonBytes(indented: true));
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
    private static int Seat(int player) => player == 2 ? 1 : 0;   // players are 1 and 2; anything else is player 1

    public GameState Adjust(int match, int player, int delta) => !Valid(match) ? Snapshot() : Change(s =>
    {
        var p = s.Matches[match].Players[Seat(player)];
        p.Life = GameState.Clamp((long)p.Life + delta);
    });

    public GameState SetLife(int match, int player, int life) => !Valid(match) ? Snapshot() : Change(s =>
        s.Matches[match].Players[Seat(player)].Life = life);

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

    /// <summary>Both life totals of these matches back to the starting life of the game being played.</summary>
    public GameState ResetLife(IEnumerable<int> matches) => Change(s =>
    {
        int life = GameState.StartingLife(s.LifeMode);
        foreach (int m in matches)
            if (Valid(m)) { s.Matches[m].Players[0].Life = life; s.Matches[m].Players[1].Life = life; }
    });

    public GameState ResetLife(int match) => ResetLife(new[] { match });

    /// <summary>Magic or Yu-Gi-Oh. Changing it sets every match to the new starting life.</summary>
    public GameState SetLifeMode(string mode)
    {
        if (!GameState.IsLifeMode(mode)) return Snapshot();
        lock (_gate) if (_state.LifeMode == mode) return _state.Clone();
        return Change(s =>
        {
            s.LifeMode = mode;
            int life = GameState.StartingLife(mode);
            foreach (var m in s.Matches) { m.Players[0].Life = life; m.Players[1].Life = life; }
        });
    }

    /// <summary>Titles, names, life and hidden matches back to how a new install starts; the game being played stays.</summary>
    public GameState ResetEverything() => Change(s =>
    {
        int life = GameState.StartingLife(s.LifeMode);
        for (int i = 0; i < GameState.MatchCount; i++)
        {
            var fresh = GameState.DefaultMatch(i, life);
            var m = s.Matches[i];
            m.Title = fresh.Title; m.Hidden = false;
            for (int p = 0; p < 2; p++) { m.Players[p].Name = fresh.Players[p].Name; m.Players[p].Life = life; }
        }
    });

    /// <summary>Take over a whole state (the browser scoreboard posts its copy after an edit there).</summary>
    public GameState Replace(JsonElement payload)
    {
        var next = GameState.FromJson(payload);
        return Change(s =>
        {
            s.LifeMode = next.LifeMode;
            for (int i = 0; i < GameState.MatchCount; i++)
            {
                var from = next.Matches[i]; var to = s.Matches[i];
                to.Title = from.Title; to.Hidden = from.Hidden;
                for (int p = 0; p < 2; p++) { to.Players[p].Name = from.Players[p].Name; to.Players[p].Life = from.Players[p].Life; }
            }
        });
    }
}
