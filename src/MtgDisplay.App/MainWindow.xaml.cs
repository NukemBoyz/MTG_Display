using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MtgDisplay.Core;

namespace MtgDisplay.App;

/// <summary>The operator console: every match on the left, the picked match and the scoreboard controls on the right.</summary>
public partial class MainWindow : Window
{
    private readonly AppModel _model;
    private readonly List<MatchRow> _rows = Enumerable.Range(0, GameState.MatchCount).Select(i => new MatchRow(i)).ToList();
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

        AddressText.Text = model.Origin;
        CopyAddressButton.Click += (_, _) => Copy(model.Origin, CopyAddressButton, "Copy");
        MatchList.ItemsSource = _rows;
        MatchList.SelectedIndex = 0;
        MatchList.SelectionChanged += (_, _) =>
        {
            if (MatchList.SelectedIndex < 0) return;
            _selected = MatchList.SelectedIndex;
            RenderMatch(everything: true);
        };

        MagicButton.Click += (_, _) => ChooseGame(GameState.Magic);
        YugiohButton.Click += (_, _) => ChooseGame(GameState.YuGiOh);
        ShowAllButton.Click += (_, _) => model.Store.ShowAll();
        ResetEverythingButton.Click += (_, _) =>
        {
            if (WindowTools.Confirm(this, "Reset everything?",
                    "All 20 matches go back to how they started: titles and player names are cleared, every life total is reset and hidden matches are shown again. This cannot be undone.",
                    "Reset everything", danger: true))
                model.Store.ResetEverything();
        };

        // the picked match
        TitleBox.TextChanged += (_, _) => { if (!_loading) model.Store.SetTitle(_selected, TitleBox.Text); };
        Name1Box.TextChanged += (_, _) => { if (!_loading) model.Store.SetName(_selected, 1, Name1Box.Text); };
        Name2Box.TextChanged += (_, _) => { if (!_loading) model.Store.SetName(_selected, 2, Name2Box.Text); };
        foreach (var box in new[] { TitleBox, Name1Box, Name2Box })
        {
            box.GotKeyboardFocus += (_, _) => box.SelectAll();
            box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) LeaveField(); };
            box.LostKeyboardFocus += (_, _) => RenderMatch(everything: false);   // an emptied field shows its default again
        }
        WireLife(Life1Box, 1);
        WireLife(Life2Box, 2);
        foreach (var button in new[] { Down1Big, Down1Small, Up1Small, Up1Big, Down2Big, Down2Small, Up2Small, Up2Big })
            button.Click += Step_Click;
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
        PreviousPageButton.Click += (_, _) => model.PreviousPage();
        NextPageButton.Click += (_, _) => model.NextPage();
        foreach (var choice in new[] { CycleOff, Cycle15, Cycle30, Cycle60 })
            choice.Click += (_, _) => model.SetCycle(int.Parse((string)choice.Tag, CultureInfo.InvariantCulture));
        HidePageButton.Click += (_, _) => model.Store.SetHidden(model.PageMatches, true);
        ResetPageButton.Click += (_, _) =>
        {
            var matches = model.PageMatches;
            if (matches.Count > 0 && WindowTools.Confirm(this, "Reset life on this page?",
                    $"Both players of the {Count(matches.Count, "match", "matches")} on this scoreboard page go back to {GameState.StartingLife(model.State.LifeMode)} life. Names and titles stay.",
                    "Reset life"))
                model.Store.ResetLife(matches);
        };

        model.Updated += Render;
        Render();
    }

    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    // ---------------------------------------------------------------- drawing

    private void Render()
    {
        var state = _model.State;
        _loading = true;
        try
        {
            MagicButton.IsChecked = state.LifeMode != GameState.YuGiOh;
            YugiohButton.IsChecked = state.LifeMode == GameState.YuGiOh;

            var onPage = _model.PageMatches.ToHashSet();
            for (int i = 0; i < _rows.Count; i++) _rows[i].Update(state.Matches[i], onPage.Contains(i));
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
            HidePageButton.IsEnabled = ResetPageButton.IsEnabled = shown > 0;
            BoardButton.Content = _board == null ? "Open scoreboard" : "Close scoreboard";
            BoardButton.Style = (Style)FindResource(_board == null ? "Primary" : typeof(Button));
            FullScreenButton.IsEnabled = _board != null;
            FullScreenButton.Content = _board?.IsFullScreen == true ? "Leave full screen" : "Full screen";
        }
        finally { _loading = false; }
        RenderMatch(everything: false);
    }

    /// <summary>Fills in the picked match. A field being typed in is left alone unless <paramref name="everything"/>.</summary>
    private void RenderMatch(bool everything)
    {
        var state = _model.State;
        var match = state.Matches[_selected];
        _loading = true;
        try
        {
            MatchBadge.Background = MatchColors.AccentBrush(_selected);
            MatchBadgeText.Text = (_selected + 1).ToString(CultureInfo.InvariantCulture);
            MatchHeading.Text = GameState.IsDefaultTitle(match.Title, _selected) ? $"Match {_selected + 1}" : $"Match {_selected + 1}  ·  {match.Title}";
            int page = Paging.PageOf(state, _selected);
            MatchStatus.Text = match.Hidden ? "Hidden from the scoreboard"
                : page == _model.Page ? "On the scoreboard now"
                : $"On scoreboard page {page + 1}";
            HideMatchButton.Content = match.Hidden ? "Show on scoreboard" : "Hide from scoreboard";
            GoToPageButton.Visibility = !match.Hidden && page != _model.Page ? Visibility.Visible : Visibility.Collapsed;

            SetText(TitleBox, match.Title, everything);
            SetText(Name1Box, match.Players[0].Name, everything);
            SetText(Name2Box, match.Players[1].Name, everything);
            SetText(Life1Box, match.Players[0].Life.ToString(CultureInfo.InvariantCulture), everything);
            SetText(Life2Box, match.Players[1].Life.ToString(CultureInfo.InvariantCulture), everything);
            Life1Box.Foreground = AppModel.LifeBrush(match.Players[0].Life, state.LifeMode, _textMain);
            Life2Box.Foreground = AppModel.LifeBrush(match.Players[1].Life, state.LifeMode, _textMain);

            var (small, big) = _model.Steps;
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

    private static void SetText(TextBox box, string text, bool always)
    {
        if ((always || !box.IsKeyboardFocused) && box.Text != text) box.Text = text;
    }

    // ---------------------------------------------------------------- the picked match

    private void LeaveField()
    {
        MatchList.Focus();
        Keyboard.Focus(MatchList);
    }

    private void WireLife(TextBox box, int player)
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

    private void Step_Click(object sender, RoutedEventArgs e)
    {
        string tag = (string)((FrameworkElement)sender).Tag;      // "1:-big", "2:+small"
        int player = tag[0] == '2' ? 2 : 1;
        var (small, big) = _model.Steps;
        int amount = tag.EndsWith("big", StringComparison.Ordinal) ? big : small;
        _model.Store.Adjust(_selected, player, tag[2] == '-' ? -amount : amount);
    }

    private void RowToggle_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is MatchRow row) _model.Store.SetHidden(row.Index, row.Shown);
    }

    private void ChooseGame(string mode)
    {
        if (_loading || _model.State.LifeMode == mode) return;
        int life = GameState.StartingLife(mode);
        string name = mode == GameState.YuGiOh ? "Yu-Gi-Oh" : "Magic";
        if (WindowTools.Confirm(this, $"Switch to {name}?",
                $"Every life total in all 20 matches is set to {life} right now, and resets use {life} from here on. Names and titles stay.",
                $"Switch to {name}"))
            _model.Store.SetLifeMode(mode);
        else Render();      // put the choice back
    }

    private static void Copy(string text, Button button, string label)
    {
        try { Clipboard.SetText(text); button.Content = "Copied"; }
        catch (System.Runtime.InteropServices.COMException) { button.Content = "Could not copy"; }   // another program has the clipboard open
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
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

    public void SavePictures(string folder)
    {
        WindowTools.SavePng(this, Path.Combine(folder, "operator.png"));
        if (_board != null) WindowTools.SavePng(_board, Path.Combine(folder, "scoreboard.png"));
    }

    public void CloseWithoutAsking()
    {
        _closeNow = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closeNow && !WindowTools.Confirm(this, "Stop MTG Display?",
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
