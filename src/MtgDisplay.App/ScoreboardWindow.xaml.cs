using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MtgDisplay.Core;

namespace MtgDisplay.App;

/// <summary>One player on a scoreboard card.</summary>
public sealed class PlayerCard : Observable
{
    private string _name = "", _life = "", _detail = "";
    private Brush _lifeBrush = Brushes.White, _accent = Brushes.White;
    private ImageSource? _qr;
    private double _opacity = 1, _qrSize = 132, _deltaSize = 50;
    private Visibility _detailVisibility = Visibility.Collapsed;
    private string _delta = "";
    private Brush _deltaBrush = Brushes.White;
    private long _deltaStamp;
    private (string Mode, int Match, int Seat) _seen;
    private int _seenLife, _change;
    private bool _tracking;
    private string _role = "";
    private Brush _roleBrush = Brushes.White, _statusBrush = Brushes.White, _edge = Brushes.Transparent;
    private Thickness _edgeThickness;
    private double _lifeHeight = 150;

    /// <summary>Team games: "♛ KING" or "LORD", the colour of the tile's edge (the team's), and how tall the life total may be.</summary>
    public string Role { get => _role; set => Set(ref _role, value); }
    public Brush RoleBrush { get => _roleBrush; set => Set(ref _roleBrush, value); }
    public Brush StatusBrush { get => _statusBrush; set => Set(ref _statusBrush, value); }
    public Brush Edge { get => _edge; set => Set(ref _edge, value); }
    public Thickness EdgeThickness { get => _edgeThickness; set => Set(ref _edgeThickness, value); }
    public double LifeHeight { get => _lifeHeight; set => Set(ref _lifeHeight, value); }

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Life { get => _life; set => Set(ref _life, value); }
    public Brush LifeBrush { get => _lifeBrush; set => Set(ref _lifeBrush, value); }
    public Brush Accent { get => _accent; set => Set(ref _accent, value); }
    public ImageSource? Qr { get => _qr; set => Set(ref _qr, value); }

    /// <summary>Commander: the commander damage taken, or "OUT". Kings: whether the king is shielded, out or has won.</summary>
    public string Detail { get => _detail; set => Set(ref _detail, value); }
    public Visibility DetailVisibility { get => _detailVisibility; set => Set(ref _detailVisibility, value); }
    public double Opacity { get => _opacity; set => Set(ref _opacity, value); }
    public double QrSize { get => _qrSize; set => Set(ref _qrSize, value); }

    /// <summary>Collapsed when the operator has taken the QR codes off the scoreboard.</summary>
    public Visibility QrVisibility { get => _qrVisibility; set => Set(ref _qrVisibility, value); }
    private Visibility _qrVisibility = Visibility.Visible;

    /// <summary>The change that has just been made to the life total ("+3", "−5"), shown beside it for a moment.</summary>
    public string Delta { get => _delta; private set => Set(ref _delta, value); }
    public Brush DeltaBrush { get => _deltaBrush; private set => Set(ref _deltaBrush, value); }
    public double DeltaSize { get => _deltaSize; set => Set(ref _deltaSize, value); }

    /// <summary>When <see cref="Delta"/> was last set (Environment.TickCount64); 0 before the first change.</summary>
    public long DeltaStamp { get => _deltaStamp; private set => Set(ref _deltaStamp, value); }

    /// <summary>How long changes that follow each other count as one: −1, −1, −1 in a row reads "−3".</summary>
    public const int DeltaWindowMs = 2600;

    /// <summary>
    /// Notes the life total this card is showing. When the same seat's total has changed since the last look, the
    /// difference becomes <see cref="Delta"/>; a card that has moved on to another table or game starts afresh.
    /// </summary>
    public void Track(string mode, int match, int seat, int life, Brush gain, Brush loss)
    {
        var key = (mode, match, seat);
        if (_tracking && key == _seen && life != _seenLife)
        {
            long now = Environment.TickCount64;
            _change = now - _deltaStamp < DeltaWindowMs ? _change + life - _seenLife : life - _seenLife;
            Delta = _change == 0 ? "±0" : (_change > 0 ? "+" : "−") + Math.Abs(_change).ToString(CultureInfo.InvariantCulture);
            DeltaBrush = _change >= 0 ? gain : loss;
            DeltaStamp = now > _deltaStamp ? now : _deltaStamp + 1;
        }
        _seen = key; _seenLife = life; _tracking = true;
    }
}

/// <summary>The chip a life change is shown in: it pops up when <see cref="Stamp"/> changes and fades out again by itself.</summary>
public sealed class DeltaFlash : Border
{
    public static readonly DependencyProperty StampProperty = DependencyProperty.Register(nameof(Stamp), typeof(long), typeof(DeltaFlash),
        new PropertyMetadata(0L, (d, e) => ((DeltaFlash)d).Flash((long)e.NewValue)));

    private readonly ScaleTransform _scale = new(1, 1);

    public DeltaFlash()
    {
        RenderTransformOrigin = new Point(1, 0);
        RenderTransform = _scale;
    }

    public long Stamp { get => (long)GetValue(StampProperty); set => SetValue(StampProperty, value); }

    private void Flash(long stamp)
    {
        // A card drawn again later (another page, another game) carries an old change: that one is not shown again.
        if (stamp == 0 || Environment.TickCount64 - stamp > 1500) return;
        var show = new DoubleAnimationUsingKeyFrames();
        show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(PlayerCard.DeltaWindowMs))));
        show.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(PlayerCard.DeltaWindowMs + 600))));
        BeginAnimation(OpacityProperty, show);
        var pop = new DoubleAnimation(1.45, 1, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }
}

/// <summary>One table on the scoreboard.</summary>
public sealed class MatchCard : Observable
{
    private string _title = "";
    private double _width = 357;
    private Brush _stripe = Brushes.Transparent, _band = Brushes.Transparent, _middleBrush = Brushes.White;
    private string _middle = "";

    /// <summary>The words on the line between the two sides of a table: "VS", "FRONT LINE", or who has won.</summary>
    public string Middle { get => _middle; set => Set(ref _middle, value); }
    public Brush MiddleBrush { get => _middleBrush; set => Set(ref _middleBrush, value); }

    public string Title { get => _title; set => Set(ref _title, value); }
    public double Width { get => _width; set => Set(ref _width, value); }
    /// <summary>The table's colour: a line along the top of the card and a wash behind its title.</summary>
    public Brush Stripe { get => _stripe; set => Set(ref _stripe, value); }
    public Brush Band { get => _band; set => Set(ref _band, value); }
    public ObservableCollection<PlayerCard> Players { get; } = new();
    public PlayerCard Player1 => Players[0];
    public PlayerCard Player2 => Players[1];
}

/// <summary>
/// The screen the room looks at. It shows one of three things, chosen in the operator window: the life counters
/// (names, life totals and the QR codes for the phones), the tournament (pairings and standings, or the bracket) or a
/// rules sheet. It only shows; everything is changed from the operator window or the phones.
/// </summary>
public partial class ScoreboardWindow : Window
{
    private static readonly Brush NormalLife = MatchColors.Frozen(Color.FromRgb(0xEF, 0xE3, 0xC7));
    private static readonly Dictionary<string, ImageSource?> Backdrops = new();

    private readonly AppModel _model;
    private readonly ObservableCollection<MatchCard> _cards = new();
    private readonly Brush _text, _muted, _title, _accent, _line, _card, _border;
    private readonly FontFamily _boardFont;
    private WindowState _stateBefore = WindowState.Normal;
    private string? _tournamentDrawn, _rulesDrawn, _pageDrawn, _pipsDrawn;

    public bool IsFullScreen { get; private set; }
    public event Action? FullScreenChanged;

    public ScoreboardWindow(AppModel model)
    {
        _model = model;
        InitializeComponent();
        WindowTools.DarkTitleBar(this);
        _text = (Brush)FindResource("BoardText"); _muted = (Brush)FindResource("BoardMuted"); _title = (Brush)FindResource("BoardTitle");
        _accent = (Brush)FindResource("BoardAccent"); _line = (Brush)FindResource("BoardLine"); _card = (Brush)FindResource("BoardCard");
        _border = (Brush)FindResource("BoardBorder"); _boardFont = (FontFamily)FindResource("BoardFont");
        Cards.ItemsSource = _cards;
        VersionText.Text = "MTG Display " + AppInfo.Version;
        model.Updated += Render;
        Closed += (_, _) => model.Updated -= Render;
        MouseDoubleClick += (_, _) => ToggleFullScreen();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F11) ToggleFullScreen();
            else if (e.Key == Key.Escape && IsFullScreen) ToggleFullScreen();
            else if (e.Key is Key.Right or Key.PageDown or Key.Space) model.NextPage();
            else if (e.Key is Key.Left or Key.PageUp) model.PreviousPage();
            else if (e.Key == Key.L) model.SetView(DisplaySnapshot.Life);
            else if (e.Key == Key.T) model.SetView(DisplaySnapshot.Tournament);
            else if (e.Key == Key.R) model.SetView(DisplaySnapshot.RulesView);
        };
        Render();
    }

    /// <summary>Fills the monitor the window is on, without a title bar; again to go back.</summary>
    public void ToggleFullScreen()
    {
        if (!IsFullScreen)
        {
            _stateBefore = WindowState;
            WindowState = WindowState.Normal;      // a maximised window keeps its frame unless it is restored first
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            IsFullScreen = true;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBefore;
            IsFullScreen = false;
        }
        HintText.Text = IsFullScreen ? "" : "F11 or double-click for full screen";
        FullScreenChanged?.Invoke();
    }

    private void Render()
    {
        var state = _model.State;
        var t = state.Tournament;
        string view = _model.View == DisplaySnapshot.Tournament && t == null ? DisplaySnapshot.Life : _model.View;
        Backdrop.Source = BackdropFor(state.LifeMode);
        LifeView.Visibility = view == DisplaySnapshot.Life ? Visibility.Visible : Visibility.Collapsed;
        TournamentView.Visibility = view == DisplaySnapshot.Tournament ? Visibility.Visible : Visibility.Collapsed;
        RulesView.Visibility = view == DisplaySnapshot.RulesView ? Visibility.Visible : Visibility.Collapsed;

        string stage = t == null ? "" : t.Phase == Tournament.PhaseDone ? "CHAMPION: " + t.NameOf(t.Champion).ToUpperInvariant() : t.StageName.ToUpperInvariant();
        // The header says what is on the screen; the footer, how to join in (or the small print of a rules sheet).
        string head, note = "", foot = "";
        int pages = 0;
        if (view == DisplaySnapshot.RulesView)
        {
            var sheet = Rules.Sheet(_model.RulesSheet);
            head = sheet?.Title.ToUpperInvariant() ?? "";
            stage = "";
            foot = Rules.Note;
            if (sheet != null) DrawRules(sheet);
        }
        else if (view == DisplaySnapshot.Tournament && t != null)
        {
            head = t.Name.ToUpperInvariant();
            DrawTournament(t);
        }
        else
        {
            head = GameState.GameName(state.LifeMode).ToUpperInvariant();
            if (stage.Length == 0) note = LifeNote(state.LifeMode);
            pages = _model.PageCount;
            if (_model.PageMatches.Count > 0 && !state.HideCodes) foot = "Scan your code with your phone's camera to keep score from your seat";
            RenderLife(state);
        }
        HeadText.Text = head;
        StageText.Text = stage;
        StageText.Margin = new Thickness(head.Length == 0 ? 0 : 26, 0, 0, 0);
        NoteText.Text = note;
        FootText.Text = foot;
        PageText.Text = pages > 1 ? $"PAGE {_model.Page + 1} OF {pages}" : "";
        DrawPips(pages > 1 ? pages : 0, _model.Page);
    }

    /// <summary>What every player starts with, for the header beside the game's name.</summary>
    private static string LifeNote(string mode)
    {
        int life = GameState.StartingLife(mode);
        return mode == GameState.YuGiOh ? $"{life} LIFE POINTS" : mode == GameState.Giant ? $"{life} LIFE A TEAM" : $"{life} LIFE";
    }

    /// <summary>One short bar per page beside the page number, the page on show in gold.</summary>
    private void DrawPips(int pages, int page)
    {
        string now = $"{pages}:{page}";
        if (now == _pipsDrawn) return;
        _pipsDrawn = now;
        PagePips.Children.Clear();
        if (pages > 12) return;                                   // too many to read as bars: the number alone says it
        for (int i = 0; i < pages; i++)
        {
            PagePips.Children.Add(new Border
            {
                Width = i == page ? 46 : 26, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(4, 0, 4, 0),
                Background = i == page ? _accent : _line,
            });
        }
    }

    // ---------------------------------------------------------------- life counters

    private void RenderLife(GameState state)
    {
        var matches = _model.PageMatches;
        string mode = state.LifeMode;
        bool commander = mode == GameState.Commander, teams = GameState.IsTeamGame(mode);
        EmptyText.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        while (_cards.Count > matches.Count) _cards.RemoveAt(_cards.Count - 1);
        while (_cards.Count < matches.Count) _cards.Add(new MatchCard());
        // A full page fills the width; with fewer tables each one grows, up to a size that still reads as a card.
        double widest = mode == GameState.Kings ? 930 : mode == GameState.Giant ? 640 : commander ? 760 : 520;
        double width = Math.Min(widest, (1920 - 42) / Math.Max(1, matches.Count) - 18);
        for (int i = 0; i < matches.Count; i++)
        {
            int index = matches[i];
            var match = state.Matches[index];
            var card = _cards[i];
            int seats = state.SeatsAt(index);
            card.Width = width;
            card.Title = match.Title;
            card.Stripe = Stripes[index % Stripes.Length];
            card.Band = Bands[index % Bands.Length];
            while (card.Players.Count > seats) card.Players.RemoveAt(card.Players.Count - 1);
            while (card.Players.Count < seats) card.Players.Add(new PlayerCard());
            for (int seat = 0; seat < seats; seat++)
            {
                if (teams) FillTeam(card.Players[seat], state, index, seat);
                else Fill(card.Players[seat], state, index, seat, commander);
            }
            if (teams) FillMiddle(card, state, index);
            else { card.Middle = "VS"; card.MiddleBrush = _muted; }
        }
        // Each game has its own picture of a table: a duel, a Commander pod, a Giant's two heads a side, or kings behind their lords.
        var template = (DataTemplate)FindResource(mode == GameState.Kings ? "KingsCardTemplate" : mode == GameState.Giant ? "GiantCardTemplate"
            : commander ? "PodCardTemplate" : "CardTemplate");
        if (!ReferenceEquals(Cards.ItemTemplate, template)) Cards.ItemTemplate = template;

        // Another page (or another game) comes in with a short fade, so the change is seen and not just a jump.
        string page = $"{mode}:{_model.Page}";
        if (_pageDrawn != null && page != _pageDrawn)
            Cards.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        _pageDrawn = page;
    }

    private static readonly Brush Gain = MatchColors.Frozen(Color.FromRgb(0x3D, 0xDC, 0x84)), Loss = MatchColors.Frozen(Color.FromRgb(0xFF, 0x5C, 0x5C));

    /// <summary>A player of a team game: Two-Headed Giant (seats 1 and 2 against 3 and 4) or Kings (a king and two lords a side).</summary>
    private void FillTeam(PlayerCard card, GameState state, int match, int seat)
    {
        string mode = state.LifeMode;
        var player = state.Matches[match].Players[seat];
        int team = GameState.TeamOf(mode, seat), loser = state.LosingTeam(match);
        bool king = mode == GameState.Kings && GameState.IsKing(seat);
        bool isOut = state.IsOut(player), lost = loser == team, won = loser != 0 && !lost;
        bool open = king && !lost && !won && !state.KingProtected(match, team);
        card.Name = player.Name;
        card.Life = player.Life.ToString(CultureInfo.InvariantCulture);
        card.Track(mode, match, seat, player.Life, Gain, Loss);
        card.DeltaSize = mode == GameState.Kings ? 36 : 50;
        card.LifeBrush = AppModel.LifeBrush(player.Life, mode, NormalLife);
        card.Accent = card.Edge = MatchColors.TeamBrush(team);
        card.Qr = QrCode.Image(_model.PlayerUrl(match, seat + 1), MatchColors.TeamQr(team));
        card.QrSize = king ? 112 : 96;
        card.QrVisibility = state.HideCodes ? Visibility.Collapsed : Visibility.Visible;
        card.LifeHeight = king ? 164 : 126;
        card.EdgeThickness = new Thickness(king ? 4 : 2);
        card.Opacity = lost || isOut ? 0.35 : 1;
        card.Role = king ? "♛ KING" : mode == GameState.Kings ? "LORD" : "";
        card.RoleBrush = king ? _accent : MatchColors.TeamBrush(team);
        card.Detail = lost ? "DEFEATED" : isOut ? "OUT" : won && king ? "VICTORY"
            : open ? "OPEN TO ATTACK" : king ? "SHIELDED BY THE LORDS" : "";
        card.StatusBrush = open ? AppModel.LowBrush : won ? _accent : _muted;
        card.DetailVisibility = card.Detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FillMiddle(MatchCard card, GameState state, int match)
    {
        var players = state.Matches[match].Players;
        int loser = state.LosingTeam(match);
        bool kings = state.LifeMode == GameState.Kings;
        card.MiddleBrush = loser == 0 ? _muted : _accent;
        if (loser == 0) card.Middle = kings ? "⚔  FRONT LINE  ⚔" : "VS";
        else if (kings) card.Middle = $"♛  KING {players[loser == 1 ? 3 : 0].Name.ToUpperInvariant()} WINS  ♛";
        else card.Middle = (loser == 1 ? $"{players[2].Name} & {players[3].Name}" : $"{players[0].Name} & {players[1].Name}").ToUpperInvariant() + " WIN";
    }

    private void Fill(PlayerCard card, GameState state, int match, int seat, bool commander)
    {
        var player = state.Matches[match].Players[seat];
        card.Name = player.Name;
        card.Life = player.Life.ToString(CultureInfo.InvariantCulture);
        card.Track(state.LifeMode, match, seat, player.Life, Gain, Loss);
        card.DeltaSize = commander ? 42 : 50;
        card.LifeBrush = AppModel.LifeBrush(player.Life, state.LifeMode, NormalLife);
        card.Accent = MatchColors.AccentBrush(match);
        card.Qr = QrCode.Image(_model.PlayerUrl(match, seat + 1), MatchColors.Qr(match));
        card.QrVisibility = state.HideCodes ? Visibility.Collapsed : Visibility.Visible;
        if (!commander)
        {
            card.DetailVisibility = Visibility.Collapsed;
            card.QrSize = 132; card.Opacity = 1;
            return;
        }
        // Commander: four to a table, so the QR code is smaller and the damage taken from each commander is listed.
        bool isOut = state.IsOut(player);
        var taken = Enumerable.Range(0, state.SeatsAt(match)).Where(from => from != seat && player.CommanderDamage[from] > 0)
            .Select(from => $"{state.Matches[match].Players[from].Name} {player.CommanderDamage[from]}").ToList();
        card.Detail = isOut ? "OUT" : taken.Count == 0 ? "" : "Cmd damage\n" + string.Join("\n", taken);
        card.DetailVisibility = card.Detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        card.QrSize = 92; card.Opacity = isOut ? 0.4 : 1;
    }

    /// <summary>The table's colour running out to the right: strong for the line along the top, faint for the wash behind the title.</summary>
    private static Brush[] Fades(byte from, byte to) => Enumerable.Range(0, 5).Select(i =>
    {
        var color = MatchColors.Accent(i);
        var brush = new LinearGradientBrush(Color.FromArgb(from, color.R, color.G, color.B), Color.FromArgb(to, color.R, color.G, color.B), new Point(0, 0), new Point(0.92, 0));
        brush.Freeze();
        return (Brush)brush;
    }).ToArray();

    private static readonly Brush[] Stripes = Fades(255, 40), Bands = Fades(84, 0);

    // ---------------------------------------------------------------- tournament

    private const double AreaWidth = 1840, AreaHeight = 930;

    private void DrawTournament(Tournament t)
    {
        using var buffer = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(buffer)) t.Write(w);
        // The life totals are part of the picture: the matches being played show them beside the names.
        var state = _model.State;
        string now = Convert.ToBase64String(buffer.ToArray()) + "|" + state.LifeMode + "|" + string.Join(",", state.Matches.Select(m => m.Players[0].Life + "/" + m.Players[1].Life));
        if (now == _tournamentDrawn) return;
        _tournamentDrawn = now;
        TournamentView.Children.Clear();
        if (t.Bracket.Count > 0) DrawBracket(t);
        else DrawSwiss(t);
    }

    private TextBlock Words(string text, double size, Brush brush, bool bold = false, bool boardFont = false) => new()
    {
        Text = text, FontSize = size, Foreground = brush, FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
        FontFamily = boardFont ? _boardFont : new FontFamily("Segoe UI"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// The two life totals at a pairing's table while that match is being played. Nothing for a bye, a match whose
    /// result is in, or a match of an earlier round (its table has been dealt to someone else since).
    /// </summary>
    private (int One, int Two)? LifeAt(Tournament t, Pairing p)
    {
        if (p.Done || p.IsBye || p.Table < 1 || p.Table > GameState.MatchCount) return null;
        if (t.CurrentRound?.Pairings.Contains(p) != true) return null;
        var players = _model.State.Matches[p.Table - 1].Players;
        return (players[0].Life, players[1].Life);
    }

    /// <summary>A life total for the tournament views: a small heart, so it is not read as games won, and the number in its usual colours.</summary>
    private StackPanel LifeWords(int life, double size)
    {
        var both = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        both.Children.Add(new TextBlock
        {
            Text = "♥", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = size * 0.5, Foreground = _muted, Opacity = 0.8,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, size * 0.16, 0),
        });
        both.Children.Add(Words(life.ToString(CultureInfo.InvariantCulture), size, AppModel.LifeBrush(life, _model.State.LifeMode, _title), bold: true, boardFont: true));
        return both;
    }

    private Border Panel(double left, double width, double height, string heading, UIElement body)
    {
        var dock = new DockPanel();
        var head = Words(heading, 40, _title, bold: true, boardFont: true);
        head.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(body);
        var panel = new Border
        {
            Width = width, Height = height, CornerRadius = new CornerRadius(14), BorderBrush = _border, BorderThickness = new Thickness(2),
            Background = _card, Padding = new Thickness(28, 20, 28, 20), Child = dock,
        };
        Canvas.SetLeft(panel, left);
        TournamentView.Children.Add(panel);
        return panel;
    }

    private static Grid Row(double height, params double[] widths)
    {
        var row = new Grid { Height = height };
        foreach (double width in widths)
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width < 0 ? new GridLength(-width, GridUnitType.Star) : new GridLength(width) });
        return row;
    }

    private static void Put(Grid row, FrameworkElement element, int column, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        element.HorizontalAlignment = align;
        Grid.SetColumn(element, column);
        row.Children.Add(element);
    }

    /// <summary>The Swiss rounds: who plays whom at which table, and the standings so far.</summary>
    private void DrawSwiss(Tournament t)
    {
        const double chrome = 40 + 64;                       // a panel's padding and its heading
        const double available = AreaHeight - chrome, cutHeight = 34;
        var round = t.Rounds[^1];
        double rowHeight = Math.Min(92, available / Math.Max(1, round.Pairings.Count));
        double size = Math.Clamp(rowHeight * 0.5, 14, 44);
        // With matches under way the middle of a row holds both life totals, so it is wider (four digits in Yu-Gi-Oh).
        bool playing = round.Pairings.Any(p => LifeAt(t, p) != null);
        double middle = !playing ? size * 4.2 : size * (_model.State.LifeMode == GameState.YuGiOh ? 7.8 : 6.2);
        if (playing && round.Pairings.Any(p => !p.Done && p.Wins1 + p.Wins2 > 0)) middle += size * 1.3;      // room for "1 – 1" between the life totals
        var pairings = new StackPanel();
        foreach (var p in round.Pairings)
        {
            var row = Row(rowHeight, size * 4.6, -1, middle, -1);
            // The table as a small plate, the way the tables themselves are numbered.
            var plate = new Border
            {
                CornerRadius = new CornerRadius(size * 0.22), BorderBrush = _line, BorderThickness = new Thickness(2), Background = Plate,
                Padding = new Thickness(size * 0.34, 0, size * 0.34, size * 0.06), VerticalAlignment = VerticalAlignment.Center,
                Child = Words(p.IsBye ? "Bye" : $"Table {p.Table}", size * 0.7, _accent),
            };
            Put(row, plate, 0);
            Put(row, Words(t.NameOf(p.P1), size, p.Winner == p.P1 && !p.IsBye ? _accent : _text, bold: p.Winner == p.P1), 1, HorizontalAlignment.Right);
            if (LifeAt(t, p) is { } life)
            {
                // Being played: each player's life total beside their name, "v" between them.
                var lives = Row(rowHeight, -1, 1, -1);
                lives.ColumnDefinitions[1].Width = GridLength.Auto;
                // Between them "v", or the games won so far once the first game of the match is over.
                bool games = p.Wins1 + p.Wins2 > 0;
                var versus = Words(games ? $"{p.Wins1} – {p.Wins2}" : "v", size * 0.8, games ? _title : _muted, bold: games, boardFont: true);
                versus.Margin = new Thickness(size * 0.45, 0, size * 0.45, 0);
                Put(lives, LifeWords(life.One, size), 0, HorizontalAlignment.Right);
                Put(lives, versus, 1);
                Put(lives, LifeWords(life.Two, size), 2);
                Put(row, lives, 2, HorizontalAlignment.Stretch);
            }
            else
            {
                bool scored = p.Done || p.Wins1 + p.Wins2 > 0;
                Put(row, Words(p.IsBye ? "" : scored ? $"{p.Wins1} – {p.Wins2}" : "v", size, scored ? _title : _muted, bold: scored, boardFont: true), 2, HorizontalAlignment.Center);
            }
            Put(row, Words(p.IsBye ? "sits out this round" : t.NameOf(p.P2), p.IsBye ? size * 0.8 : size, p.IsBye ? _muted : p.Winner == p.P2 ? _accent : _text, bold: p.Winner == p.P2 && !p.IsBye), 3);
            pairings.Children.Add(new Border { BorderBrush = _line, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
        }

        var standings = t.Standings();
        int columns = standings.Count > 16 ? 2 : 1;
        int perColumn = (standings.Count + columns - 1) / columns;
        // While the Swiss rounds are on, a line under the last place that still makes the top cut.
        int cut = t.Phase == Tournament.PhaseSwiss && t.TopCut > 0 && standings.Count > t.TopCut ? t.TopCut : 0;
        double lineHeight = Math.Min(68, (available - (cut > 0 ? cutHeight : 0)) / Math.Max(1, perColumn));
        double small = Math.Clamp(lineHeight * 0.5, 13, columns == 2 ? 24 : 34);
        var table = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, VerticalAlignment = VerticalAlignment.Top };
        for (int c = 0; c < columns; c++)
        {
            var column = new StackPanel { Margin = new Thickness(c == 0 ? 0 : 18, 0, 0, 0) };
            for (int i = c * perColumn; i < Math.Min(standings.Count, (c + 1) * perColumn); i++)
            {
                var s = standings[i];
                var row = Row(lineHeight, small * 1.9, -1, small * 3.4, small * 2.6);
                row.Opacity = s.Dropped ? 0.45 : 1;
                Put(row, Words(s.Rank.ToString(CultureInfo.InvariantCulture), small, i < cut ? _accent : _muted, bold: i < cut, boardFont: true), 0);
                Put(row, Words(s.Name, small, _text), 1);
                Put(row, Words(s.Record, small, _muted), 2, HorizontalAlignment.Right);
                Put(row, Words(s.Points.ToString(CultureInfo.InvariantCulture), small, _title, bold: true, boardFont: true), 3, HorizontalAlignment.Right);
                column.Children.Add(new Border { BorderBrush = _line, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
                if (i != cut - 1) continue;
                var mark = Row(cutHeight, -1, 1, -1);
                mark.ColumnDefinitions[1].Width = GridLength.Auto;
                var words = Words($"TOP {cut} ADVANCE", 20, _accent, bold: true, boardFont: true);
                words.Margin = new Thickness(14, 0, 14, 0);
                Put(mark, new Rectangle { Height = 2, Fill = _accent, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center }, 0, HorizontalAlignment.Stretch);
                Put(mark, words, 1);
                Put(mark, new Rectangle { Height = 2, Fill = _accent, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center }, 2, HorizontalAlignment.Stretch);
                column.Children.Add(mark);
            }
            table.Children.Add(column);
        }

        // Both panels are as tall as the longer list needs, so a small tournament is not two half-empty boxes.
        double rows = Math.Max(round.Pairings.Count * (rowHeight + 1), perColumn * (lineHeight + 1) + (cut > 0 ? cutHeight : 0));
        double height = Math.Min(AreaHeight, rows + chrome + 22);
        Panel(0, 1070, height, t.Phase == Tournament.PhaseDone ? "FINAL ROUND" : $"ROUND {t.Rounds.Count} PAIRINGS", pairings);
        Panel(1100, 740, height, "STANDINGS  ·  POINTS", table);
    }

    private static readonly Brush Plate = MatchColors.Frozen(Color.FromArgb(0x59, 0, 0, 0));

    /// <summary>The knockout bracket: every round a column, winners moving right to the final.</summary>
    private void DrawBracket(Tournament t)
    {
        // How many matches each round has, up to the final: the rounds played so far, then the ones still to come.
        var counts = new List<int> { t.Bracket[0].Pairings.Count };
        while (counts[^1] > 1) counts.Add((counts[^1] + 1) / 2);
        int rounds = counts.Count;
        const double top = 52;
        double columnWidth = AreaWidth / rounds;
        double boxWidth = Math.Min(480, columnWidth - 70);
        double height = AreaHeight - top;

        double[] before = Array.Empty<double>();
        for (int r = 0; r < rounds; r++)
        {
            // The first round is spread evenly; after that a match sits halfway between the two that feed it.
            int count = counts[r];
            var feeders = r == 0 ? null : Tournament.Feeders(counts[r - 1], r - 1);
            var middles = new double[count];
            for (int i = 0; i < count; i++)
                middles[i] = feeders == null ? top + (i + 0.5) * height / count
                    : feeders[i].Second < 0 ? before[feeders[i].First] : (before[feeders[i].First] + before[feeders[i].Second]) / 2;
            double gap = count == 1 ? height : Enumerable.Range(1, count - 1).Min(i => middles[i] - middles[i - 1]);
            double boxHeight = Math.Clamp(gap - 10, 20, 132);
            double x = r * columnWidth + (rounds == 1 ? (columnWidth - boxWidth) / 2 : 4);
            int players = r < t.Bracket.Count ? Tournament.PlayersIn(t.Bracket[r]) : counts[r - 1];
            var label = Words(Tournament.BracketRoundName(count, plural: count > 1, players).ToUpperInvariant(), 30, _muted, bold: true, boardFont: true);
            Canvas.SetLeft(label, x); Canvas.SetTop(label, 0);
            TournamentView.Children.Add(label);

            for (int i = 0; i < count; i++)
            {
                var pairing = r < t.Bracket.Count && i < t.Bracket[r].Pairings.Count ? t.Bracket[r].Pairings[i] : null;
                var box = BracketBox(t, pairing, boxWidth, boxHeight);
                Canvas.SetLeft(box, x); Canvas.SetTop(box, middles[i] - boxHeight / 2);
                TournamentView.Children.Add(box);
                if (feeders == null) continue;
                // An elbow from each match that feeds this one.
                double left = x, right = (r - 1) * columnWidth + 4 + boxWidth, bend = (right + left) / 2;
                foreach (int from in new[] { feeders[i].First, feeders[i].Second })
                    if (from >= 0)
                        TournamentView.Children.Add(new Polyline
                        {
                            Stroke = _line, StrokeThickness = 3,
                            Points = new PointCollection { new(right, before[from]), new(bend, before[from]), new(bend, middles[i]), new(left, middles[i]) },
                        });
            }
            before = middles;
        }
    }

    private Border BracketBox(Tournament t, Pairing? p, double width, double height)
    {
        var box = new Border
        {
            Width = width, Height = height, CornerRadius = new CornerRadius(Math.Min(10, height / 4)), Background = _card,
            BorderBrush = p == null ? _line : _border, BorderThickness = new Thickness(2),
        };
        if (p == null || (p.P1 == 0 && p.P2 == 0)) return box;      // a match still to come
        var playing = LifeAt(t, p);

        if (height < 56)
        {
            // Many matches in the first round: one line each.
            double size = Math.Clamp(height * 0.5, 11, 22);
            string text = p.IsBye ? $"{t.NameOf(p.P1)}  –  bye" : p.Done ? $"{t.NameOf(p.P1)}  {p.Wins1}–{p.Wins2}  {t.NameOf(p.P2)}"
                : playing is { } now ? $"{t.NameOf(p.P1)}  ♥{now.One}  {(p.Wins1 + p.Wins2 > 0 ? $"{p.Wins1}–{p.Wins2}" : "v")}  ♥{now.Two}  {t.NameOf(p.P2)}"
                : p.Wins1 + p.Wins2 > 0 ? $"{t.NameOf(p.P1)}  {p.Wins1}–{p.Wins2}  {t.NameOf(p.P2)}" : $"{t.NameOf(p.P1)}  v  {t.NameOf(p.P2)}";
            var line = Words(text, size, _text);
            line.Margin = new Thickness(10, 0, 10, 0);
            box.Child = line;
            return box;
        }

        double font = Math.Clamp(height * 0.26, 15, 34);
        var rows = new Grid { Margin = new Thickness(16, 0, 16, 0) };
        rows.RowDefinitions.Add(new RowDefinition());
        rows.RowDefinitions.Add(new RowDefinition());
        void Line(int row, int id, int wins, int? life)
        {
            bool won = p.Winner == id && id != 0;
            var line = Row(double.NaN, -1, 1);
            line.ColumnDefinitions[1].Width = GridLength.Auto;
            Put(line, Words(id == 0 ? "bye" : t.NameOf(id), font, id == 0 ? _muted : won ? _accent : _text, bold: won), 0);
            // Beside the name: the games won once the result is in. While the match is being played, the life total,
            // and from the second game on the games won so far in front of it (best of three: 1 and 0, or 1 and 1).
            if (p.Done && !p.IsBye) Put(line, Words(wins.ToString(CultureInfo.InvariantCulture), font, won ? _accent : _muted, bold: true, boardFont: true), 1, HorizontalAlignment.Right);
            else if (life is int total)
            {
                var both = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (p.Wins1 + p.Wins2 > 0)
                {
                    var games = Words(wins.ToString(CultureInfo.InvariantCulture), font, wins > 0 ? _accent : _muted, bold: true, boardFont: true);
                    games.Margin = new Thickness(0, 0, font * 0.9, 0);
                    games.Tag = "games";
                    both.Children.Add(games);
                }
                both.Children.Add(LifeWords(total, font * 1.35));
                Put(line, both, 1, HorizontalAlignment.Right);
            }
            Grid.SetRow(line, row);
            rows.Children.Add(line);
        }
        Line(0, p.P1, p.Wins1, playing?.One);
        Line(1, p.P2, p.Wins2, playing?.Two);
        var divider = new Rectangle { Height = 1, Fill = _line, VerticalAlignment = VerticalAlignment.Bottom };
        rows.Children.Add(divider);
        box.Child = rows;
        return box;
    }

    // ---------------------------------------------------------------- rules

    private void DrawRules(RuleSheet sheet)
    {
        if (sheet.Id == _rulesDrawn) return;
        _rulesDrawn = sheet.Id;
        RulesSummary.Text = sheet.Summary;
        RulesBody.Children.Clear();
        foreach (var section in sheet.Sections)
        {
            var lines = new StackPanel();
            var heading = Words(section.Heading.ToUpperInvariant(), 38, _accent, bold: true, boardFont: true);
            heading.Margin = new Thickness(0, 0, 0, 10);
            lines.Children.Add(heading);
            foreach (string point in section.Points)
            {
                var row = Row(double.NaN, 30, -1);
                row.Margin = new Thickness(0, 0, 0, 10);
                var dot = Words("•", 25, _accent);
                dot.VerticalAlignment = VerticalAlignment.Top;
                Put(row, dot, 0);
                Put(row, new TextBlock { Text = point, FontFamily = new FontFamily("Segoe UI"), FontSize = 25, LineHeight = 33, Foreground = _text, TextWrapping = TextWrapping.Wrap }, 1);
                lines.Children.Add(row);
            }
            RulesBody.Children.Add(new Border
            {
                Margin = new Thickness(12), Padding = new Thickness(26, 18, 26, 12), CornerRadius = new CornerRadius(14),
                BorderBrush = _border, BorderThickness = new Thickness(2), Background = _card, Child = lines,
            });
        }
    }

    // ---------------------------------------------------------------- backdrop

    /// <summary>The backdrop for the game being played (the same pictures the phone pages use).</summary>
    private static ImageSource? BackdropFor(string mode)
    {
        string file = mode == GameState.YuGiOh ? "Pictures/YuGiOh.png" : "Pictures/MTG.png";
        if (Backdrops.TryGetValue(file, out var cached)) return cached;
        ImageSource? image = null;
        byte[]? data = WebAssets.Read(file);
        if (data != null)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 1920;
                bitmap.StreamSource = new MemoryStream(data);
                bitmap.EndInit();
                bitmap.Freeze();
                image = bitmap;
            }
            catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException) { }   // no picture: the plain dark background stays
        }
        Backdrops[file] = image;
        return image;
    }
}
