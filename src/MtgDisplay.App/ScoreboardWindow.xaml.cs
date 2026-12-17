using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using MtgDisplay.Core;

namespace MtgDisplay.App;

/// <summary>
/// The screen the room looks at. It shows one of three things, chosen in the operator window: the life counters
/// (names, life totals and the QR codes for the phones), the tournament (pairings and standings, or the bracket) or a
/// rules sheet. It only shows; everything is changed from the operator window or the phones.
///
/// This file holds the window as a whole, the life counters and the rules sheet; ScoreboardWindow.Tournament.cs the
/// tournament view, and ScoreboardCards.cs what the life counters are bound to.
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
        VersionText.Text = "TCG GameNight " + AppInfo.Version;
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

    /// <summary>What a player's tile shows in every game: the name, the life total in its colour, the change just made to it, the QR code or not.</summary>
    private static PlayerState FillBasics(PlayerCard card, GameState state, int match, int seat)
    {
        var player = state.Matches[match].Players[seat];
        card.Name = player.Name;
        card.Life = player.Life.ToString(CultureInfo.InvariantCulture);
        card.Track(state.LifeMode, match, seat, player.Life, Gain, Loss);
        card.LifeBrush = AppModel.LifeBrush(player.Life, state.LifeMode, NormalLife);
        card.QrVisibility = state.HideCodes ? Visibility.Collapsed : Visibility.Visible;
        return player;
    }

    /// <summary>A player of a team game: Two-Headed Giant (seats 1 and 2 against 3 and 4) or Kings (a king and two lords a side).</summary>
    private void FillTeam(PlayerCard card, GameState state, int match, int seat)
    {
        string mode = state.LifeMode;
        var player = FillBasics(card, state, match, seat);
        int team = GameState.TeamOf(mode, seat), loser = state.LosingTeam(match);
        bool king = mode == GameState.Kings && GameState.IsKing(seat);
        bool isOut = state.IsOut(player), lost = loser == team, won = loser != 0 && !lost;
        bool open = king && !lost && !won && !state.KingProtected(match, team);
        card.DeltaSize = mode == GameState.Kings ? 36 : 50;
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

    /// <summary>A player of a duel (Magic, Yu-Gi-Oh) or of a Commander table.</summary>
    private void Fill(PlayerCard card, GameState state, int match, int seat, bool commander)
    {
        var player = FillBasics(card, state, match, seat);
        card.DeltaSize = commander ? 42 : 50;
        card.Accent = MatchColors.AccentBrush(match);
        card.Qr = QrCode.Image(_model.PlayerUrl(match, seat + 1), MatchColors.Qr(match));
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

    // ---------------------------------------------------------------- building blocks

    /// <summary>A line of text in the scoreboard's look. <paramref name="boardFont"/>: the condensed display face of the headings and numbers.</summary>
    private TextBlock Words(string text, double size, Brush brush, bool bold = false, bool boardFont = false) => new()
    {
        Text = text, FontSize = size, Foreground = brush, FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
        FontFamily = boardFont ? _boardFont : new FontFamily("Segoe UI"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A grid of one row. A width below zero is a share of what is left over (-1 is one share).</summary>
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
}
