using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using MtgDisplay.App;
using MtgDisplay.Core;

namespace MtgDisplay.App.Tests;

/// <summary>
/// One window thread for all window tests (WPF allows one Application per process). The windows are built but never
/// shown, and nothing listens on the network: the tests press the real buttons and look at the matches afterwards.
/// </summary>
public sealed class WindowThread : IDisposable
{
    private readonly Thread _thread;
    private Dispatcher _dispatcher = null!;

    public WindowThread()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            var app = new MtgDisplay.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();          // loads the theme the windows look their brushes and styles up in
            _dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    /// <summary>Runs on the window thread, then lets everything it queued (phone-style updates) finish.</summary>
    public void Do(Action action)
    {
        _dispatcher.Invoke(action);
        _dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    public T Get<T>(Func<T> read) => _dispatcher.Invoke(read);

    public void Dispose() => _dispatcher.InvokeShutdown();
}

public class WindowTests : IClassFixture<WindowThread>
{
    private readonly WindowThread _ui;
    private readonly StateStore _store = new(null);
    private AppModel _model = null!;
    private MainWindow _window = null!;
    private readonly List<string> _asked = new();
    private bool _answer = true;

    public WindowTests(WindowThread ui)
    {
        _ui = ui;
        _ui.Do(() =>
        {
            WindowTools.ConfirmOverride = title => { _asked.Add(title); return _answer; };
            _model = new AppModel(_store, "192.168.1.50", 8080);
            _window = new MainWindow(_model);
        });
    }

    private T Find<T>(string name) where T : class => (T)_window.FindName(name);
    private void Press(string name) => _ui.Do(() => Find<ButtonBase>(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
    private void Choose(string name) => _ui.Do(() =>
    {
        var choice = Find<RadioButton>(name);
        choice.IsChecked = true;
        choice.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    });
    private string Text(string name) => _ui.Get(() => _window.FindName(name) switch
    {
        TextBox box => box.Text,
        TextBlock block => block.Text,
        ContentControl control => control.Content?.ToString() ?? "",
        _ => "",
    });
    private MatchState Match(int index) => _store.Snapshot().Matches[index];

    [Fact]
    public void Life_buttons_change_the_picked_match_in_steps_that_fit_the_game()
    {
        Press("Up1Small"); Press("Up1Small"); Press("Down2Big");
        Assert.Equal((22, 15), (Match(0).Players[0].Life, Match(0).Players[1].Life));
        Assert.Equal("22", Text("Life1Box"));
        Assert.Equal("−5", Text("Down1Big"));

        _ui.Do(() => _window.Select(2));
        Press("Down1Small");
        Assert.Equal(19, Match(2).Players[0].Life);
        Assert.Equal(22, Match(0).Players[0].Life);            // the match picked before is left alone

        Choose("YugiohButton");
        Assert.Equal(new[] { "Switch to Yu-Gi-Oh?" }, _asked);
        Assert.Equal("yugioh", _store.Snapshot().LifeMode);
        Assert.Equal("−1000", Text("Down1Big"));
        Press("Down1Big"); Press("Up2Small");
        Assert.Equal((7000, 8100), (Match(2).Players[0].Life, Match(2).Players[1].Life));
    }

    [Fact]
    public void Saying_no_to_a_game_switch_changes_nothing()
    {
        _answer = false;
        Press("Down1Small");
        Choose("YugiohButton");
        Assert.Equal("mtg", _store.Snapshot().LifeMode);
        Assert.Equal(19, Match(0).Players[0].Life);
        Assert.True(_ui.Get(() => Find<RadioButton>("MagicButton").IsChecked == true));
        Assert.True(_ui.Get(() => Find<RadioButton>("YugiohButton").IsChecked == false));
    }

    [Fact]
    public void Typing_a_title_and_names_reaches_the_match_and_the_list()
    {
        _ui.Do(() => _window.Select(4));
        Assert.Equal("#5", Text("TitleBox"));
        _ui.Do(() =>
        {
            Find<TextBox>("TitleBox").Text = "Semi-final";
            Find<TextBox>("Name1Box").Text = "Ava";
            Find<TextBox>("Name2Box").Text = "";
        });
        var match = Match(4);
        Assert.Equal(("Semi-final", "Ava", "Player 2"), (match.Title, match.Players[0].Name, match.Players[1].Name));
        Assert.Equal("Match 5  ·  Semi-final", Text("MatchHeading"));
        var row = _ui.Get(() => (MatchRow)Find<ListBox>("MatchList").Items[4]);
        Assert.Equal("Ava  vs  Player 2", row.Names);
        Assert.Contains("Semi-final", row.Sub);
        Assert.Equal("Player 2", Text("Name2Box"));              // an emptied name shows its default again
        Assert.Equal("http://192.168.1.50:8080/match/5/player/2", Text("Url2"));
    }

    [Fact]
    public void Hiding_and_showing_matches_moves_the_scoreboard_pages()
    {
        Assert.Equal("Page 1 of 4", Text("PageText"));
        Press("NextPageButton");
        Assert.Equal((1, "Page 2 of 4"), (_model.Page, Text("PageText")));
        Assert.Equal("On scoreboard page 1", Text("MatchStatus"));
        Press("GoToPageButton");
        Assert.Equal((0, "On the scoreboard now"), (_model.Page, Text("MatchStatus")));

        Press("HideMatchButton");
        Assert.True(Match(0).Hidden);
        Assert.Equal(("Hidden from the scoreboard", "Show on scoreboard", "19 of 20 on the scoreboard"), (Text("MatchStatus"), Text("HideMatchButton"), Text("CountText")));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, _model.PageMatches);

        Press("HidePageButton");
        Assert.Equal(14, Paging.Visible(_store.Snapshot()).Count);
        Assert.Equal("Page 1 of 3", Text("PageText"));
        Press("PreviousPageButton");
        Assert.Equal(2, _model.Page);                              // back from the first page wraps to the last

        Press("ShowAllButton");
        Assert.Equal(20, Paging.Visible(_store.Snapshot()).Count);
        Assert.False(_ui.Get(() => Find<Button>("ShowAllButton").IsEnabled));
    }

    [Fact]
    public void Changing_page_by_itself_can_be_switched_on_and_off()
    {
        Choose("Cycle30");
        Assert.Equal(30, _model.CycleSeconds);
        Choose("CycleOff");
        Assert.Equal(0, _model.CycleSeconds);
        Assert.True(_ui.Get(() => Find<RadioButton>("CycleOff").IsChecked == true));
    }

    [Fact]
    public void The_cycle_goes_through_pages_tournament_and_rules_and_any_of_them_can_be_left_out()
    {
        (string, int) Step() { _ui.Do(() => _model.CycleStep()); return (_model.View, _model.Page); }
        bool On(string name) => _ui.Get(() => Find<RadioButton>(name).IsChecked == true);
        _store.SetHidden(Enumerable.Range(8, 12), true);               // eight tables: two pages of life counters
        _ui.Do(() => { });
        Assert.Equal((true, true, true), (On("CyclePagesButton"), On("CycleTournamentButton"), On("CycleRulesButton")));

        // No tournament is running, so it is page 1, page 2, the rules, and round again.
        Assert.Equal(new[] { (DisplaySnapshot.Life, 1), (DisplaySnapshot.RulesView, 1), (DisplaySnapshot.Life, 0) }, new[] { Step(), Step(), Step() });
        Assert.Equal(DisplaySnapshot.Life, _model.Display.Current.View);   // the web-page scoreboard follows

        Press("CycleRulesButton");                                      // rules left out: only the pages
        Assert.Equal((false, false), (_model.CycleRules, On("CycleRulesButton")));
        Assert.Equal(new[] { (DisplaySnapshot.Life, 1), (DisplaySnapshot.Life, 0) }, new[] { Step(), Step() });
        Choose("ViewRules");                                            // put there by hand while left out: the next step moves on
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (Shown(_window, "BackButton"), Shown(_window, "NextPageButton")));
        Assert.Equal((DisplaySnapshot.Life, 0), Step());
        Choose("ViewRules");
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (Shown(_window, "BackButton"), Shown(_window, "NextPageButton")));
        Press("BackButton");
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (Shown(_window, "BackButton"), Shown(_window, "NextPageButton")));

        // With a tournament: its tables (one page), then the bracket, then the rules.
        Press("CycleRulesButton");
        Assert.True(_model.CycleRules);
        _store.SetHidden(Enumerable.Range(2, 18), true);
        Assert.Null(_store.StartTournament("Night", Tournament.Knockout, 0, 0, random: false));
        _ui.Do(() => { });
        Assert.Equal(new[] { (DisplaySnapshot.Tournament, 0), (DisplaySnapshot.RulesView, 0), (DisplaySnapshot.Life, 0), (DisplaySnapshot.Tournament, 0) },
            new[] { Step(), Step(), Step(), Step() });
        Press("CyclePagesButton");                                      // pages left out: the bracket and the rules take turns
        Assert.False(On("CyclePagesButton"));
        Assert.Equal(new[] { (DisplaySnapshot.RulesView, 0), (DisplaySnapshot.Tournament, 0) }, new[] { Step(), Step() });
        // With the cycle running, leaving out what is on the screen right now moves on at once.
        Choose("Cycle15");
        Assert.Equal(DisplaySnapshot.Tournament, _model.View);
        Press("CycleTournamentButton");
        Assert.Equal((DisplaySnapshot.RulesView, false), (_model.View, On("CycleTournamentButton")));
        Assert.Equal((DisplaySnapshot.RulesView, 0), Step());           // the rules are all that is left
        Press("CycleRulesButton");                                      // everything left out: nothing moves
        Assert.Equal((DisplaySnapshot.RulesView, 0), Step());
        Press("CyclePagesButton");                                      // the pages are back: on to them at once
        Assert.Equal((DisplaySnapshot.Life, 0), (_model.View, _model.Page));
        Choose("CycleOff");
    }

    [Fact]
    public void Resets_ask_first_and_do_what_they_say()
    {
        _store.SetTitle(7, "Table 8"); _store.Adjust(0, 1, -9); _store.Adjust(7, 2, -4); _store.SetHidden(9, true);
        _ui.Do(() => { });

        _answer = false;
        Press("ResetPageButton"); Press("ResetEverythingButton");
        Assert.Equal(new[] { "Reset life on this page?", "Reset everything?" }, _asked);
        Assert.Equal((11, "Table 8"), (Match(0).Players[0].Life, Match(7).Title));

        _answer = true;
        Press("ResetPageButton");                                    // page 1: matches 1 to 5 only
        Assert.Equal((20, 16), (Match(0).Players[0].Life, Match(7).Players[1].Life));
        Press("ResetMatchButton");
        Press("ResetEverythingButton");
        var after = _store.Snapshot();
        Assert.Equal(("#8", 20, false), (after.Matches[7].Title, after.Matches[7].Players[1].Life, after.Matches[9].Hidden));
    }

    [Fact]
    public async Task A_change_from_a_phone_shows_up_in_both_windows()
    {
        ScoreboardWindow board = null!;
        _ui.Do(() => board = new ScoreboardWindow(_model));
        await Task.Run(() =>                                   // phones change matches on other threads
        {
            _store.SetNames(1, "Carmen", "Dev");
            _store.Adjust(1, 2, -15);
        });
        _ui.Do(() => { });

        var row = _ui.Get(() => (MatchRow)Find<ListBox>("MatchList").Items[1]);
        Assert.Equal(("Carmen  vs  Dev", "20 – 5"), (row.Names, row.Life));
        var cards = _ui.Get(() => ((ItemsControl)board.FindName("Cards")).Items.Cast<MatchCard>().ToList());
        Assert.Equal(5, cards.Count);
        Assert.Equal(("#2", "Carmen", "Dev", "5"), (cards[1].Title, cards[1].Player1.Name, cards[1].Player2.Name, cards[1].Player2.Life));
        Assert.NotNull(cards[1].Player2.Qr);
        Assert.NotSame(cards[1].Player1.LifeBrush, cards[1].Player2.LifeBrush);   // 5 of 20 is drawn in the low-life colour
        Assert.Equal(("VS", "−15", ""), (cards[1].Middle, cards[1].Player2.Delta, cards[1].Player1.Delta));   // the change shows beside the total for a moment
        Assert.True(cards[1].Player2.DeltaStamp > 0);
        _store.Adjust(1, 2, 2);                                // straight after: the two changes read as one
        _ui.Do(() => { });
        Assert.Equal(("7", "−13"), (cards[1].Player2.Life, cards[1].Player2.Delta));

        // The header names the game and what a player starts with; the page is on the right, one bar per page.
        string Board(string name) => _ui.Get(() => ((TextBlock)board.FindName(name)).Text);
        Assert.Equal(("MAGIC", "20 LIFE", "PAGE 1 OF 4", 4), (Board("HeadText"), Board("NoteText"), Board("PageText"), _ui.Get(() => ((Panel)board.FindName("PagePips")).Children.Count)));
        Assert.StartsWith("Scan your code", Board("FootText"));
        Assert.Equal("TCG GameNight " + AppInfo.Version, Board("VersionText"));

        _ui.Do(() => _model.NextPage());
        cards = _ui.Get(() => ((ItemsControl)board.FindName("Cards")).Items.Cast<MatchCard>().ToList());
        Assert.Equal("#6", cards[0].Title);
        Assert.Equal("PAGE 2 OF 4", Board("PageText"));
        _ui.Do(() => _model.PreviousPage());                   // a table that comes back on screen does not show an old change again
        long stamp = cards[1].Player2.DeltaStamp;
        _ui.Do(() => _model.NextPage());
        _ui.Do(() => _model.PreviousPage());
        Assert.Equal(stamp, cards[1].Player2.DeltaStamp);
        _ui.Do(() => board.Close());
    }

    // ---------------------------------------------------------------- 2.1: Commander, tournaments, rules

    private static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject found) continue;
            yield return found;
            foreach (var deeper in Walk(found)) yield return deeper;
        }
    }

    /// <summary>The controls of one kind inside a named panel, as they are now (the rows are rebuilt after changes).</summary>
    private List<T> Inside<T>(string panel, Func<T, bool>? which = null) where T : DependencyObject =>
        _ui.Get(() => Walk(Find<DependencyObject>(panel)).OfType<T>().Where(found => which == null || which(found)).ToList());

    private void Click(ButtonBase button) => _ui.Do(() =>
    {
        if (button is ToggleButton toggle) toggle.IsChecked = true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    });

    /// <summary>Scores a tournament match the way the operator does: "Game won" for each game, and "End match" when nobody got to two.</summary>
    private void Report(int pairing, int wins1, int wins2)
    {
        void Tap(string tag) => Click(Inside<Button>("PairingRows", b => (string?)b.Tag == tag)[0]);
        // The loser's games first, so the winner's last game is the one that ends the match.
        var games = wins1 >= wins2 ? Enumerable.Repeat(2, wins2).Concat(Enumerable.Repeat(1, wins1)) : Enumerable.Repeat(1, wins1).Concat(Enumerable.Repeat(2, wins2));
        foreach (int player in games) Tap($"game{pairing}:{player}");
        if (Math.Max(wins1, wins2) < Tournament.GamesToWin) Tap($"end{pairing}");
    }
    private Visibility Shown(FrameworkElement owner, string name) => _ui.Get(() => ((FrameworkElement)owner.FindName(name)).Visibility);

    [Fact]
    public void Commander_tables_seat_four_at_forty_and_count_commander_damage()
    {
        Choose("CommanderButton");
        Assert.Equal(new[] { "Switch to Commander?" }, _asked);
        var state = _store.Snapshot();
        Assert.Equal(("commander", 4, 40), (state.LifeMode, state.SeatsAt(0), state.Matches[0].Players[3].Life));
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (Shown(_window, "PodPanel"), Shown(_window, "DuelPanel")));
        Assert.Equal("Page 1 of 7", Text("PageText"));                 // three tables to a page

        // Player 1's first "+" is commander damage from player 2: it comes off life as well.
        var plus = Inside<RepeatButton>("PodPanel", b => (string)b.Content == "+")[0];
        Click(plus); Click(plus);
        Assert.Equal((38, 2), (Match(0).Players[0].Life, Match(0).Players[0].CommanderDamage[1]));
        Click(Inside<RepeatButton>("PodPanel", b => (string)b.Content == "−5")[0]);
        Assert.Equal(33, Match(0).Players[0].Life);

        Choose("Seats3");
        Assert.Equal(3, _store.Snapshot().SeatsAt(0));
        ScoreboardWindow board = null!;
        _ui.Do(() => board = new ScoreboardWindow(_model));
        var cards = _ui.Get(() => ((ItemsControl)board.FindName("Cards")).Items.Cast<MatchCard>().ToList());
        Assert.Equal((3, 3, 4), (cards.Count, cards[0].Players.Count, cards[1].Players.Count));
        Assert.True(Draws(board, "PodCardTemplate"));                 // a pod: the seats in a square
        Assert.Equal(("33", "Cmd damage\nPlayer 2 2"), (cards[0].Players[0].Life, cards[0].Players[0].Detail));

        for (int i = 0; i < 19; i++) _store.AdjustCommanderDamage(0, 2, 1, 1);
        _ui.Do(() => { });
        Assert.Equal((1.0, ""), (cards[0].Players[1].Opacity, cards[0].Players[1].Detail.Replace("Cmd damage\nPlayer 1 19", "")));
        _store.AdjustCommanderDamage(0, 2, 1, 2);                      // 21 from one commander: out, whatever the life total
        _ui.Do(() => { });
        Assert.Equal(("OUT", 0.4, "19"), (cards[0].Players[1].Detail, cards[0].Players[1].Opacity, cards[0].Players[1].Life));
        _ui.Do(() => board.Close());
    }

    [Fact]
    public void A_tournament_runs_from_the_tables_shown_to_the_champion()
    {
        Choose("TabTournament");
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (Shown(_window, "TournamentSetup"), Shown(_window, "TournamentRunning")));
        // Nothing is typed: the players are the people at the tables shown on the scoreboard. At first that is all twenty.
        Assert.Equal("40 players at 20 tables", Text("PlayerCountText"));
        string[] names = { "Ava", "Ben", "Carmen", "Dev", "Elena", "Felix", "Gus", "Hana" };
        for (int i = 0; i < 8; i++) _store.SetName(i / 2, i % 2 + 1, names[i]);
        _store.SetHidden(Enumerable.Range(4, 16), true);
        _store.SetHidden(Enumerable.Range(0, 4), true);
        _ui.Do(() => { });
        Assert.Equal(("No players yet", false), (Text("PlayerCountText"), _ui.Get(() => Find<Button>("StartTournamentButton").IsEnabled)));
        _store.SetHidden(Enumerable.Range(0, 4), false);
        _ui.Do(() => { });
        Assert.Equal("8 players at 4 tables", Text("PlayerCountText"));
        Assert.Equal(new[] { "Ava   v   Ben", "Carmen   v   Dev", "Elena   v   Felix", "Gus   v   Hana" },
            Inside<DockPanel>("SeatRows", row => (string?)row.Tag == "seats").Select(row => _ui.Get(() => row.Children.OfType<TextBlock>().Single().Text)));
        Choose("Rounds2"); Choose("Cut2");
        Assert.Contains("Round one is the tables as they sit now", Text("SetupPlanText"));
        Press("StartTournamentButton");

        var t = _store.Snapshot().Tournament!;
        Assert.Equal((8, Tournament.PhaseSwiss, 4), (t.Players.Count, t.Phase, t.Rounds[0].Pairings.Count));
        Assert.Equal(new[] { ("Ava", "Ben", 1), ("Carmen", "Dev", 2), ("Elena", "Felix", 3), ("Gus", "Hana", 4) },
            t.Rounds[0].Pairings.Select(p => (t.NameOf(p.P1), t.NameOf(p.P2), p.Table)));
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (Shown(_window, "TournamentSetup"), Shown(_window, "TournamentRunning")));
        Assert.Equal(4, Paging.Visible(_store.Snapshot()).Count);      // four tables seated, the other sixteen hidden
        Assert.Equal(("Round 1", t.NameOf(t.Rounds[0].Pairings[0].P1)), (Match(0).Title, Match(0).Players[0].Name));
        Assert.False(_ui.Get(() => Find<Button>("AdvanceButton").IsEnabled));
        Assert.False(_ui.Get(() => Find<RadioButton>("CommanderButton").IsEnabled));

        for (int i = 0; i < 4; i++) Report(i, 2, 0);
        Assert.True(_ui.Get(() => Find<Button>("AdvanceButton").IsEnabled));
        Assert.Equal("Start round 2", Text("AdvanceButton"));

        // Hit the wrong result: Reset takes it back, and the round waits for it again.
        Button Reset(int pairing) => Inside<Button>("PairingRows", b => (string?)b.Tag == "reset" + pairing)[0];
        Assert.True(_ui.Get(() => Reset(1).IsEnabled));
        Click(Reset(1));
        var cleared = _store.Snapshot().Tournament!.Rounds[0].Pairings[1];
        Assert.Equal((false, 0, 0), (cleared.Done, cleared.Wins1, cleared.Wins2));
        Assert.Equal((false, false), (_ui.Get(() => Find<Button>("AdvanceButton").IsEnabled), _ui.Get(() => Reset(1).IsEnabled)));
        string Score(int pairing) => _ui.Get(() => Inside<TextBlock>("PairingRows", b => (string?)b.Tag == "score" + pairing)[0].Text);
        Button Tool(string tag) => Inside<Button>("PairingRows", b => (string?)b.Tag == tag)[0];
        Assert.Equal("0 – 0", Score(1));

        // Best of three, game by game: 1 – 0, then 1 – 1 while they play the decider, and two wins end it.
        Click(Tool("game1:1"));
        Assert.Equal(("1 – 0", false, true), (Score(1), _store.Snapshot().Tournament!.Rounds[0].Pairings[1].Done, _ui.Get(() => Reset(1).IsEnabled)));
        Click(Tool("game1:2"));
        Assert.Equal(("1 – 1", false, false), (Score(1), _store.Snapshot().Tournament!.Rounds[0].Pairings[1].Done, _ui.Get(() => Find<Button>("AdvanceButton").IsEnabled)));
        Click(Tool("game1:1"));
        cleared = _store.Snapshot().Tournament!.Rounds[0].Pairings[1];
        Assert.Equal(("2 – 1", true, cleared.P1), (Score(1), cleared.Done, cleared.Winner));
        Assert.Equal((false, false, true), (_ui.Get(() => Tool("game1:2").IsEnabled), _ui.Get(() => Tool("end1").IsEnabled), _ui.Get(() => Find<Button>("AdvanceButton").IsEnabled)));

        // Out of time in a Swiss round: the match can end as it stands, level is a draw.
        Click(Reset(1));
        Click(Tool("game1:1")); Click(Tool("game1:2"));
        Click(Tool("end1"));
        cleared = _store.Snapshot().Tournament!.Rounds[0].Pairings[1];
        Assert.Equal((true, 1, 1, 0), (cleared.Done, cleared.Wins1, cleared.Wins2, cleared.Winner));
        Click(Reset(1));
        Report(1, 2, 0);
        Press("AdvanceButton");
        Assert.Equal(2, _store.Snapshot().Tournament!.Rounds.Count);
        for (int i = 0; i < 4; i++) Report(i, 1, 2);

        Assert.Equal("Start the final", Text("AdvanceButton"));
        Press("AdvanceButton");
        t = _store.Snapshot().Tournament!;
        Assert.Equal((Tournament.PhaseBracket, 1, "Final", 1), (t.Phase, t.Bracket[0].Pairings.Count, Match(0).Title, Paging.Visible(_store.Snapshot()).Count));
        // A final needs a winner: it cannot be ended while the games are level.
        Assert.False(_ui.Get(() => Inside<Button>("PairingRows", b => (string?)b.Tag == "end0")[0].IsEnabled));
        Click(Inside<Button>("PairingRows", b => (string?)b.Tag == "game0:1")[0]);
        Assert.True(_ui.Get(() => Inside<Button>("PairingRows", b => (string?)b.Tag == "end0")[0].IsEnabled));
        Click(Inside<Button>("PairingRows", b => (string?)b.Tag == "reset0")[0]);

        Choose("ViewTournament");
        Assert.Equal((DisplaySnapshot.Tournament, DisplaySnapshot.Tournament), (_model.View, _model.Display.Current.View));
        ScoreboardWindow board = null!;
        _ui.Do(() => board = new ScoreboardWindow(_model));
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (Shown(board, "TournamentView"), Shown(board, "LifeView")));
        Assert.True(_ui.Get(() => ((Canvas)board.FindName("TournamentView")).Children.Count) > 1);
        Assert.Equal("FINAL", _ui.Get(() => ((TextBlock)board.FindName("StageText")).Text));

        // The final is being played: each player's life total is beside their name in the bracket, and follows the table.
        List<string> Lives() => _ui.Get(() => Walk((Canvas)board.FindName("TournamentView")).OfType<StackPanel>()
            .Where(p => p.Children.Count == 2 && p.Children[0] is TextBlock { Text: "♥" }).Select(p => ((TextBlock)p.Children[1]).Text).ToList());
        Assert.Equal(new[] { "20", "20" }, Lives());
        _store.Adjust(0, 2, -6);
        _ui.Do(() => { });
        Assert.Equal(new[] { "20", "14" }, Lives());

        // After game one the bracket shows the games won so far in front of each life total: 1 and 0, then 1 and 1.
        List<string> Games() => _ui.Get(() => Walk((Canvas)board.FindName("TournamentView")).OfType<TextBlock>().Where(b => (string?)b.Tag == "games").Select(b => b.Text).ToList());
        Assert.Empty(Games());
        Click(Inside<Button>("PairingRows", b => (string?)b.Tag == "game0:2")[0]);
        Assert.Equal(new[] { "0", "1" }, Games());
        Assert.Equal(2, Lives().Count);                                // the life totals stay beside them
        Click(Inside<Button>("PairingRows", b => (string?)b.Tag == "game0:1")[0]);
        Assert.Equal(new[] { "1", "1" }, Games());
        Click(Inside<Button>("PairingRows", b => (string?)b.Tag == "reset0")[0]);

        Report(0, 2, 1);
        Assert.Empty(Lives());                                         // the result is in: the games won take their place
        Assert.Equal("Finish the tournament", Text("AdvanceButton"));
        Press("AdvanceButton");
        t = _store.Snapshot().Tournament!;
        Assert.Equal((Tournament.PhaseDone, t.Bracket[0].Pairings[0].P1), (t.Phase, t.Champion));
        Assert.Equal("CHAMPION: " + t.NameOf(t.Champion).ToUpperInvariant(), _ui.Get(() => ((TextBlock)board.FindName("StageText")).Text));

        Press("EndTournamentButton");
        Assert.Contains("End the tournament?", _asked);
        Assert.Null(_store.Snapshot().Tournament);
        Assert.Equal(DisplaySnapshot.Life, _model.View);               // nothing left to show: back to the life counters
        Assert.Equal((Visibility.Visible, Visibility.Visible), (Shown(board, "LifeView"), Shown(_window, "TournamentSetup")));
        // Everyone is back at the table they started at, so the next tournament can start straight away.
        Assert.Equal(("#1", "Ava", "Ben", 4), (Match(0).Title, Match(0).Players[0].Name, Match(0).Players[1].Name, Paging.Visible(_store.Snapshot()).Count));
        Assert.Equal("8 players at 4 tables", Text("PlayerCountText"));
        _ui.Do(() => board.Close());
    }

    [Fact]
    public void The_qr_codes_can_be_taken_off_the_scoreboard()
    {
        ScoreboardWindow board = null!;
        _ui.Do(() => board = new ScoreboardWindow(_model));
        string Foot() => _ui.Get(() => ((TextBlock)board.FindName("FootText")).Text);
        Assert.Equal(("Hide QR codes", Visibility.Visible), (Text("CodesButton"), Cards(board)[0].Players[0].QrVisibility));
        Assert.StartsWith("Scan your code", Foot());

        Press("CodesButton");
        Assert.True(_store.Snapshot().HideCodes);
        Assert.Equal(("Show QR codes", Visibility.Collapsed, ""), (Text("CodesButton"), Cards(board)[0].Players[1].QrVisibility, Foot()));
        Assert.True(_model.Display.Current.View == DisplaySnapshot.Life);

        Press("CodesButton");
        Assert.Equal(("Hide QR codes", Visibility.Visible), (Text("CodesButton"), Cards(board)[0].Players[0].QrVisibility));
        _ui.Do(() => board.Close());
    }

    [Fact]
    public void Commander_tables_can_all_be_set_to_two_players_at_once()
    {
        Choose("CommanderButton");
        Assert.Equal(4, _store.Snapshot().SeatsAt(5));
        Choose("Seats2");
        Assert.Equal((2, 4), (_store.Snapshot().SeatsAt(0), _store.Snapshot().SeatsAt(5)));
        Press("SeatsAllButton");
        Assert.Equal((2, 2, 2), (_store.Snapshot().SeatsAt(0), _store.Snapshot().SeatsAt(5), _store.Snapshot().SeatsAt(19)));

        // One against one, so a tournament can be started in Commander.
        Choose("TabTournament");
        Assert.Equal(("40 players at 20 tables", true), (Text("PlayerCountText"), _ui.Get(() => Find<Button>("StartTournamentButton").IsEnabled)));
        Assert.Contains("Commander, one against one", Text("SetupGameText"));
    }

    [Fact]
    public void A_rules_sheet_goes_on_the_scoreboard_and_one_button_brings_the_life_counters_back()
    {
        ScoreboardWindow board = null!;
        _ui.Do(() => board = new ScoreboardWindow(_model));
        Choose("TabRules");
        Choose("RulesCommander");
        Assert.Equal("Magic: Commander", Text("RulesTitle"));
        Assert.Equal((DisplaySnapshot.Life, Visibility.Collapsed), (_model.View, Shown(_window, "BackButton")));   // reading them does not change the screen

        Press("RulesShowButton");
        Assert.Equal((DisplaySnapshot.RulesView, "commander"), (_model.View, _model.Display.Current.Rules));
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (Shown(board, "RulesView"), Shown(board, "LifeView")));
        Assert.Equal(("MAGIC: COMMANDER", "", Rules.Note), _ui.Get(() => (((TextBlock)board.FindName("HeadText")).Text, ((TextBlock)board.FindName("PageText")).Text, ((TextBlock)board.FindName("FootText")).Text)));
        Assert.Equal(6, _ui.Get(() => ((Panel)board.FindName("RulesBody")).Children.Count));
        Assert.Equal((Visibility.Visible, "Back to life counters"), (Shown(_window, "BackButton"), Text("BackButton")));

        Choose("RulesYugioh");                                         // another sheet while showing: the screen follows
        Assert.Equal("YU-GI-OH!", _ui.Get(() => ((TextBlock)board.FindName("HeadText")).Text));

        Press("BackButton");
        Assert.Equal((DisplaySnapshot.Life, DisplaySnapshot.Life), (_model.View, _model.Display.Current.View));
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed), (Shown(board, "LifeView"), Shown(board, "RulesView"), Shown(_window, "BackButton")));
        _ui.Do(() => board.Close());
    }

    // ---------------------------------------------------------------- team games

    private List<MatchCard> Cards(ScoreboardWindow board) => _ui.Get(() => ((ItemsControl)board.FindName("Cards")).Items.Cast<MatchCard>().ToList());
    private bool Draws(ScoreboardWindow board, string template) =>
        _ui.Get(() => ReferenceEquals(((ItemsControl)board.FindName("Cards")).ItemTemplate, board.FindResource(template)));

    [Fact]
    public void Two_headed_giant_seats_two_heads_a_side_that_share_one_life_total()
    {
        Choose("GiantButton");
        Assert.Equal(new[] { "Switch to Two-Headed Giant?" }, _asked);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed), (Shown(_window, "PodPanel"), Shown(_window, "DuelPanel"), Shown(_window, "SeatsPanel")));
        Assert.Equal(("giant", "Page 1 of 7"), (_model.RulesSheet, Text("PageText")));

        Click(Inside<RepeatButton>("PodPanel", b => (string)b.Content == "−5")[0]);      // the first head: the whole team loses 5
        Assert.Equal(new[] { 25, 25, 30, 30 }, Match(0).Players.Take(4).Select(p => p.Life));
        var row = _ui.Get(() => (MatchRow)Find<ListBox>("MatchList").Items[0]);
        Assert.Equal(("Player 1 & Player 2  vs  Player 3 & Player 4", "25 – 30"), (row.Names, row.Life));

        ScoreboardWindow board = null!;
        _ui.Do(() => board = new ScoreboardWindow(_model));
        var cards = Cards(board);
        Assert.True(Draws(board, "GiantCardTemplate"));
        Assert.Equal((3, 4, "VS", "25"), (cards.Count, cards[0].Players.Count, cards[0].Middle, cards[0].Players[1].Life));
        Assert.NotSame(cards[0].Players[0].Edge, cards[0].Players[2].Edge);              // the two teams have their own colour

        _store.SetLife(0, 4, 0);
        _ui.Do(() => { });
        Assert.Equal(("PLAYER 1 & PLAYER 2 WIN", 0.35, 1.0), (cards[0].Middle, cards[0].Players[2].Opacity, cards[0].Players[0].Opacity));
        Assert.Equal(("−30", ""), (cards[0].Players[2].Delta, cards[0].Players[0].Delta));      // the team's one total fell by 30
        Assert.Equal(("TWO-HEADED GIANT", "30 LIFE A TEAM"), _ui.Get(() => (((TextBlock)board.FindName("HeadText")).Text, ((TextBlock)board.FindName("NoteText")).Text)));
        _ui.Do(() => board.Close());
    }

    [Fact]
    public void Kings_puts_each_king_behind_two_lords_and_shows_when_the_front_line_is_gone()
    {
        Choose("KingsButton");
        Assert.Equal(new[] { "Switch to Kings?" }, _asked);
        Assert.Equal((6, "Page 1 of 10", 3), (_store.Snapshot().SeatsAt(0), Text("PageText"), _ui.Get(() => Find<UniformGrid>("PodPanel").Columns)));
        Assert.False(_ui.Get(() => Find<Button>("StartTournamentButton").IsEnabled));

        // The king sits between his lords, so the first card in the window is a lord (player 2).
        Click(Inside<RepeatButton>("PodPanel", b => (string)b.Content == "−5")[0]);
        Assert.Equal((20, 15), (Match(0).Players[0].Life, Match(0).Players[1].Life));
        var row = _ui.Get(() => (MatchRow)Find<ListBox>("MatchList").Items[0]);
        Assert.Equal(("King Player 1  vs  King Player 4", "20 – 20"), (row.Names, row.Life));

        ScoreboardWindow board = null!;
        _ui.Do(() => board = new ScoreboardWindow(_model));
        var cards = Cards(board);
        Assert.True(Draws(board, "KingsCardTemplate"));
        Assert.Equal((2, 6, "⚔  FRONT LINE  ⚔"), (cards.Count, cards[0].Players.Count, cards[0].Middle));
        Assert.Equal(("♛ KING", "SHIELDED BY THE LORDS", "LORD", ""), (cards[0].Players[3].Role, cards[0].Players[3].Detail, cards[0].Players[4].Role, cards[0].Players[4].Detail));

        _store.SetLife(0, 5, 0);
        _ui.Do(() => { });
        Assert.Equal(("OUT", 0.35, "SHIELDED BY THE LORDS"), (cards[0].Players[4].Detail, cards[0].Players[4].Opacity, cards[0].Players[3].Detail));
        _store.SetLife(0, 6, -2);                                    // both lords down: the king can be attacked
        _ui.Do(() => { });
        Assert.Equal(("OPEN TO ATTACK", 1.0), (cards[0].Players[3].Detail, cards[0].Players[3].Opacity));

        _store.SetLife(0, 4, 0);                                     // the king falls and his team with him
        _ui.Do(() => { });
        Assert.Equal(("♛  KING PLAYER 1 WINS  ♛", "VICTORY", "DEFEATED", 0.35), (cards[0].Middle, cards[0].Players[0].Detail, cards[0].Players[3].Detail, cards[0].Players[3].Opacity));

        Choose("MagicButton");                                       // back to a duel: the usual cards again
        Assert.True(Draws(board, "CardTemplate"));
        Assert.Equal((5, 2), (Cards(board).Count, Cards(board)[0].Players.Count));
        _ui.Do(() => board.Close());
    }
    // WPF's own switch for "the mouse is over this": the tests turn it on without moving the real mouse.
    private static readonly DependencyPropertyKey MouseOver = (DependencyPropertyKey)typeof(UIElement)
        .GetField("IsMouseOverPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Visuals(child)) yield return deeper;
        }
    }

    /// <summary>Every button in the window as "text [tag]", and whether its face is still painted with the mouse over it.</summary>
    private List<(string Button, bool Painted)> UnderTheMouse() => _ui.Get(() =>
    {
        var root = (FrameworkElement)_window.Content;
        root.Measure(new Size(1500, 900));          // lays the window out, which builds the rows of the match list
        root.Arrange(new Rect(0, 0, 1500, 900));
        root.UpdateLayout();
        var found = new List<(string, bool)>();
        foreach (var button in Visuals(root).OfType<ButtonBase>().ToList())
        {
            button.ApplyTemplate();
            if (button.Template?.FindName("bd", button) is not Border face) continue;
            button.SetValue(MouseOver, true);
            found.Add(($"{button.Content} [{button.Tag as string}]", face.Background != null));
            button.SetValue(MouseOver, false);
        }
        return found;
    });

    [Fact]
    public void A_button_under_the_mouse_keeps_its_face_so_the_click_still_lands()
    {
        // A face with no background only catches the mouse on its text: the button flickers and clicks beside the text are lost.
        var duel = UnderTheMouse();
        Assert.Contains(duel, b => b.Button == "−5 [1:-big]");
        Assert.Contains(duel, b => b.Button.StartsWith("Hide [", StringComparison.Ordinal));
        Assert.Empty(duel.Where(b => !b.Painted).Select(b => b.Button));

        Press("CommanderButton");
        var pod = UnderTheMouse();
        Assert.Contains(pod, b => b.Button == "+ []");
        Assert.Empty(pod.Where(b => !b.Painted).Select(b => b.Button));

        Press("MagicButton");
        string[] names = { "Ava", "Ben", "Carmen", "Dev" };
        for (int i = 0; i < 4; i++) _store.SetName(i / 2, i % 2 + 1, names[i]);
        _store.SetHidden(Enumerable.Range(2, 18), true);
        _ui.Do(() => { });
        Press("StartTournamentButton");
        Assert.NotNull(_store.Snapshot().Tournament);
        Choose("TabTournament");
        var tournament = UnderTheMouse();
        Assert.Contains(tournament, b => b.Button == "Game won [game0:1]");
        Assert.Contains(tournament, b => b.Button == "Reset [reset0]");
        Assert.Empty(tournament.Where(b => !b.Painted).Select(b => b.Button));
    }
    [Fact]
    public void Phones_holding_seats_show_on_their_match_and_the_operator_can_free_them()
    {
        Assert.Equal(Visibility.Collapsed, Shown(_window, "PhonesRow"));
        _store.SetName(0, 1, "Ava");
        var (_, token) = _store.Locks.Claim(0, 1, null);
        _store.Locks.Claim(0, SeatLocks.WholeTable, null);
        _ui.Do(() => { });
        Assert.Equal(Visibility.Visible, Shown(_window, "PhonesRow"));
        Assert.Equal(new[] { "PHONES", "Whole table", "Ava" }, Inside<TextBlock>("PhonesRow").Select(b => _ui.Get(() => b.Text)).Where(s => s != "Free").ToArray());

        Click(Inside<Button>("PhonesRow", b => (string?)b.Tag == "free1")[0]);
        Assert.Equal((SeatLocks.Freed, (string?)null), _store.Locks.Claim(0, 1, token));
        Assert.Equal(new[] { SeatLocks.WholeTable }, _store.Locks.Held(0));
        Assert.Equal(new[] { "phone0" }, Inside<Border>("PhonesRow").Select(b => _ui.Get(() => (string?)b.Tag)).ToArray());

        _ui.Do(() => Find<ListBox>("MatchList").SelectedIndex = 1);           // a table no phone holds
        Assert.Equal(Visibility.Collapsed, Shown(_window, "PhonesRow"));
    }
}
