using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    private double _opacity = 1, _qrSize = 132, _nameHeight = 54;
    private Thickness _margin;
    private Visibility _divider = Visibility.Collapsed, _detailVisibility = Visibility.Collapsed, _hintVisibility = Visibility.Visible;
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
    public double NameHeight { get => _nameHeight; set => Set(ref _nameHeight, value); }
    public Thickness Margin { get => _margin; set => Set(ref _margin, value); }
    public Visibility Divider { get => _divider; set => Set(ref _divider, value); }
    public Visibility HintVisibility { get => _hintVisibility; set => Set(ref _hintVisibility, value); }
}

/// <summary>One table on the scoreboard.</summary>
public sealed class MatchCard : Observable
{
    private string _title = "";
    private double _width = 357;
    private int _columns = 1;
    private Brush _stripe = Brushes.Transparent, _middleBrush = Brushes.White;
    private string _middle = "";

    /// <summary>Team games: the words on the line between the two teams ("FRONT LINE", or who has won).</summary>
    public string Middle { get => _middle; set => Set(ref _middle, value); }
    public Brush MiddleBrush { get => _middleBrush; set => Set(ref _middleBrush, value); }

    public string Title { get => _title; set => Set(ref _title, value); }
    public double Width { get => _width; set => Set(ref _width, value); }
    public int Columns { get => _columns; set => Set(ref _columns, value); }
    public Brush Stripe { get => _stripe; set => Set(ref _stripe, value); }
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
    private string? _tournamentDrawn, _rulesDrawn;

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
        RulesNote.Text = Rules.Note;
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
        if (view == DisplaySnapshot.RulesView)
        {
            var sheet = Rules.Sheet(_model.RulesSheet);
            PageText.Text = sheet?.Title.ToUpperInvariant() ?? "";
            StageText.Text = "";
            if (sheet != null) DrawRules(sheet);
        }
        else if (view == DisplaySnapshot.Tournament && t != null)
        {
            PageText.Text = t.Name.ToUpperInvariant();
            StageText.Text = stage;
            DrawTournament(t);
        }
        else
        {
            PageText.Text = _model.PageCount > 1 ? $"PAGE {_model.Page + 1} OF {_model.PageCount}" : "";
            StageText.Text = stage;
            StageText.Margin = new Thickness(PageText.Text.Length == 0 ? 0 : 26, 0, 0, 0);
            RenderLife(state);
        }
        if (view != DisplaySnapshot.Life) StageText.Margin = new Thickness(PageText.Text.Length == 0 ? 0 : 26, 0, 0, 0);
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
            card.Stripe = StripeFor(index);
            card.Columns = commander ? 2 : 1;
            while (card.Players.Count > seats) card.Players.RemoveAt(card.Players.Count - 1);
            while (card.Players.Count < seats) card.Players.Add(new PlayerCard());
            for (int seat = 0; seat < seats; seat++)
            {
                if (teams) FillTeam(card.Players[seat], state, index, seat);
                else Fill(card.Players[seat], state, index, seat, commander);
            }
            if (teams) FillMiddle(card, state, index);
        }
        // Each game has its own picture of a table: a duel or pod, a Giant's two heads a side, or kings behind their lords.
        var template = (DataTemplate)FindResource(mode == GameState.Kings ? "KingsCardTemplate" : mode == GameState.Giant ? "GiantCardTemplate" : "CardTemplate");
        if (!ReferenceEquals(Cards.ItemTemplate, template)) Cards.ItemTemplate = template;
    }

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
        card.LifeBrush = AppModel.LifeBrush(player.Life, mode, NormalLife);
        card.Accent = card.Edge = MatchColors.TeamBrush(team);
        card.Qr = QrCode.Image(_model.PlayerUrl(match, seat + 1), MatchColors.TeamQr(team));
        card.QrSize = king ? 112 : 96;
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
        card.LifeBrush = AppModel.LifeBrush(player.Life, state.LifeMode, NormalLife);
        card.Accent = MatchColors.AccentBrush(match);
        card.Qr = QrCode.Image(_model.PlayerUrl(match, seat + 1), MatchColors.Qr(match));
        if (!commander)
        {
            card.Divider = seat == 1 ? Visibility.Visible : Visibility.Collapsed;
            card.DetailVisibility = Visibility.Collapsed;
            card.HintVisibility = Visibility.Visible;
            card.QrSize = 132; card.NameHeight = 54; card.Opacity = 1; card.Margin = default;
            return;
        }
        // Commander: four to a table, so the QR code is smaller and the damage taken from each commander is listed.
        bool isOut = state.IsOut(player);
        var taken = Enumerable.Range(0, state.SeatsAt(match)).Where(from => from != seat && player.CommanderDamage[from] > 0)
            .Select(from => $"{state.Matches[match].Players[from].Name} {player.CommanderDamage[from]}").ToList();
        card.Detail = isOut ? "OUT" : taken.Count == 0 ? "" : "Cmd damage\n" + string.Join("\n", taken);
        card.DetailVisibility = card.Detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        card.Divider = Visibility.Collapsed;
        card.HintVisibility = Visibility.Collapsed;
        card.QrSize = 92; card.NameHeight = 46; card.Opacity = isOut ? 0.4 : 1; card.Margin = new Thickness(8, 4, 8, 6);
    }

    private static readonly Brush[] Stripes = Enumerable.Range(0, 5).Select(i =>
    {
        var color = MatchColors.Accent(i);
        var brush = new LinearGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B), new Point(0, 0), new Point(0.9, 0));
        brush.Freeze();
        return (Brush)brush;
    }).ToArray();

    private static Brush StripeFor(int match) => Stripes[match % Stripes.Length];

    // ---------------------------------------------------------------- tournament

    private const double AreaWidth = 1840, AreaHeight = 930;

    private void DrawTournament(Tournament t)
    {
        using var buffer = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(buffer)) t.Write(w);
        string now = Convert.ToBase64String(buffer.ToArray());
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

    private Border Panel(double left, double width, string heading, UIElement body)
    {
        var dock = new DockPanel();
        var head = Words(heading, 40, _title, bold: true, boardFont: true);
        head.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(body);
        var panel = new Border
        {
            Width = width, Height = AreaHeight, CornerRadius = new CornerRadius(14), BorderBrush = _border, BorderThickness = new Thickness(2),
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
        const double available = AreaHeight - 40 - 64;
        var round = t.Rounds[^1];
        double rowHeight = Math.Min(74, available / Math.Max(1, round.Pairings.Count));
        double size = Math.Clamp(rowHeight * 0.5, 14, 36);
        var pairings = new StackPanel();
        foreach (var p in round.Pairings)
        {
            var row = Row(rowHeight, size * 4.6, -1, size * 4.2, -1);
            Put(row, Words(p.IsBye ? "Bye" : $"Table {p.Table}", size * 0.8, _accent), 0);
            Put(row, Words(t.NameOf(p.P1), size, p.Winner == p.P1 && !p.IsBye ? _accent : _text, bold: p.Winner == p.P1), 1, HorizontalAlignment.Right);
            Put(row, Words(p.IsBye ? "" : p.Done ? $"{p.Wins1} – {p.Wins2}" : "v", size, p.Done ? _title : _muted, bold: p.Done, boardFont: true), 2, HorizontalAlignment.Center);
            Put(row, Words(p.IsBye ? "sits out this round" : t.NameOf(p.P2), p.IsBye ? size * 0.8 : size, p.IsBye ? _muted : p.Winner == p.P2 ? _accent : _text, bold: p.Winner == p.P2 && !p.IsBye), 3);
            pairings.Children.Add(new Border { BorderBrush = _line, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
        }
        Panel(0, 1070, t.Phase == Tournament.PhaseDone ? "FINAL ROUND" : $"ROUND {t.Rounds.Count} PAIRINGS", pairings);

        var standings = t.Standings();
        int columns = standings.Count > 16 ? 2 : 1;
        int perColumn = (standings.Count + columns - 1) / columns;
        double lineHeight = Math.Min(58, available / Math.Max(1, perColumn));
        double small = Math.Clamp(lineHeight * 0.5, 13, columns == 2 ? 24 : 30);
        var table = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, VerticalAlignment = VerticalAlignment.Top };
        for (int c = 0; c < columns; c++)
        {
            var column = new StackPanel { Margin = new Thickness(c == 0 ? 0 : 18, 0, 0, 0) };
            foreach (var s in standings.Skip(c * perColumn).Take(perColumn))
            {
                var row = Row(lineHeight, small * 1.9, -1, small * 3.4, small * 2.6);
                row.Opacity = s.Dropped ? 0.45 : 1;
                Put(row, Words(s.Rank.ToString(CultureInfo.InvariantCulture), small, _muted), 0);
                Put(row, Words(s.Name, small, _text), 1);
                Put(row, Words(s.Record, small, _muted), 2, HorizontalAlignment.Right);
                Put(row, Words(s.Points.ToString(CultureInfo.InvariantCulture), small, _title, bold: true, boardFont: true), 3, HorizontalAlignment.Right);
                column.Children.Add(new Border { BorderBrush = _line, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
            }
            table.Children.Add(column);
        }
        Panel(1100, 740, "STANDINGS  ·  POINTS", table);
    }

    /// <summary>The knockout bracket: every round a column, winners moving right to the final.</summary>
    private void DrawBracket(Tournament t)
    {
        int first = t.Bracket[0].Pairings.Count;
        int rounds = 1;
        for (int n = first; n > 1; n /= 2) rounds++;
        const double top = 52;
        double columnWidth = AreaWidth / rounds;
        double boxWidth = Math.Min(480, columnWidth - 70);
        double height = AreaHeight - top;

        for (int r = 0; r < rounds; r++)
        {
            int count = first >> r;
            double cell = height / count;
            double boxHeight = Math.Clamp(cell - 10, 20, 132);
            double x = r * columnWidth + (rounds == 1 ? (columnWidth - boxWidth) / 2 : 4);
            var label = Words(Tournament.BracketRoundName(count, plural: count > 1).ToUpperInvariant(), 30, _muted, bold: true, boardFont: true);
            Canvas.SetLeft(label, x); Canvas.SetTop(label, 0);
            TournamentView.Children.Add(label);

            for (int i = 0; i < count; i++)
            {
                double middle = top + (i + 0.5) * cell;
                var pairing = r < t.Bracket.Count ? t.Bracket[r].Pairings[i] : null;
                var box = BracketBox(t, pairing, boxWidth, boxHeight);
                Canvas.SetLeft(box, x); Canvas.SetTop(box, middle - boxHeight / 2);
                TournamentView.Children.Add(box);
                if (r == rounds - 1) continue;
                // An elbow from this match to the one its winner plays in.
                double nextMiddle = top + (i / 2 + 0.5) * cell * 2;
                double right = x + boxWidth, nextLeft = (r + 1) * columnWidth + 4, bend = (right + nextLeft) / 2;
                TournamentView.Children.Add(new Polyline
                {
                    Stroke = _line, StrokeThickness = 3,
                    Points = new PointCollection { new(right, middle), new(bend, middle), new(bend, nextMiddle), new(nextLeft, nextMiddle) },
                });
            }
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

        if (height < 56)
        {
            // Many matches in the first round: one line each.
            double size = Math.Clamp(height * 0.5, 11, 22);
            string text = p.IsBye ? $"{t.NameOf(p.P1)}  –  bye" : p.Done ? $"{t.NameOf(p.P1)}  {p.Wins1}–{p.Wins2}  {t.NameOf(p.P2)}" : $"{t.NameOf(p.P1)}  v  {t.NameOf(p.P2)}";
            var line = Words(text, size, _text);
            line.Margin = new Thickness(10, 0, 10, 0);
            box.Child = line;
            return box;
        }

        double font = Math.Clamp(height * 0.26, 15, 34);
        var rows = new Grid { Margin = new Thickness(16, 0, 16, 0) };
        rows.RowDefinitions.Add(new RowDefinition());
        rows.RowDefinitions.Add(new RowDefinition());
        void Line(int row, int id, int wins)
        {
            bool won = p.Winner == id && id != 0;
            var line = Row(double.NaN, -1, font * 1.6);
            Put(line, Words(id == 0 ? "bye" : t.NameOf(id), font, id == 0 ? _muted : won ? _accent : _text, bold: won), 0);
            if (p.Done && !p.IsBye) Put(line, Words(wins.ToString(CultureInfo.InvariantCulture), font, won ? _accent : _muted, bold: true, boardFont: true), 1, HorizontalAlignment.Right);
            Grid.SetRow(line, row);
            rows.Children.Add(line);
        }
        Line(0, p.P1, p.Wins1);
        Line(1, p.P2, p.Wins2);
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
