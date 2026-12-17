using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Threading;
using MtgDisplay.Core;

namespace MtgDisplay.App;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>The five match colours, in the order the scoreboard has always used them.</summary>
public static class MatchColors
{
    private static readonly (Color Accent, Color Qr)[] Themes =
    {
        (Color.FromRgb(0x4C, 0x8D, 0xFF), Color.FromRgb(14, 58, 138)),    // blue
        (Color.FromRgb(0xFF, 0x5B, 0x66), Color.FromRgb(139, 19, 35)),    // red
        (Color.FromRgb(0x39, 0xC3, 0x6C), Color.FromRgb(20, 104, 58)),    // green
        (Color.FromRgb(0xFF, 0x9A, 0x3D), Color.FromRgb(155, 72, 0)),     // orange
        (Color.FromRgb(0xA7, 0x7B, 0xFF), Color.FromRgb(78, 29, 115)),    // purple
    };
    private static readonly Brush[] Brushes = Themes.Select(t => Frozen(t.Accent)).ToArray();

    public static Color Accent(int match) => Themes[match % Themes.Length].Accent;
    public static Color Qr(int match) => Themes[match % Themes.Length].Qr;
    public static Brush AccentBrush(int match) => Brushes[match % Brushes.Length];

    /// <summary>Team games: the first team (top of the scoreboard) is blue, the second (bottom) red.</summary>
    public static Color TeamColor(int team) => Themes[team == 2 ? 1 : 0].Accent;
    public static Color TeamQr(int team) => Themes[team == 2 ? 1 : 0].Qr;
    public static Brush TeamBrush(int team) => Brushes[team == 2 ? 1 : 0];

    public static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// What both windows share: the latest copy of the matches, the page the scoreboard is on and the auto cycle.
/// Phones change the matches on other threads; this brings every change onto the window thread.
/// </summary>
public sealed class AppModel
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _cycle = new();
    private int _refreshQueued;

    public StateStore Store { get; }
    public GameState State { get; private set; }
    public string LanIp { get; }
    public int Port { get; }
    public string Origin => $"http://{LanIp}:{Port}";

    /// <summary>The scoreboard page being shown, from 0.</summary>
    public int Page { get; private set; }

    /// <summary>Seconds between automatic changes of what the scoreboard shows; 0 is off.</summary>
    public int CycleSeconds { get; private set; }

    /// <summary>What the automatic change goes through: the pages of life counters, the tournament and the rules sheet.</summary>
    public bool CyclePages { get; private set; } = true;
    public bool CycleTournament { get; private set; } = true;
    public bool CycleRules { get; private set; } = true;

    /// <summary>What the scoreboard shows: life counters, the tournament or a rules sheet.</summary>
    public string View { get; private set; } = DisplaySnapshot.Life;

    /// <summary>The rules sheet picked in the Rules tab ("mtg", "commander", "yugioh").</summary>
    public string RulesSheet { get; private set; }

    /// <summary>Where "Back" goes from the rules: the view that was showing before them.</summary>
    public string ViewBeforeRules { get; private set; } = DisplaySnapshot.Life;

    /// <summary>The same choices, where the web server reads them for the web-page scoreboard.</summary>
    public DisplayState Display { get; }

    /// <summary>Raised on the window thread after matches, tournament, view, page or auto cycle changed.</summary>
    public event Action? Updated;

    public AppModel(StateStore store, string lanIp, int port, DisplayState? display = null)
    {
        Display = display ?? new DisplayState();
        Store = store;
        LanIp = lanIp;
        Port = port;
        State = store.Snapshot();
        RulesSheet = Rules.SheetFor(State.LifeMode);
        Publish();
        _cycle.Tick += (_, _) => CycleStep();
        void Queue() { if (Interlocked.Exchange(ref _refreshQueued, 1) == 0) _ui.BeginInvoke(Refresh); }
        store.Changed += Queue;
        store.Locks.Changed += Queue;      // a phone took a seat or one was freed
    }

    private void Refresh()
    {
        Interlocked.Exchange(ref _refreshQueued, 0);
        State = Store.Snapshot();
        Page = Paging.ClampPage(State, Page);
        if (State.Tournament == null)       // ended: nothing to show there any more
        {
            if (View == DisplaySnapshot.Tournament) View = DisplaySnapshot.Life;
            ViewBeforeRules = DisplaySnapshot.Life;
        }
        Changed();
    }

    private void Publish() => Display.Current = new DisplaySnapshot(View, RulesSheet, Page, CycleSeconds);

    private void Changed()
    {
        Publish();
        Updated?.Invoke();
    }

    /// <summary>Switches the scoreboard between life counters, the tournament and the rules.</summary>
    public void SetView(string view)
    {
        if (view == DisplaySnapshot.Tournament && State.Tournament == null) view = DisplaySnapshot.Life;
        if (view == DisplaySnapshot.RulesView && View != DisplaySnapshot.RulesView) ViewBeforeRules = View;
        View = view is DisplaySnapshot.Tournament or DisplaySnapshot.RulesView ? view : DisplaySnapshot.Life;
        RestartCycle();
        Changed();
    }

    /// <summary>Picks a rules sheet; the scoreboard changes with it when it is showing rules.</summary>
    public void PickRules(string sheet)
    {
        RulesSheet = Rules.Sheet(sheet)?.Id ?? RulesSheet;
        Changed();
    }

    /// <summary>From the rules back to what was on the scoreboard before them.</summary>
    public void BackFromRules() => SetView(ViewBeforeRules);

    public int PageCount => Paging.PageCount(State);
    public List<int> PageMatches => Paging.PageIndexes(State, Page);

    public void SetPage(int page)
    {
        int count = PageCount;
        Page = ((page % count) + count) % count;
        RestartCycle();
        Changed();
    }

    public void NextPage() => SetPage(Page + 1);
    public void PreviousPage() => SetPage(Page - 1);

    /// <summary>A change made by hand gives what is now on the screen its full time.</summary>
    private void RestartCycle()
    {
        if (_cycle.IsEnabled) { _cycle.Stop(); _cycle.Start(); }
    }

    /// <summary>Leaves the pages of life counters, the tournament or the rules out of the automatic change, or puts them back.</summary>
    public void SetCycleStops(bool pages, bool tournament, bool rules)
    {
        CyclePages = pages; CycleTournament = tournament; CycleRules = rules;
        // Leaving out what is on the screen right now moves on to the next thing straight away.
        if (CycleSeconds > 0 && !CycleStops().Any(s => s.View == View))
        {
            CycleStep();
            RestartCycle();
        }
        Changed();
    }

    /// <summary>
    /// Everything the automatic change shows, in order: each page of life counters, then the tournament when one is
    /// running, then the rules sheet that is picked. Whatever the operator left out is not in the list.
    /// </summary>
    public List<(string View, int Page)> CycleStops()
    {
        var stops = new List<(string, int)>();
        if (CyclePages && Paging.Visible(State).Count > 0)
            for (int page = 0; page < PageCount; page++) stops.Add((DisplaySnapshot.Life, page));
        if (CycleTournament && State.Tournament != null) stops.Add((DisplaySnapshot.Tournament, Page));
        if (CycleRules) stops.Add((DisplaySnapshot.RulesView, Page));
        return stops;
    }

    /// <summary>
    /// One step of the automatic change: on to the next thing in the list, and round again after the last. When what
    /// is on the screen is not in the list (the operator left it out, or put it there by hand), the next thing after
    /// its place in the order is shown.
    /// </summary>
    public void CycleStep()
    {
        var stops = CycleStops();
        if (stops.Count == 0) return;
        // Where each view stands in the order: the pages of life counters, then the tournament, then the rules.
        int Place(string view, int page) => view == DisplaySnapshot.Life ? page : view == DisplaySnapshot.Tournament ? int.MaxValue - 1 : int.MaxValue;
        int here = Place(View, Page);
        int at = stops.FindIndex(s => Place(s.View, s.Page) > here);
        var next = stops[Math.Max(at, 0)];
        if (next.View == View && (View != DisplaySnapshot.Life || next.Page == Page)) return;      // the only thing in the list is already showing
        if (next.View == DisplaySnapshot.RulesView && View != DisplaySnapshot.RulesView) ViewBeforeRules = View;
        View = next.View;
        if (next.View == DisplaySnapshot.Life) Page = next.Page;
        Changed();
    }

    public void SetCycle(int seconds)
    {
        CycleSeconds = Math.Max(0, seconds);
        _cycle.Stop();
        if (CycleSeconds > 0)
        {
            _cycle.Interval = TimeSpan.FromSeconds(CycleSeconds);
            _cycle.Start();
        }
        Changed();
    }

    public string PlayerUrl(int match, int player) => $"{Origin}/match/{match + 1}/player/{player}";

    /// <summary>Small and big life steps for the game being played: 1 and 5 for Magic and Commander, 100 and 1000 for Yu-Gi-Oh.</summary>
    public (int Small, int Big) Steps => State.LifeMode == GameState.YuGiOh ? (100, 1000) : (1, 5);

    /// <summary>Red at half the starting life or less, green at one and a half times or more.</summary>
    public static Brush LifeBrush(int life, string mode, Brush normal)
    {
        int start = GameState.StartingLife(mode);
        if (life * 2 <= start) return Low;
        if (life * 2 >= start * 3) return High;
        return normal;
    }

    /// <summary>The colour of a life total that is low, and of commander damage that is lethal.</summary>
    public static Brush LowBrush => Low;

    private static readonly Brush Low = MatchColors.Frozen(Color.FromRgb(0xFF, 0x5C, 0x5C));
    private static readonly Brush High = MatchColors.Frozen(Color.FromRgb(0x3D, 0xDC, 0x84));
}

/// <summary>One line of the operator's match list.</summary>
public sealed class MatchRow : Observable
{
    private string _names = "", _sub = "", _life = "", _toggle = "";
    private bool _shown = true, _onPage;

    public int Index { get; }
    public string Number { get; }
    public Brush Accent { get; }
    public string Names { get => _names; private set => Set(ref _names, value); }
    public string Sub { get => _sub; private set => Set(ref _sub, value); }
    public string Life { get => _life; private set => Set(ref _life, value); }
    public bool Shown { get => _shown; private set => Set(ref _shown, value); }
    public bool OnPage { get => _onPage; private set => Set(ref _onPage, value); }
    public string Toggle { get => _toggle; private set => Set(ref _toggle, value); }

    public MatchRow(int index)
    {
        Index = index;
        Number = (index + 1).ToString();
        Accent = MatchColors.AccentBrush(index);
    }

    public void Update(GameState state, bool onPage)
    {
        var match = state.Matches[Index];
        var players = match.Players.Take(state.SeatsAt(Index)).ToList();
        string lives;
        if (state.LifeMode == GameState.Giant)
        {
            // Two teams of two with one life total each.
            Names = $"{players[0].Name} & {players[1].Name}  vs  {players[2].Name} & {players[3].Name}";
            lives = $"{players[0].Life} – {players[2].Life}";
        }
        else if (state.LifeMode == GameState.Kings)
        {
            // A team goes by its king.
            Names = $"King {players[0].Name}  vs  King {players[3].Name}";
            lives = $"{players[0].Life} – {players[3].Life}";
        }
        else
        {
            Names = string.Join(players.Count > 2 ? "  ·  " : "  vs  ", players.Select(p => p.Name));
            lives = string.Join(" – ", players.Select(p => p.Life));
        }
        string title = GameState.IsDefaultTitle(match.Title, Index) ? $"Match {Index + 1}" : match.Title;
        Sub = match.Hidden ? title + "  ·  hidden" : onPage ? title + "  ·  on screen now" : title;
        Life = lives;
        Shown = !match.Hidden;
        OnPage = onPage;
        Toggle = match.Hidden ? "Show" : "Hide";
    }
}
