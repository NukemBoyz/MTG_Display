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

    /// <summary>Seconds between automatic page changes; 0 is off.</summary>
    public int CycleSeconds { get; private set; }

    /// <summary>Raised on the window thread after matches, page or auto cycle changed.</summary>
    public event Action? Updated;

    public AppModel(StateStore store, string lanIp, int port)
    {
        Store = store;
        LanIp = lanIp;
        Port = port;
        State = store.Snapshot();
        _cycle.Tick += (_, _) => NextPage();
        store.Changed += () =>
        {
            if (Interlocked.Exchange(ref _refreshQueued, 1) == 0) _ui.BeginInvoke(Refresh);
        };
    }

    private void Refresh()
    {
        Interlocked.Exchange(ref _refreshQueued, 0);
        State = Store.Snapshot();
        Page = Paging.ClampPage(State, Page);
        Updated?.Invoke();
    }

    public int PageCount => Paging.PageCount(State);
    public List<int> PageMatches => Paging.PageIndexes(State, Page);

    public void SetPage(int page)
    {
        int count = PageCount;
        Page = ((page % count) + count) % count;
        if (_cycle.IsEnabled) { _cycle.Stop(); _cycle.Start(); }   // a manual change gives the new page its full time
        Updated?.Invoke();
    }

    public void NextPage() => SetPage(Page + 1);
    public void PreviousPage() => SetPage(Page - 1);

    public void SetCycle(int seconds)
    {
        CycleSeconds = Math.Max(0, seconds);
        _cycle.Stop();
        if (CycleSeconds > 0)
        {
            _cycle.Interval = TimeSpan.FromSeconds(CycleSeconds);
            _cycle.Start();
        }
        Updated?.Invoke();
    }

    public string PlayerUrl(int match, int player) => $"{Origin}/match/{match + 1}/player/{player}";

    /// <summary>Small and big life steps for the game being played: 1 and 5 for Magic, 100 and 1000 for Yu-Gi-Oh.</summary>
    public (int Small, int Big) Steps => State.LifeMode == GameState.YuGiOh ? (100, 1000) : (1, 5);

    /// <summary>Red at half the starting life or less, green at one and a half times or more.</summary>
    public static Brush LifeBrush(int life, string mode, Brush normal)
    {
        int start = GameState.StartingLife(mode);
        if (life * 2 <= start) return Low;
        if (life * 2 >= start * 3) return High;
        return normal;
    }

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

    public void Update(MatchState match, bool onPage)
    {
        Names = $"{match.Players[0].Name}  vs  {match.Players[1].Name}";
        string title = GameState.IsDefaultTitle(match.Title, Index) ? $"Match {Index + 1}" : match.Title;
        Sub = match.Hidden ? title + "  ·  hidden" : onPage ? title + "  ·  on screen now" : title;
        Life = $"{match.Players[0].Life} – {match.Players[1].Life}";
        Shown = !match.Hidden;
        OnPage = onPage;
        Toggle = match.Hidden ? "Show" : "Hide";
    }
}
