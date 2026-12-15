using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MtgDisplay.Core;

namespace MtgDisplay.App;

// The Tournament and Rules tabs of the operator console.
public partial class MainWindow
{
    private string? _seatsDrawn;            // the player list of the setup page as it was last drawn
    private string? _tournamentDrawn;       // the tournament as it was last drawn, so phone life changes do not rebuild the rows
    private string? _rulesDrawn;

    private Brush Accent => (Brush)FindResource("Accent");

    // ---------------------------------------------------------------- tournament: setting one up

    private int PickedRounds => Picked(RoundsAuto, Rounds2, Rounds3, Rounds4, Rounds5, Rounds6);
    private int PickedCut => Picked(CutNone, Cut2, Cut4, Cut8);

    private void WireTournament()
    {
        foreach (var choice in new[] { FormatSwiss, FormatKnockout, RoundsAuto, Rounds2, Rounds3, Rounds4, Rounds5, Rounds6, CutNone, Cut2, Cut4, Cut8, SeedSeated, SeedRandom })
            choice.Click += (_, _) => RenderSetup();
        StartTournamentButton.Click += (_, _) =>
        {
            string? problem = _model.Store.StartTournament(EventNameBox.Text,
                FormatKnockout.IsChecked == true ? Tournament.Knockout : Tournament.Swiss, PickedRounds, PickedCut, random: SeedRandom.IsChecked == true);
            SetupProblemText.Text = problem ?? "";
            SetupProblemText.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        };
        AdvanceButton.Click += (_, _) => _model.Store.AdvanceTournament();
        EndTournamentButton.Click += (_, _) =>
        {
            var t = _model.State.Tournament;
            if (t == null) return;
            string after = t.Before.Count > 0
                ? "Everyone goes back to the table they started at, with fresh life totals."
                : "The tables keep the names and life totals they have.";
            string body = t.Phase == Tournament.PhaseDone
                ? "The results are cleared so a new tournament can be set up. " + after
                : "The tournament stops here and its pairings and results are cleared. " + after + " This cannot be undone.";
            if (WindowTools.Confirm(this, "End the tournament?", body, "End tournament", danger: t.Phase != Tournament.PhaseDone))
                _model.Store.EndTournament();
        };
    }

    private static int Picked(params RadioButton[] choices) =>
        int.Parse((string)(choices.FirstOrDefault(c => c.IsChecked == true) ?? choices[0]).Tag, CultureInfo.InvariantCulture);

    private void RenderSetup()
    {
        if (SeatRows == null || SetupPlanText == null) return;       // the window is still being built
        var state = _model.State;
        var seats = state.TournamentSeats();
        int players = seats.Count, tables = seats.Select(s => s.Table).Distinct().Count();
        bool knockout = FormatKnockout.IsChecked == true;
        bool wrongGame = !GameState.HasTournaments(state.LifeMode);      // the team games: no tournament
        bool commander = state.LifeMode == GameState.Commander;

        DrawSeatRows(state, seats);
        PlayerCountText.Text = players == 0 ? "No players yet" : $"{Count(players, "player", "players")} at {Count(tables, "table", "tables")}";
        SetupGameText.Text = wrongGame ? $"{GameState.GameName(state.LifeMode)} is being played"
            : commander ? "Commander, one against one, matches are best of three"
            : $"{GameState.GameName(state.LifeMode)}, matches are best of three";
        SwissOptions.Visibility = knockout ? Visibility.Collapsed : Visibility.Visible;
        FormatHint.Text = knockout
            ? "Lose a match and you are out. Every table plays in the first round."
            : "Everybody plays every round against someone with a similar record. Then the best players go into a knockout bracket.";

        bool ok = !wrongGame && players >= 2 && players <= Tournament.MaxPlayers;
        string plan = wrongGame ? "Tournaments are one against one: Magic, Yu-Gi-Oh or Commander. Switch the game (top right) to start one."
            : players < 2 ? "Show at least one table on the scoreboard (Life counters tab). Its players are the tournament's players."
            : players > Tournament.MaxPlayers ? $"There are {GameState.MatchCount} tables, so at most {Tournament.MaxPlayers} players. Hide some tables."
            : knockout ? KnockoutPlan(players) : SwissPlan(players);
        if (ok)
            plan += (SeedSeated.IsChecked == true ? " Round one is the tables as they sit now" : " Round one is drawn at random") + ", with fresh life totals."
                + (commander && seats.GroupBy(s => s.Table).Any(g => g.Count() > 2) ? " Tables with more than two players are split into one-against-one matches." : "")
                + " Ending the tournament puts everyone back where they sat.";
        SetupPlanText.Text = plan;
        StartTournamentButton.IsEnabled = ok;
    }

    /// <summary>The player list: one line for each table shown, with the people sitting at it.</summary>
    private void DrawSeatRows(GameState state, List<(string Name, int Table)> seats)
    {
        string drawn = string.Join("\n", seats.Select(s => s.Table.ToString(CultureInfo.InvariantCulture) + "\t" + s.Name)) + "\n" + string.Join("\t", state.Matches.Select(m => m.Title));
        if (drawn == _seatsDrawn) return;
        _seatsDrawn = drawn;
        SeatRows.Children.Clear();
        foreach (var table in seats.GroupBy(s => s.Table))
        {
            var row = new DockPanel { MinHeight = 34, Tag = "seats" };
            var badge = new Border
            {
                Width = 30, Height = 24, CornerRadius = new CornerRadius(6), Background = MatchColors.AccentBrush(table.Key - 1), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = table.Key.ToString(CultureInfo.InvariantCulture), Foreground = new SolidColorBrush(Color.FromRgb(13, 15, 19)), FontWeight = FontWeights.Bold, FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            row.Children.Add(new TextBlock
            {
                Text = string.Join(table.Count() == 2 ? "   v   " : "  ·  ", table.Select(s => s.Name)), FontSize = 15, Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            SeatRows.Children.Add(row);
        }
        if (seats.Count == 0)
            SeatRows.Children.Add(new TextBlock { Text = "Every table is hidden.", Style = (Style)FindResource("Dim"), Margin = new Thickness(0, 8, 0, 0) });
    }

    private static string KnockoutPlan(int players)
    {
        int matches = players / 2, rounds = Tournament.BracketCounts((players + 1) / 2).Count;
        return $"{players} players: {Count(matches, "match", "matches")} at once in the first round, {Count(rounds, "round", "rounds")} to the champion."
            + (players % 2 == 1 ? " One player sits the first round out." : "");
    }

    private string SwissPlan(int players)
    {
        int rounds = PickedRounds;
        if (rounds == 0) rounds = Tournament.SuggestedRounds(players);
        int cut = Math.Min(PickedCut, players);
        return $"{players} players: {Count(rounds, "Swiss round", "Swiss rounds")} at {Count(players / 2, "table", "tables")}"
            + (players % 2 == 1 ? ", with one player on a bye each round" : "")
            + (cut >= 2 ? $", then the top {cut} in a bracket." : ". The leader after the last round wins.");
    }

    // ---------------------------------------------------------------- tournament: running it

    private void RenderTournament()
    {
        var t = _model.State.Tournament;
        TournamentSetup.Visibility = t == null ? Visibility.Visible : Visibility.Collapsed;
        TournamentRunning.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
        if (t == null)
        {
            _tournamentDrawn = null;
            RenderSetup();
            return;
        }
        string now = t.Signature();
        if (now == _tournamentDrawn) return;
        _tournamentDrawn = now;

        TournamentTitle.Text = t.Name;
        TournamentStage.Text = t.StageName + "  ·  " + Count(t.Players.Count, "player", "players");
        AdvanceButton.Content = t.NextStep ?? "";
        AdvanceButton.Visibility = t.NextStep == null ? Visibility.Collapsed : Visibility.Visible;
        AdvanceButton.IsEnabled = t.CurrentRoundComplete;

        PairingRows.Children.Clear();
        var round = t.CurrentRound;
        if (round == null)
        {
            TournamentNote.Text = "The tournament is over. End it to set up a new one.";
            PairingRows.Children.Add(Caption("Champion", 18));
            PairingRows.Children.Add(new TextBlock { Text = t.NameOf(t.Champion), FontSize = 44, FontWeight = FontWeights.Bold, Foreground = Accent, TextWrapping = TextWrapping.Wrap });
        }
        else
        {
            int open = round.Pairings.Count(p => !p.Done);
            TournamentNote.Text = open == 0
                ? "Every result is in. A result can still be changed until the next step is started."
                : $"Press Game won each time a player wins a game. A match is over at two wins (best of three). {Count(open, "match", "matches")} still to finish.";
            for (int i = 0; i < round.Pairings.Count; i++) PairingRows.Children.Add(PairingRow(t, round.Pairings[i], i));
        }

        bool bracket = t.Bracket.Count > 0;
        StandingsTitle.Text = bracket ? "Bracket" : "Standings";
        StandingsHint.Text = bracket ? "Games won in each match" : "Record, points and opponents' win % (the tiebreaker)";
        StandingRows.Children.Clear();
        if (bracket) DrawBracketList(t);
        if (t.Format == Tournament.Swiss)
            foreach (var s in t.Standings()) StandingRows.Children.Add(StandingRow(t, s));
    }

    /// <summary>The bracket as a list: every round so far with its matches, one line each.</summary>
    private void DrawBracketList(Tournament t)
    {
        foreach (var r in t.Bracket)
        {
            StandingRows.Children.Add(Caption(Tournament.BracketRoundName(r.Pairings.Count, plural: r.Pairings.Count > 1).ToUpperInvariant(), 8));
            foreach (var p in r.Pairings.Where(p => p.P1 != 0))
                StandingRows.Children.Add(new TextBlock
                {
                    Text = t.Line(p) + (!p.IsBye && !p.Done && p.Started ? "  ·  playing" : ""),
                    FontSize = 15, Margin = new Thickness(0, 3, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis,
                });
        }
        if (t.Format == Tournament.Swiss) StandingRows.Children.Add(Caption("AFTER THE SWISS ROUNDS", 16));
    }

    /// <summary>A small heading above a group of rows.</summary>
    private TextBlock Caption(string text, double top) => new() { Text = text, Style = (Style)FindResource("Caption"), Margin = new Thickness(0, top, 0, 4) };

    /// <summary>Greyed words in a pairing's row.</summary>
    private TextBlock Dim(string text) => new() { Text = text, Style = (Style)FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>One match of the round being played: the table, the two players, the scoring buttons and the tools.</summary>
    private FrameworkElement PairingRow(Tournament t, Pairing p, int index)
    {
        var star = new GridLength(1, GridUnitType.Star);
        var grid = new Grid { MinHeight = 56 };
        foreach (var width in new[] { new GridLength(78), star, GridLength.Auto, star, GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        T Place<T>(T element, int column) where T : UIElement { Grid.SetColumn(element, column); grid.Children.Add(element); return element; }
        void Name(int id, int column, bool won) => Place(new TextBlock
        {
            Text = t.NameOf(id), FontSize = 16, FontWeight = won ? FontWeights.Bold : FontWeights.SemiBold, Foreground = won ? Accent : _textMain,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = column == 1 ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(12, 0, 12, 0),
        }, column);

        var table = Place(Dim(p.IsBye ? "Bye" : $"Table {p.Table}"), 0);
        table.FontWeight = FontWeights.SemiBold;
        if (p.IsBye)
        {
            Name(Math.Max(p.P1, p.P2), 1, won: false);
            Place(Dim("sits this round out and gets the win"), 2).Margin = new Thickness(4, 0, 0, 0);
        }
        else
        {
            Name(p.P1, 1, p.Winner == p.P1);
            Place(ScoreButtons(t, p, index), 2);
            Name(p.P2, 3, p.Winner == p.P2);
            Place(MatchTools(t, p, index), 4);
        }
        return new Border { BorderBrush = (Brush)FindResource("PanelBorder"), BorderThickness = new Thickness(0, 0, 0, 1), Child = grid, Tag = "pairing" };
    }

    /// <summary>Scored game by game: "Game won" beside each player, the games so far between them.</summary>
    private StackPanel ScoreButtons(Tournament t, Pairing p, int index)
    {
        Button Game(int player, int id)
        {
            var game = new Button
            {
                Content = "Game won", MinWidth = 104, MinHeight = 40, Padding = new Thickness(10, 0, 10, 0), IsEnabled = !p.Done,
                Tag = $"game{index}:{player}", ToolTip = p.Done ? "This match is over. Reset it to score it again." : $"{t.NameOf(id)} won a game",
            };
            game.Click += (_, _) => _model.Store.AddGame(index, player);
            return game;
        }
        var score = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        score.Children.Add(Game(1, p.P1));
        score.Children.Add(new TextBlock
        {
            Text = $"{p.Wins1} – {p.Wins2}", FontSize = 22, FontWeight = FontWeights.Bold, MinWidth = 84, TextAlignment = TextAlignment.Center, Tag = $"score{index}",
            VerticalAlignment = VerticalAlignment.Center, Foreground = p.Done ? Accent : p.Started ? _textMain : (Brush)FindResource("TextDim"),
            ToolTip = p.Done ? "Final score in games" : "Games won so far, best of three",
        });
        score.Children.Add(Game(2, p.P2));
        return score;
    }

    /// <summary>End match, for when time runs out, and Reset, for the wrong button pressed.</summary>
    private StackPanel MatchTools(Tournament t, Pairing p, int index)
    {
        // Out of time: the match ends as it stands. A bracket match needs a winner, so not while it is level.
        bool level = p.Wins1 == p.Wins2, canEnd = !p.Done && !(level && t.Phase == Tournament.PhaseBracket);
        string endTip = p.Done ? "This match is over" : !canEnd ? "A bracket match needs a winner"
            : level ? "Out of time: the match ends as a draw" : "Out of time: the match ends with the score as it stands";
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tools.Children.Add(RowTool("End match", $"end{index}", endTip, canEnd, () => _model.Store.EndMatch(index)));
        // Pressed the wrong one? Reset puts the match back to 0 – 0, not played yet.
        tools.Children.Add(RowTool("Reset", $"reset{index}", "Back to 0 – 0: the match is not played yet", p.Scored, () => _model.Store.ClearResult(index)));
        return tools;
    }

    /// <summary>A small quiet button at the end of a pairing's row, greyed out while it cannot be used.</summary>
    private Button RowTool(string content, string tag, string tip, bool enabled, Action click)
    {
        var button = new Button
        {
            Content = content, Style = (Style)FindResource("Quiet"), MinHeight = 34, Padding = new Thickness(10, 0, 10, 0), FontSize = 13, Tag = tag,
            IsEnabled = enabled, Opacity = enabled ? 1 : 0.35, ToolTip = tip,
        };
        button.Click += (_, _) => click();
        return button;
    }

    private FrameworkElement StandingRow(Tournament t, Standing s)
    {
        var grid = new Grid { MinHeight = 36, Opacity = s.Dropped ? 0.5 : 1 };
        foreach (double width in new double[] { 30, -1, 52, 40, 46 })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        void Cell(string text, int column, bool dim = false, bool right = false)
        {
            var cell = new TextBlock
            {
                Text = text, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            if (dim) cell.Style = (Style)FindResource("Dim");
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }
        Cell(s.Rank.ToString(CultureInfo.InvariantCulture), 0, dim: true);
        Cell(s.Dropped ? s.Name + "  (dropped)" : s.Name, 1);
        Cell(s.Record, 2, dim: true, right: true);
        Cell(s.Points.ToString(CultureInfo.InvariantCulture), 3, right: true);
        Cell(Math.Round(s.OpponentWin * 100).ToString(CultureInfo.InvariantCulture) + "%", 4, dim: true, right: true);
        if (t.Phase == Tournament.PhaseSwiss)
        {
            var drop = new Button
            {
                Content = s.Dropped ? "Undo" : "Drop", Style = (Style)FindResource("Quiet"), MinHeight = 30, Padding = new Thickness(8, 0, 8, 0), FontSize = 12,
                Margin = new Thickness(6, 0, 0, 0), ToolTip = s.Dropped ? "Put this player back in" : "This player has left: do not pair them again",
            };
            drop.Click += (_, _) => _model.Store.DropPlayer(s.Id, !s.Dropped);
            Grid.SetColumn(drop, 5);
            grid.Children.Add(drop);
        }
        return grid;
    }

    // ---------------------------------------------------------------- rules

    private RadioButton[] RulesChoices => new[] { RulesMtg, RulesCommander, RulesGiant, RulesKings, RulesYugioh };

    private void WireRules()
    {
        foreach (var choice in RulesChoices)
            choice.Click += (_, _) => _model.PickRules((string)choice.Tag);
        RulesShowButton.Click += (_, _) =>
        {
            if (_model.View == DisplaySnapshot.RulesView) _model.BackFromRules();
            else _model.SetView(DisplaySnapshot.RulesView);
        };
        RulesNote.Text = Rules.Note;
    }

    private void RenderRules()
    {
        var sheet = Rules.Sheet(_model.RulesSheet);
        foreach (var choice in RulesChoices) choice.IsChecked = sheet?.Id == (string)choice.Tag;
        bool showing = _model.View == DisplaySnapshot.RulesView;
        RulesShowButton.Content = showing ? BackLabel : "Show on the scoreboard";
        RulesShowButton.ToolTip = showing ? "The scoreboard is showing these rules now" : "Put this sheet on the scoreboard screen";
        if (sheet == null || sheet.Id == _rulesDrawn) return;
        _rulesDrawn = sheet.Id;

        RulesTitle.Text = sheet.Title;
        RulesSummary.Text = sheet.Summary;
        RulesBody.Children.Clear();
        foreach (var section in sheet.Sections)
        {
            var lines = new StackPanel();
            lines.Children.Add(new TextBlock { Text = section.Heading, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Accent, Margin = new Thickness(0, 0, 0, 6) });
            foreach (string point in section.Points)
                lines.Children.Add(new TextBlock { Text = "•  " + point, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20, Margin = new Thickness(0, 0, 0, 6) });
            RulesBody.Children.Add(new Border { Style = (Style)FindResource("Raised"), Margin = new Thickness(6), Padding = new Thickness(16, 12, 16, 8), Child = lines });
        }
    }
}
