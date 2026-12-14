using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

        _ui.Do(() => _model.NextPage());
        cards = _ui.Get(() => ((ItemsControl)board.FindName("Cards")).Items.Cast<MatchCard>().ToList());
        Assert.Equal("#6", cards[0].Title);
        Assert.Equal("PAGE 2 OF 4", _ui.Get(() => ((TextBlock)board.FindName("PageText")).Text));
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

    private void Report(int pairing, int wins1, int wins2) => Click(Inside<RadioButton>("PairingRows", b => (string)b.Tag == $"{pairing}:{wins1}:{wins2}")[0]);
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
        Assert.Equal((3, 3, 4, 2), (cards.Count, cards[0].Players.Count, cards[1].Players.Count, cards[0].Columns));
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
    public void A_tournament_runs_from_the_player_list_to_the_champion()
    {
        Choose("TabTournament");
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (Shown(_window, "TournamentSetup"), Shown(_window, "TournamentRunning")));
        Assert.False(_ui.Get(() => Find<Button>("StartTournamentButton").IsEnabled));
        _ui.Do(() => Find<TextBox>("PlayersBox").Text = "Ava\nBen\nCarmen\nDev\nElena\nFelix\nGus\nHana\n\n");
        Assert.Contains("8 players", Text("PlayerCountText"));
        Choose("Rounds2"); Choose("Cut2");
        Press("StartTournamentButton");

        var t = _store.Snapshot().Tournament!;
        Assert.Equal((8, Tournament.PhaseSwiss, 4), (t.Players.Count, t.Phase, t.Rounds[0].Pairings.Count));
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (Shown(_window, "TournamentSetup"), Shown(_window, "TournamentRunning")));
        Assert.Equal(4, Paging.Visible(_store.Snapshot()).Count);      // four tables seated, the other sixteen hidden
        Assert.Equal(("Round 1", t.NameOf(t.Rounds[0].Pairings[0].P1)), (Match(0).Title, Match(0).Players[0].Name));
        Assert.False(_ui.Get(() => Find<Button>("AdvanceButton").IsEnabled));
        Assert.False(_ui.Get(() => Find<RadioButton>("CommanderButton").IsEnabled));

        for (int i = 0; i < 4; i++) Report(i, 2, 0);
        Assert.True(_ui.Get(() => Find<Button>("AdvanceButton").IsEnabled));
        Assert.Equal("Start round 2", Text("AdvanceButton"));
        Press("AdvanceButton");
        Assert.Equal(2, _store.Snapshot().Tournament!.Rounds.Count);
        for (int i = 0; i < 4; i++) Report(i, 1, 2);

        Assert.Equal("Start the final", Text("AdvanceButton"));
        Press("AdvanceButton");
        t = _store.Snapshot().Tournament!;
        Assert.Equal((Tournament.PhaseBracket, 1, "Final", 1), (t.Phase, t.Bracket[0].Pairings.Count, Match(0).Title, Paging.Visible(_store.Snapshot()).Count));
        Assert.Empty(Inside<RadioButton>("PairingRows", b => (string)b.Content == "Draw"));   // a final needs a winner

        Choose("ViewTournament");
        Assert.Equal((DisplaySnapshot.Tournament, DisplaySnapshot.Tournament), (_model.View, _model.Display.Current.View));
        ScoreboardWindow board = null!;
        _ui.Do(() => board = new ScoreboardWindow(_model));
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (Shown(board, "TournamentView"), Shown(board, "LifeView")));
        Assert.True(_ui.Get(() => ((Canvas)board.FindName("TournamentView")).Children.Count) > 1);
        Assert.Equal("FINAL", _ui.Get(() => ((TextBlock)board.FindName("StageText")).Text));

        Report(0, 2, 1);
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
        _ui.Do(() => board.Close());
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
        Assert.Equal("MAGIC: COMMANDER", _ui.Get(() => ((TextBlock)board.FindName("PageText")).Text));
        Assert.Equal(6, _ui.Get(() => ((Panel)board.FindName("RulesBody")).Children.Count));
        Assert.Equal((Visibility.Visible, "Back to life counters"), (Shown(_window, "BackButton"), Text("BackButton")));

        Choose("RulesYugioh");                                         // another sheet while showing: the screen follows
        Assert.Equal("YU-GI-OH!", _ui.Get(() => ((TextBlock)board.FindName("PageText")).Text));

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
}
