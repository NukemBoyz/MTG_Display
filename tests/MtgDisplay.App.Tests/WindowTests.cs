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
}
