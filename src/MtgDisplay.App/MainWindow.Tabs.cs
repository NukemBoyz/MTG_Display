using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MtgDisplay.Core;

namespace MtgDisplay.App;

// The Tournament and Rules tabs of the operator console.
public partial class MainWindow
{
    /// <summary>The results the operator can pick for a match: games won by the player on the left and on the right.</summary>
    private static readonly (string Label, int Wins1, int Wins2)[] Results =
    {
        ("2–0", 2, 0), ("2–1", 2, 1), ("1–0", 1, 0), ("Draw", 1, 1), ("0–1", 0, 1), ("1–2", 1, 2), ("0–2", 0, 2),
    };

    private string? _tournamentDrawn;       // the tournament as it was last drawn, so phone life changes do not rebuild the rows
    private string? _rulesDrawn;

    // ---------------------------------------------------------------- tournament: setting one up

    private void WireTournament()
    {
        PlayersBox.TextChanged += (_, _) => RenderSetup();
        foreach (var choice in new[] { FormatSwiss, FormatKnockout, RoundsAuto, Rounds2, Rounds3, Rounds4, Rounds5, Rounds6, CutNone, Cut2, Cut4, Cut8, SeedRandom, SeedTyped })
            choice.Click += (_, _) => RenderSetup();
        StartTournamentButton.Click += (_, _) =>
        {
            string? problem = _model.Store.StartTournament(EventNameBox.Text, EnteredPlayers(),
                FormatKnockout.IsChecked == true ? Tournament.Knockout : Tournament.Swiss, Picked(RoundsAuto, Rounds2, Rounds3, Rounds4, Rounds5, Rounds6),
                Picked(CutNone, Cut2, Cut4, Cut8), SeedTyped.IsChecked == true);
            SetupProblemText.Text = problem ?? "";
            SetupProblemText.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        };
        AdvanceButton.Click += (_, _) => _model.Store.AdvanceTournament();
        EndTournamentButton.Click += (_, _) =>
        {
            var t = _model.State.Tournament;
            if (t == null) return;
            string body = t.Phase == Tournament.PhaseDone
                ? "The results are cleared so a new tournament can be set up. The tables keep the names and life totals they have."
                : "The tournament stops here and its pairings and results are cleared. The tables keep the names and life totals they have. This cannot be undone.";
            if (WindowTools.Confirm(this, "End the tournament?", body, "End tournament", danger: t.Phase != Tournament.PhaseDone))
                _model.Store.EndTournament();
        };
    }

    private List<string> EnteredPlayers() =>
        PlayersBox.Text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();

    private static int Picked(params RadioButton[] choices) =>
        int.Parse((string)(choices.FirstOrDefault(c => c.IsChecked == true) ?? choices[0]).Tag, CultureInfo.InvariantCulture);

    private void RenderSetup()
    {
        if (PlayersBox == null || SetupPlanText == null) return;       // the window is still being built
        var state = _model.State;
        int players = EnteredPlayers().Count;
        bool knockout = FormatKnockout.IsChecked == true;
        bool commander = !GameState.IsDuel(state.LifeMode);      // Commander and the team games: no tournament
        PlayerCountText.Text = players == 0 ? "No players yet" : Count(players, "player", "players");
        SetupGameText.Text = commander ? $"{GameState.GameName(state.LifeMode)} is being played" : $"{GameState.GameName(state.LifeMode)}, matches are best of three";
        SwissOptions.Visibility = knockout ? Visibility.Collapsed : Visibility.Visible;
        KnockoutOptions.Visibility = knockout ? Visibility.Visible : Visibility.Collapsed;
        FormatHint.Text = knockout
            ? "Lose a match and you are out. If the bracket is not full, the first players get a bye in round one."
            : "Everybody plays every round against someone with a similar record. Then the best players go into a knockout bracket.";

        string plan;
        if (commander) plan = "Tournaments are for two-player Magic or Yu-Gi-Oh. Switch the game (top right) to start one.";
        else if (players < 2) plan = "Type at least two players on the left.";
        else if (players > Tournament.MaxPlayers) plan = $"There are {GameState.MatchCount} tables, so at most {Tournament.MaxPlayers} players.";
        else if (knockout)
        {
            int size = 2;
            while (size < players) size *= 2;
            plan = size == players
                ? $"{players} players: a full bracket, {Count(size / 2, "table", "tables")} in the first round."
                : $"{players} players in a bracket of {size}: {Count(size - players, "player gets", "players get")} a bye in the first round.";
        }
        else
        {
            int rounds = Picked(RoundsAuto, Rounds2, Rounds3, Rounds4, Rounds5, Rounds6);
            if (rounds == 0) rounds = Tournament.SuggestedRounds(players);
            int cut = Math.Min(Picked(CutNone, Cut2, Cut4, Cut8), players);
            plan = $"{players} players: {Count(rounds, "Swiss round", "Swiss rounds")} at {Count(players / 2, "table", "tables")}"
                + (players % 2 == 1 ? ", with one player on a bye each round" : "")
                + (cut >= 2 ? $", then the top {cut} in a bracket." : ". The leader after the last round wins.");
        }
        SetupPlanText.Text = plan + (commander || players < 2 || players > Tournament.MaxPlayers ? ""
            : " Starting puts round one on the scoreboard tables with fresh life totals and hides the tables not in use.");
        StartTournamentButton.IsEnabled = !commander && players >= 2 && players <= Tournament.MaxPlayers;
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
        using var buffer = new System.IO.MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(buffer)) t.Write(w);
        string now = Convert.ToBase64String(buffer.ToArray());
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
            PairingRows.Children.Add(new TextBlock { Text = "Champion", Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 18, 0, 4) });
            PairingRows.Children.Add(new TextBlock { Text = t.NameOf(t.Champion), FontSize = 44, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("Accent"), TextWrapping = TextWrapping.Wrap });
        }
        else
        {
            int open = round.Pairings.Count(p => !p.Done);
            TournamentNote.Text = open == 0
                ? "Every result is in. A result can still be changed until the next step is started."
                : $"Pick the games won at each table. {Count(open, "result", "results")} still to come.";
            for (int i = 0; i < round.Pairings.Count; i++) PairingRows.Children.Add(PairingRow(t, round.Pairings[i], i));
        }

        bool bracket = t.Bracket.Count > 0;
        StandingsTitle.Text = bracket ? "Bracket" : "Standings";
        StandingsHint.Text = bracket ? "Games won in each match" : "Record, points and opponents' win % (the tiebreaker)";
        StandingRows.Children.Clear();
        if (bracket)
        {
            foreach (var r in t.Bracket)
            {
                StandingRows.Children.Add(new TextBlock { Text = Tournament.BracketRoundName(r.Pairings.Count, plural: r.Pairings.Count > 1).ToUpperInvariant(), Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 8, 0, 4) });
                foreach (var p in r.Pairings.Where(p => p.P1 != 0))
                    StandingRows.Children.Add(new TextBlock
                    {
                        Text = p.IsBye ? $"{t.NameOf(p.P1)}  –  bye" : p.Done ? $"{t.NameOf(p.P1)}  {p.Wins1}–{p.Wins2}  {t.NameOf(p.P2)}" : $"{t.NameOf(p.P1)}  v  {t.NameOf(p.P2)}",
                        FontSize = 15, Margin = new Thickness(0, 3, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis,
                    });
            }
            if (t.Format == Tournament.Swiss)
                StandingRows.Children.Add(new TextBlock { Text = "AFTER THE SWISS ROUNDS", Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 16, 0, 4) });
        }
        if (t.Format == Tournament.Swiss)
            foreach (var s in t.Standings()) StandingRows.Children.Add(StandingRow(t, s));
    }

    private FrameworkElement PairingRow(Tournament t, Pairing p, int index)
    {
        var accent = (Brush)FindResource("Accent");
        var grid = new Grid { MinHeight = 56 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        TextBlock Name(int id, int column, bool won) => Place(new TextBlock
        {
            Text = t.NameOf(id), FontSize = 16, FontWeight = won ? FontWeights.Bold : FontWeights.SemiBold, Foreground = won ? accent : _textMain,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = column == 1 ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(12, 0, 12, 0),
        }, column);
        T Place<T>(T element, int column) where T : UIElement { Grid.SetColumn(element, column); grid.Children.Add(element); return element; }

        Place(new TextBlock { Text = p.IsBye ? "Bye" : $"Table {p.Table}", Style = (Style)FindResource("Dim"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }, 0);
        if (p.IsBye)
        {
            Name(Math.Max(p.P1, p.P2), 1, won: false);
            Place(new TextBlock { Text = "sits this round out and gets the win", Style = (Style)FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) }, 2);
        }
        else
        {
            Name(p.P1, 1, p.Winner == p.P1);
            var choices = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var (label, wins1, wins2) in Results)
            {
                if (wins1 == wins2 && t.Phase == Tournament.PhaseBracket) continue;      // a bracket match needs a winner
                var choice = new RadioButton
                {
                    Content = label, GroupName = "Result" + index.ToString(CultureInfo.InvariantCulture), Style = (Style)FindResource("Segment"),
                    MinWidth = 54, MinHeight = 40, Padding = new Thickness(8, 0, 8, 0), Tag = $"{index}:{wins1}:{wins2}",
                    IsChecked = p.Done && p.Wins1 == wins1 && p.Wins2 == wins2,
                };
                choice.Click += (_, _) => _model.Store.ReportResult(index, wins1, wins2, 0);
                choices.Children.Add(choice);
            }
            Place(choices, 2);
            Name(p.P2, 3, p.Winner == p.P2);
        }
        return new Border { BorderBrush = (Brush)FindResource("PanelBorder"), BorderThickness = new Thickness(0, 0, 0, 1), Child = grid, Tag = "pairing" };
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
            lines.Children.Add(new TextBlock { Text = section.Heading, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Accent"), Margin = new Thickness(0, 0, 0, 6) });
            foreach (string point in section.Points)
                lines.Children.Add(new TextBlock { Text = "•  " + point, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20, Margin = new Thickness(0, 0, 0, 6) });
            RulesBody.Children.Add(new Border { Style = (Style)FindResource("Raised"), Margin = new Thickness(6), Padding = new Thickness(16, 12, 16, 8), Child = lines });
        }
    }
}
