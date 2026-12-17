using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MtgDisplay.Core;

namespace MtgDisplay.App;

/// <summary>
/// The operator console. Three tabs (life counters, tournament, rules) above the controls for what the scoreboard
/// screen shows. This file holds the window as a whole and the life counters; MainWindow.Tabs.cs the other two tabs.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppModel _model;
    private readonly List<MatchRow> _rows = Enumerable.Range(0, GameState.MatchCount).Select(i => new MatchRow(i)).ToList();
    private readonly SeatCard[] _seats;
    private readonly Brush _textMain;
    private ScoreboardWindow? _board;
    private int _selected;
    private bool _loading;      // true while the window itself is filling in controls, so their change events are ignored
    private bool _closeNow;

    public MainWindow(AppModel model)
    {
        _model = model;
        InitializeComponent();
        WindowTools.DarkTitleBar(this);
        _textMain = (Brush)FindResource("TextMain");

        VersionText.Text = AppInfo.Version;
        AddressText.Text = model.Origin;
        CopyAddressButton.Click += (_, _) => Copy(model.Origin, CopyAddressButton, "Copy");
        foreach (var tab in new[] { TabLife, TabTournament, TabRules }) tab.Click += (_, _) => ShowTabs();

        MatchList.ItemsSource = _rows;
        MatchList.SelectedIndex = 0;
        MatchList.SelectionChanged += (_, _) =>
        {
            if (MatchList.SelectedIndex < 0) return;
            _selected = MatchList.SelectedIndex;
            RenderMatch(everything: true);
        };

        MagicButton.Click += (_, _) => ChooseGame(GameState.Magic);
        CommanderButton.Click += (_, _) => ChooseGame(GameState.Commander);
        YugiohButton.Click += (_, _) => ChooseGame(GameState.YuGiOh);
        GiantButton.Click += (_, _) => ChooseGame(GameState.Giant);
        KingsButton.Click += (_, _) => ChooseGame(GameState.Kings);
        foreach (var choice in new[] { CommanderButton, GiantButton, KingsButton }) ToolTipService.SetShowOnDisabled(choice, true);
        ShowAllButton.Click += (_, _) => model.Store.ShowAll();
        ResetEverythingButton.Click += (_, _) =>
        {
            if (WindowTools.Confirm(this, "Reset everything?",
                    "All 20 matches go back to how they started: titles and player names are cleared, every life total is reset and hidden matches are shown again. A tournament in progress is ended. This cannot be undone.",
                    "Reset everything", danger: true))
                model.Store.ResetEverything();
        };

        // the picked match
        TitleBox.TextChanged += (_, _) => { if (!_loading) model.Store.SetTitle(_selected, TitleBox.Text); };
        Name1Box.TextChanged += (_, _) => { if (!_loading) model.Store.SetName(_selected, 1, Name1Box.Text); };
        Name2Box.TextChanged += (_, _) => { if (!_loading) model.Store.SetName(_selected, 2, Name2Box.Text); };
        foreach (var box in new[] { TitleBox, Name1Box, Name2Box }) WireText(box);
        WireLife(Life1Box, 1);
        WireLife(Life2Box, 2);
        foreach (var button in new[] { Down1Big, Down1Small, Up1Small, Up1Big, Down2Big, Down2Small, Up2Small, Up2Big })
            button.Click += Step_Click;
        _seats = Enumerable.Range(0, GameState.MaxSeats).Select(seat => new SeatCard(this, seat)).ToArray();
        foreach (var choice in new[] { Seats2, Seats3, Seats4 })
            choice.Click += (_, _) => { if (!_loading) model.Store.SetSeats(_selected, int.Parse((string)choice.Tag, CultureInfo.InvariantCulture)); };
        SeatsAllButton.Click += (_, _) => model.Store.SetSeatsEverywhere(model.State.SeatsAt(_selected));
        CodesButton.Click += (_, _) => model.Store.SetHideCodes(!model.State.HideCodes);
        HideMatchButton.Click += (_, _) => model.Store.SetHidden(_selected, !model.State.Matches[_selected].Hidden);
        ResetMatchButton.Click += (_, _) => model.Store.ResetLife(_selected);
        GoToPageButton.Click += (_, _) =>
        {
            int page = Paging.PageOf(model.State, _selected);
            if (page >= 0) model.SetPage(page);
        };
        CopyUrl1.Click += (_, _) => Copy(model.PlayerUrl(_selected, 1), CopyUrl1, "Copy link");
        CopyUrl2.Click += (_, _) => Copy(model.PlayerUrl(_selected, 2), CopyUrl2, "Copy link");

        // the scoreboard
        BoardButton.Click += (_, _) => { if (_board == null) OpenScoreboard(); else _board.Close(); };
        FullScreenButton.Click += (_, _) => _board?.ToggleFullScreen();
        ViewLife.Click += (_, _) => model.SetView(DisplaySnapshot.Life);
        ViewTournament.Click += (_, _) => model.SetView(DisplaySnapshot.Tournament);
        ViewRules.Click += (_, _) => model.SetView(DisplaySnapshot.RulesView);
        BackButton.Click += (_, _) => model.BackFromRules();
        PreviousPageButton.Click += (_, _) => model.PreviousPage();
        NextPageButton.Click += (_, _) => model.NextPage();
        // Pages, Tournament and Rules are each on or off: a click flips the one clicked.
        CyclePagesButton.Click += (_, _) => { if (!_loading) model.SetCycleStops(!model.CyclePages, model.CycleTournament, model.CycleRules); };
        CycleTournamentButton.Click += (_, _) => { if (!_loading) model.SetCycleStops(model.CyclePages, !model.CycleTournament, model.CycleRules); };
        CycleRulesButton.Click += (_, _) => { if (!_loading) model.SetCycleStops(model.CyclePages, model.CycleTournament, !model.CycleRules); };
        foreach (var choice in new[] { CycleOff, Cycle15, Cycle30, Cycle60 })
            choice.Click += (_, _) => model.SetCycle(int.Parse((string)choice.Tag, CultureInfo.InvariantCulture));
        HidePageButton.Click += (_, _) => model.Store.SetHidden(model.PageMatches, true);
        ResetPageButton.Click += (_, _) =>
        {
            var matches = model.PageMatches;
            if (matches.Count > 0 && WindowTools.Confirm(this, "Reset life on this page?",
                    $"Every player of the {Count(matches.Count, "match", "matches")} on this scoreboard page goes back to {GameState.StartingLife(model.State.LifeMode)} life. Names and titles stay.",
                    "Reset life"))
                model.Store.ResetLife(matches);
        };

        WireTournament();
        WireRules();
        model.Updated += Render;
        Render();
    }

    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    // ---------------------------------------------------------------- drawing

    private void ShowTabs()
    {
        LifeTab.Visibility = TabLife.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TournamentTab.Visibility = TabTournament.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        RulesTab.Visibility = TabRules.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Render()
    {
        var state = _model.State;
        bool tables = !GameState.IsDuel(state.LifeMode);
        _loading = true;
        try
        {
            MagicButton.IsChecked = state.LifeMode == GameState.Magic;
            CommanderButton.IsChecked = state.LifeMode == GameState.Commander;
            GiantButton.IsChecked = state.LifeMode == GameState.Giant;
            KingsButton.IsChecked = state.LifeMode == GameState.Kings;
            YugiohButton.IsChecked = state.LifeMode == GameState.YuGiOh;
            foreach (var choice in new[] { CommanderButton, GiantButton, KingsButton })
            {
                choice.IsEnabled = state.Tournament == null;
                choice.ToolTip = state.Tournament == null ? null : "A tournament keeps the game it started with. End the tournament to play this.";
            }

            ListHeading.Text = tables ? "Tables" : "Matches";
            var onPage = _model.View == DisplaySnapshot.Life ? _model.PageMatches.ToHashSet() : new HashSet<int>();
            for (int i = 0; i < _rows.Count; i++) _rows[i].Update(state, onPage.Contains(i));
            int shown = Paging.Visible(state).Count;
            CountText.Text = $"{shown} of {GameState.MatchCount} on the scoreboard";
            ShowAllButton.IsEnabled = shown < GameState.MatchCount;

            PageText.Text = shown == 0 ? "Nothing shown" : $"Page {_model.Page + 1} of {_model.PageCount}";
            bool pages = _model.PageCount > 1;
            PreviousPageButton.IsEnabled = NextPageButton.IsEnabled = pages;
            CycleOff.IsChecked = _model.CycleSeconds == 0;
            Cycle15.IsChecked = _model.CycleSeconds == 15;
            Cycle30.IsChecked = _model.CycleSeconds == 30;
            Cycle60.IsChecked = _model.CycleSeconds == 60;
            CyclePagesButton.IsChecked = _model.CyclePages;
            CycleTournamentButton.IsChecked = _model.CycleTournament;
            CycleRulesButton.IsChecked = _model.CycleRules;
            HidePageButton.IsEnabled = ResetPageButton.IsEnabled = shown > 0;
            CodesButton.Content = state.HideCodes ? "Show QR codes" : "Hide QR codes";
            BoardButton.Content = _board == null ? "Open scoreboard" : "Close scoreboard";
            BoardButton.Style = (Style)FindResource(_board == null ? "Primary" : typeof(Button));
            FullScreenButton.IsEnabled = _board != null;
            FullScreenButton.Content = _board?.IsFullScreen == true ? "Leave full screen" : "Full screen";

            ViewLife.IsChecked = _model.View == DisplaySnapshot.Life;
            ViewTournament.IsChecked = _model.View == DisplaySnapshot.Tournament;
            ViewRules.IsChecked = _model.View == DisplaySnapshot.RulesView;
            ViewTournament.IsEnabled = state.Tournament != null;
            bool rulesShowing = _model.View == DisplaySnapshot.RulesView;
            BackButton.Visibility = rulesShowing ? Visibility.Visible : Visibility.Collapsed;
            PreviousPageButton.Visibility = NextPageButton.Visibility = PageText.Visibility = rulesShowing ? Visibility.Collapsed : Visibility.Visible;
            BackButton.Content = BackLabel;
        }
        finally { _loading = false; }
        RenderMatch(everything: false);
        RenderTournament();
        RenderRules();
    }

    /// <summary>Where the rules go back to: the life counters, or the tournament when that was showing.</summary>
    private string BackLabel => _model.ViewBeforeRules == DisplaySnapshot.Tournament ? "Back to the tournament" : "Back to life counters";

    /// <summary>Fills in the picked match. A field being typed in is left alone unless <paramref name="everything"/>.</summary>
    private void RenderMatch(bool everything)
    {
        var state = _model.State;
        var match = state.Matches[_selected];
        bool commander = state.LifeMode == GameState.Commander;
        bool pod = !GameState.IsDuel(state.LifeMode);
        string what = pod ? "Table" : "Match";
        _loading = true;
        try
        {
            MatchBadge.Background = MatchColors.AccentBrush(_selected);
            MatchBadgeText.Text = (_selected + 1).ToString(CultureInfo.InvariantCulture);
            MatchHeading.Text = GameState.IsDefaultTitle(match.Title, _selected) ? $"{what} {_selected + 1}" : $"{what} {_selected + 1}  ·  {match.Title}";
            int page = Paging.PageOf(state, _selected);
            MatchStatus.Text = match.Hidden ? "Hidden from the scoreboard"
                : page == _model.Page ? "On the scoreboard now"
                : $"On scoreboard page {page + 1}";
            HideMatchButton.Content = match.Hidden ? "Show on scoreboard" : "Hide from scoreboard";
            GoToPageButton.Visibility = !match.Hidden && page != _model.Page ? Visibility.Visible : Visibility.Collapsed;
            TitleCaption.Text = pod ? "TABLE TITLE" : "MATCH TITLE";
            SetText(TitleBox, match.Title, everything);

            DrawPhones(match);
            DuelPanel.Visibility = pod ? Visibility.Collapsed : Visibility.Visible;
            PodPanel.Visibility = pod ? Visibility.Visible : Visibility.Collapsed;
            SeatsPanel.Visibility = commander ? Visibility.Visible : Visibility.Collapsed;
            SeatsPanel.IsEnabled = state.Tournament == null;        // tournament tables are one against one
            SeatsPanel.ToolTip = state.Tournament == null ? null : "Tournament tables seat two players.";
            var (small, big) = _model.Steps;
            if (pod)
            {
                int seats = state.SeatsAt(_selected);
                Seats2.IsChecked = seats == 2; Seats3.IsChecked = seats == 3; Seats4.IsChecked = seats == 4;
                ArrangePod(state.LifeMode);
                foreach (var card in _seats) card.Update(state, _selected, seats, everything, _textMain);
                return;
            }

            SetText(Name1Box, match.Players[0].Name, everything);
            SetText(Name2Box, match.Players[1].Name, everything);
            SetText(Life1Box, match.Players[0].Life.ToString(CultureInfo.InvariantCulture), everything);
            SetText(Life2Box, match.Players[1].Life.ToString(CultureInfo.InvariantCulture), everything);
            Life1Box.Foreground = AppModel.LifeBrush(match.Players[0].Life, state.LifeMode, _textMain);
            Life2Box.Foreground = AppModel.LifeBrush(match.Players[1].Life, state.LifeMode, _textMain);

            Down1Big.Content = Down2Big.Content = "−" + big;
            Down1Small.Content = Down2Small.Content = "−" + small;
            Up1Small.Content = Up2Small.Content = "+" + small;
            Up1Big.Content = Up2Big.Content = "+" + big;

            string url1 = _model.PlayerUrl(_selected, 1), url2 = _model.PlayerUrl(_selected, 2);
            if (Url1.Text != url1)
            {
                Url1.Text = url1; Url2.Text = url2;
                Qr1.Source = QrCode.Image(url1, MatchColors.Qr(_selected));
                Qr2.Source = QrCode.Image(url2, MatchColors.Qr(_selected));
            }
        }
        finally { _loading = false; }
    }

    /// <summary>The phones holding seats at the picked table, as "PHONES  [Ava  Free]  [Ben  Free]".</summary>
    private void DrawPhones(MatchState match)
    {
        var held = _model.Store.Locks.Held(_selected);
        PhonesRow.Children.Clear();
        PhonesRow.Visibility = held.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (held.Count == 0) return;
        PhonesRow.Children.Add(new TextBlock
        {
            Text = "PHONES", Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 4),
            ToolTip = "Phones that opened a seat's code keep it: only they, and this PC, change this table's scores.",
        });
        int table = _selected;
        foreach (int seat in held)
        {
            string who = seat == SeatLocks.WholeTable ? "Whole table" : match.Players[seat - 1].Name;
            var free = new Button
            {
                Content = "Free", Style = (Style)FindResource("Quiet"), MinHeight = 28, Padding = new Thickness(8, 0, 8, 0), FontSize = 12, Tag = $"free{seat}",
                ToolTip = $"Take the seat back from {(seat == SeatLocks.WholeTable ? "the whole-table phone" : who + "'s phone")}: that phone stops changing the scores, and the next phone that opens the seat's code keeps it.",
            };
            free.Click += (_, _) => _model.Store.Locks.Free(table, seat);
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            chip.Children.Add(new TextBlock { Text = who, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 0), MaxWidth = 140, TextTrimming = TextTrimming.CharacterEllipsis });
            chip.Children.Add(free);
            PhonesRow.Children.Add(new Border
            {
                Child = chip, Background = (Brush)FindResource("ControlBg"), BorderBrush = (Brush)FindResource("ControlBorder"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 4), Tag = $"phone{seat}",
            });
        }
    }

    private string? _podMode;

    /// <summary>
    /// Lays the seat cards out for the game: Commander and Two-Headed Giant two to a row (a Giant team is a row);
    /// Kings three to a row, each king between his two lords, the first team above the second as on the scoreboard.
    /// </summary>
    private void ArrangePod(string mode)
    {
        if (mode == _podMode) return;
        _podMode = mode;
        bool kings = mode == GameState.Kings;
        PodPanel.Children.Clear();
        PodPanel.Columns = kings ? 3 : 2;
        foreach (int seat in kings ? new[] { 1, 0, 2, 4, 3, 5 } : new[] { 0, 1, 2, 3, 4, 5 })
        {
            _seats[seat].Stack(kings);
            PodPanel.Children.Add(_seats[seat].Root);
        }
    }

    internal static void SetText(TextBox box, string text, bool always)
    {
        if ((always || !box.IsKeyboardFocused) && box.Text != text) box.Text = text;
    }

    // ---------------------------------------------------------------- the picked match

    private void LeaveField()
    {
        MatchList.Focus();
        Keyboard.Focus(MatchList);
    }

    /// <summary>A title or name box: selects its text when entered, Enter and Escape leave it, and an emptied one shows its default again.</summary>
    internal void WireText(TextBox box)
    {
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) LeaveField(); };
        box.LostKeyboardFocus += (_, _) => RenderMatch(everything: false);
    }

    internal void WireLife(TextBox box, int player)
    {
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (box.IsKeyboardFocusWithin) return;
            box.Focus();           // first click selects the whole number, so typing replaces it
            e.Handled = true;
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { box.Text = _model.State.Matches[_selected].Players[player - 1].Life.ToString(CultureInfo.InvariantCulture); LeaveField(); }
            else if (e.Key == Key.Enter) LeaveField();
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            if (int.TryParse(box.Text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int life)
                && life != _model.State.Matches[_selected].Players[player - 1].Life)
                _model.Store.SetLife(_selected, player, life);
            RenderMatch(everything: false);
        };
    }

    private void Step_Click(object sender, RoutedEventArgs e) => Step((string)((FrameworkElement)sender).Tag);

    /// <summary>A life button: "1:-big", "2:+small" (player, direction, which of the game's two steps).</summary>
    internal void Step(string tag)
    {
        int player = tag[0] - '0';
        var (small, big) = _model.Steps;
        int amount = tag.EndsWith("big", StringComparison.Ordinal) ? big : small;
        _model.Store.Adjust(_selected, player, tag[2] == '-' ? -amount : amount);
    }

    internal void SeatName(int player, string name) { if (!_loading) _model.Store.SetName(_selected, player, name); }
    internal void SeatDamage(int player, int from, int delta) => _model.Store.AdjustCommanderDamage(_selected, player, from, delta);
    internal void CopySeatLink(int player, Button button) => Copy(_model.PlayerUrl(_selected, player), button, "Copy phone link");

    private void RowToggle_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is MatchRow row) _model.Store.SetHidden(row.Index, row.Shown);
    }

    private void ChooseGame(string mode)
    {
        if (_loading || _model.State.LifeMode == mode) return;
        int life = GameState.StartingLife(mode);
        string name = GameState.GameName(mode);
        string seats = mode switch
        {
            GameState.Commander => " Each table seats up to four players.",
            GameState.Giant => " Each table seats two teams of two, and a team shares one life total.",
            GameState.Kings => " Each table seats two teams of three: a king and two lords.",
            _ => "",
        };
        if (WindowTools.Confirm(this, $"Switch to {name}?",
                $"Every life total in all 20 matches is set to {life} right now, and resets use {life} from here on. Names and titles stay.{seats}",
                $"Switch to {name}"))
        {
            _model.Store.SetLifeMode(mode);
            _model.PickRules(Rules.SheetFor(mode));
        }
        else Render();      // put the choice back
    }

    private static void Copy(string text, Button button, string label)
    {
        try { Clipboard.SetText(text); button.Content = "Copied"; }
        catch (System.Runtime.InteropServices.COMException) { button.Content = "Could not copy"; }   // another program has the clipboard open
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) => { timer.Stop(); button.Content = label; };
        timer.Start();
    }

    // ---------------------------------------------------------------- the scoreboard window

    public void OpenScoreboard()
    {
        if (_board != null) { _board.Activate(); return; }
        _board = new ScoreboardWindow(_model);
        _board.Closed += (_, _) => { _board = null; if (!_closeNow) Render(); };
        _board.FullScreenChanged += Render;
        _board.Show();
        Render();
    }

    /// <summary>Picks a match in the list (used for the README pictures).</summary>
    public void Select(int match) => MatchList.SelectedIndex = Math.Clamp(match, 0, GameState.MatchCount - 1);

    /// <summary>Opens a tab: "life", "tournament" or "rules".</summary>
    public void ShowTab(string tab)
    {
        TabLife.IsChecked = tab == "life";
        TabTournament.IsChecked = tab == "tournament";
        TabRules.IsChecked = tab == "rules";
        ShowTabs();
    }

    /// <summary>Pictures of every tab with the scoreboard view that goes with it (README, checking layouts).</summary>
    public void SavePictures(string folder, double scale = 1)
    {
        void Shot(string tab, string view, string name)
        {
            ShowTab(tab);
            _model.SetView(view);
            Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);       // let both windows lay themselves out
            WindowTools.SavePng(this, Path.Combine(folder, $"operator{name}.png"), scale);
            if (_board != null) WindowTools.SavePng(_board, Path.Combine(folder, $"scoreboard{name}.png"), scale);
        }
        Shot("life", DisplaySnapshot.Life, "");
        if (_model.State.Tournament != null) Shot("tournament", DisplaySnapshot.Tournament, "-tournament");
        else Shot("tournament", DisplaySnapshot.Life, "-setup");
        Shot("rules", DisplaySnapshot.RulesView, "-rules");
    }

    public void CloseWithoutAsking()
    {
        _closeNow = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closeNow && !WindowTools.Confirm(this, "Stop TCG GameNight?",
                "Phone counters and the OBS overlay lose their connection until you start it again. Your matches stay saved.", "Stop and exit"))
        {
            e.Cancel = true;
            return;
        }
        _closeNow = true;
        _board?.Close();
        base.OnClosing(e);
    }
}

/// <summary>
/// One player of a Commander, Two-Headed Giant or Kings table in the operator console: name, life, life buttons and,
/// in Commander, commander damage.
/// </summary>
internal sealed class SeatCard
{
    private readonly int _seat;
    private readonly TextBlock _caption = new();
    private readonly TextBox _name = new() { MaxLength = 25, MinHeight = 36, FontSize = 16 };
    private readonly TextBox _life = new() { MinWidth = 96 };
    private readonly (FrameworkElement Chip, TextBlock Label)[] _damage = new (FrameworkElement, TextBlock)[GameState.CommanderSeats];
    private readonly WrapPanel _damagePanel = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly Grid _lifeRow = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly Viewbox _lifeFit;
    private readonly UniformGrid _steps;
    private readonly Button _copy;
    private readonly Brush _border;

    public Border Root { get; }

    public SeatCard(MainWindow owner, int seat)
    {
        _seat = seat;
        int player = seat + 1;
        _caption.Style = (Style)owner.FindResource("Caption");
        _life.Style = (Style)owner.FindResource("LifeBox");
        _life.FontSize = 54;
        _life.MinHeight = 0;
        _life.Padding = new Thickness(0);
        _life.ToolTip = "Click to type an exact life total";
        _name.TextChanged += (_, _) => owner.SeatName(player, _name.Text);
        owner.WireText(_name);
        owner.WireLife(_life, player);

        var copy = _copy = new Button { Content = "Copy phone link", Style = (Style)owner.FindResource("Quiet"), MinHeight = 28, Padding = new Thickness(8, 0, 8, 0), FontSize = 12 };
        copy.Click += (_, _) => owner.CopySeatLink(player, copy);
        _caption.TextTrimming = TextTrimming.CharacterEllipsis;
        var top = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(copy, Dock.Right);
        top.Children.Add(copy);
        _caption.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_caption);

        var steps = _steps = new UniformGrid { Columns = 4, Margin = new Thickness(6, 0, -3, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var (tag, text, style) in new[] { ("-big", "−5", "LifeDown"), ("-small", "−1", "LifeDown"), ("+small", "+1", "LifeUp"), ("+big", "+5", "LifeUp") })
        {
            var button = new RepeatButton { Content = text, Style = (Style)owner.FindResource(style), MinHeight = 44, Margin = new Thickness(3, 0, 3, 0) };
            string step = $"{player}:{tag}";
            button.Click += (_, _) => owner.Step(step);
            steps.Children.Add(button);
        }

        // Commander damage taken from each of the other players: [−] name 7 [+]
        var damage = _damagePanel;
        damage.Children.Add(new TextBlock { Text = "CMD DMG", Style = (Style)owner.FindResource("Caption"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Commander damage taken from each other player" });
        for (int from = 0; from < GameState.CommanderSeats; from++)
        {
            if (from == seat || seat >= GameState.CommanderSeats) continue;
            int source = from + 1;
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Margin = new Thickness(5, 0, 5, 0), MaxWidth = 84, TextTrimming = TextTrimming.CharacterEllipsis };
            var minus = new RepeatButton { Content = "−", Style = (Style)owner.FindResource("Mini"), ToolTip = "Take one back" };
            var plus = new RepeatButton { Content = "+", Style = (Style)owner.FindResource("Mini"), ToolTip = "One more commander damage (comes off life too)" };
            minus.Click += (_, _) => owner.SeatDamage(player, source, -1);
            plus.Click += (_, _) => owner.SeatDamage(player, source, 1);
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 2) };
            chip.Children.Add(minus); chip.Children.Add(label); chip.Children.Add(plus);
            damage.Children.Add(chip);
            _damage[from] = (chip, label);
        }

        var body = new DockPanel();
        void Add(UIElement element, Dock dock) { DockPanel.SetDock(element, dock); body.Children.Add(element); }
        Add(top, Dock.Top);
        _name.Margin = new Thickness(0, 4, 0, 0);
        Add(_name, Dock.Top);
        Add(damage, Dock.Bottom);
        // The life total on the left with its buttons beside it, so four players fit in the window.
        var lifeRow = _lifeRow;
        lifeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        lifeRow.ColumnDefinitions.Add(new ColumnDefinition());
        lifeRow.RowDefinitions.Add(new RowDefinition());
        lifeRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _lifeFit = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = _life };
        lifeRow.Children.Add(_lifeFit);
        lifeRow.Children.Add(steps);
        body.Children.Add(lifeRow);
        Root = new Border { Style = (Style)owner.FindResource("Raised"), Margin = new Thickness(6), Padding = new Thickness(14, 8, 14, 10), Child = body };
        _border = Root.BorderBrush;
        Stack(false);
    }

    /// <summary>
    /// Kings puts three players in a row, so the life total goes above its buttons; otherwise the buttons sit
    /// beside the total.
    /// </summary>
    public void Stack(bool stacked)
    {
        _lifeRow.ColumnDefinitions[0].Width = stacked ? new GridLength(0) : new GridLength(112);
        Grid.SetColumnSpan(_lifeFit, stacked ? 2 : 1);
        Grid.SetRowSpan(_lifeFit, stacked ? 1 : 2);
        Grid.SetRow(_steps, stacked ? 1 : 0);
        Grid.SetRowSpan(_steps, stacked ? 1 : 2);
        Grid.SetColumn(_steps, 1);
        _steps.Margin = stacked ? new Thickness(-3, 2, -3, 0) : new Thickness(6, 0, -3, 0);
        _life.FontSize = stacked ? 50 : 54;
        _copy.Content = stacked ? "Copy link" : "Copy phone link";
    }

    public void Update(GameState state, int match, int seats, bool everything, Brush normal)
    {
        Root.Visibility = _seat < seats ? Visibility.Visible : Visibility.Collapsed;
        if (_seat >= seats) return;
        var player = state.Matches[match].Players[_seat];
        bool isOut = state.IsOut(player);
        string mode = state.LifeMode;
        int team = GameState.TeamOf(mode, _seat);
        bool lost = team != 0 && state.LosingTeam(match) == team;
        string who = mode == GameState.Kings ? $"TEAM {team}  ·  {(GameState.IsKing(_seat) ? "KING" : "LORD")}"
            : mode == GameState.Giant ? $"TEAM {team}  ·  SHARED LIFE"
            : $"PLAYER {_seat + 1}";
        string note = lost ? "DEFEATED" : isOut ? "OUT"
            : mode == GameState.Kings && GameState.IsKing(_seat) ? (state.KingProtected(match, team) ? "SHIELDED" : "OPEN")
            : "";
        _caption.Text = note.Length == 0 ? who : $"{who}  ·  {note}";
        _caption.ToolTip = mode == GameState.Kings && GameState.IsKing(_seat) ? "A king is shielded while one of his lords is still in the game, and open to attack once both are out" : null;
        Root.Opacity = isOut || lost ? 0.6 : 1;
        Root.BorderBrush = team == 0 ? _border : MatchColors.TeamBrush(team);
        _damagePanel.Visibility = mode == GameState.Commander ? Visibility.Visible : Visibility.Collapsed;
        MainWindow.SetText(_name, player.Name, everything);
        MainWindow.SetText(_life, player.Life.ToString(CultureInfo.InvariantCulture), everything);
        _life.Foreground = AppModel.LifeBrush(player.Life, state.LifeMode, normal);
        for (int from = 0; from < GameState.CommanderSeats; from++)
        {
            if (from == _seat || _seat >= GameState.CommanderSeats) continue;
            var (chip, label) = _damage[from];
            chip.Visibility = from < seats ? Visibility.Visible : Visibility.Collapsed;
            int taken = player.CommanderDamage[from];
            label.Text = $"{state.Matches[match].Players[from].Name}  {taken}";
            label.FontWeight = taken > 0 ? FontWeights.SemiBold : FontWeights.Normal;
            label.Foreground = taken >= GameState.CommanderLethal ? AppModel.LowBrush : normal;
        }
    }
}
