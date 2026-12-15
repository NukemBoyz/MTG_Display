using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using MtgDisplay.Core;

namespace MtgDisplay.App;

// The scoreboard's tournament view: the round's pairings beside the standings, or the knockout bracket.
public partial class ScoreboardWindow
{
    private const double AreaWidth = 1840, AreaHeight = 930;

    private void DrawTournament(Tournament t)
    {
        // The life totals are part of the picture: the matches being played show them beside the names.
        var state = _model.State;
        string now = t.Signature() + "|" + state.LifeMode + "|" + string.Join(",", state.Matches.Select(m => m.Players[0].Life + "/" + m.Players[1].Life));
        if (now == _tournamentDrawn) return;
        _tournamentDrawn = now;
        TournamentView.Children.Clear();
        if (t.Bracket.Count > 0) DrawBracket(t);
        else DrawSwiss(t);
    }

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

    private const double SwissChrome = 40 + 64;                     // a panel's padding and its heading
    private const double SwissRoom = AreaHeight - SwissChrome, CutHeight = 34;

    /// <summary>The Swiss rounds: who plays whom at which table, and the standings so far.</summary>
    private void DrawSwiss(Tournament t)
    {
        var round = t.Rounds[^1];
        double rowHeight = Math.Min(92, SwissRoom / Math.Max(1, round.Pairings.Count));
        var standings = t.Standings();
        int columns = standings.Count > 16 ? 2 : 1;
        int perColumn = (standings.Count + columns - 1) / columns;
        // While the Swiss rounds are on, a line under the last place that still makes the top cut.
        int cut = t.Phase == Tournament.PhaseSwiss && t.TopCut > 0 && standings.Count > t.TopCut ? t.TopCut : 0;
        double lineHeight = Math.Min(68, (SwissRoom - (cut > 0 ? CutHeight : 0)) / Math.Max(1, perColumn));

        // Both panels are as tall as the longer list needs, so a small tournament is not two half-empty boxes.
        double rows = Math.Max(round.Pairings.Count * (rowHeight + 1), perColumn * (lineHeight + 1) + (cut > 0 ? CutHeight : 0));
        double height = Math.Min(AreaHeight, rows + SwissChrome + 22);
        Panel(0, 1070, height, t.Phase == Tournament.PhaseDone ? "FINAL ROUND" : $"ROUND {t.Rounds.Count} PAIRINGS", SwissPairings(t, round, rowHeight));
        Panel(1100, 740, height, "STANDINGS  ·  POINTS", SwissStandings(standings, columns, perColumn, cut, lineHeight));
    }

    /// <summary>A row for each pairing of the round: the table, the two names, and the score between them.</summary>
    private StackPanel SwissPairings(Tournament t, Round round, double rowHeight)
    {
        double size = Math.Clamp(rowHeight * 0.5, 14, 44);
        // With matches under way the middle of a row holds both life totals, so it is wider (four digits in Yu-Gi-Oh).
        bool playing = round.Pairings.Any(p => LifeAt(t, p) != null);
        double middle = !playing ? size * 4.2 : size * (_model.State.LifeMode == GameState.YuGiOh ? 7.8 : 6.2);
        if (playing && round.Pairings.Any(p => !p.Done && p.Started)) middle += size * 1.3;      // room for "1 – 1" between the life totals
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
            PutSwissScore(row, t, p, rowHeight, size);
            Put(row, Words(p.IsBye ? "sits out this round" : t.NameOf(p.P2), p.IsBye ? size * 0.8 : size, p.IsBye ? _muted : p.Winner == p.P2 ? _accent : _text, bold: p.Winner == p.P2 && !p.IsBye), 3);
            pairings.Children.Add(new Border { BorderBrush = _line, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
        }
        return pairings;
    }

    /// <summary>
    /// The middle of a pairing's row: the games won, or "v" before the first game. While the match is being played,
    /// each player's life total beside their name, with that between them.
    /// </summary>
    private void PutSwissScore(Grid row, Tournament t, Pairing p, double rowHeight, double size)
    {
        if (LifeAt(t, p) is not { } life)
        {
            Put(row, Words(p.IsBye ? "" : p.Scored ? $"{p.Wins1} – {p.Wins2}" : "v", size, p.Scored ? _title : _muted, bold: p.Scored, boardFont: true), 2, HorizontalAlignment.Center);
            return;
        }
        var lives = Row(rowHeight, -1, 1, -1);
        lives.ColumnDefinitions[1].Width = GridLength.Auto;
        var versus = Words(p.Started ? $"{p.Wins1} – {p.Wins2}" : "v", size * 0.8, p.Started ? _title : _muted, bold: p.Started, boardFont: true);
        versus.Margin = new Thickness(size * 0.45, 0, size * 0.45, 0);
        Put(lives, LifeWords(life.One, size), 0, HorizontalAlignment.Right);
        Put(lives, versus, 1);
        Put(lives, LifeWords(life.Two, size), 2);
        Put(row, lives, 2, HorizontalAlignment.Stretch);
    }

    /// <summary>The standings in one or two columns, with a line under the last place that makes the top cut.</summary>
    private UniformGrid SwissStandings(List<Standing> standings, int columns, int perColumn, int cut, double lineHeight)
    {
        double small = Math.Clamp(lineHeight * 0.5, 13, columns == 2 ? 24 : 34);
        var table = new UniformGrid { Columns = columns, VerticalAlignment = VerticalAlignment.Top };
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
                if (i == cut - 1) column.Children.Add(CutLine(cut));
            }
            table.Children.Add(column);
        }
        return table;
    }

    /// <summary>"TOP 4 ADVANCE" on a gold rule across the standings.</summary>
    private Grid CutLine(int cut)
    {
        var mark = Row(CutHeight, -1, 1, -1);
        mark.ColumnDefinitions[1].Width = GridLength.Auto;
        var words = Words($"TOP {cut} ADVANCE", 20, _accent, bold: true, boardFont: true);
        words.Margin = new Thickness(14, 0, 14, 0);
        Put(mark, new Rectangle { Height = 2, Fill = _accent, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center }, 0, HorizontalAlignment.Stretch);
        Put(mark, words, 1);
        Put(mark, new Rectangle { Height = 2, Fill = _accent, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center }, 2, HorizontalAlignment.Stretch);
        return mark;
    }

    private static readonly Brush Plate = MatchColors.Frozen(Color.FromArgb(0x59, 0, 0, 0));

    /// <summary>The knockout bracket: every round a column, winners moving right to the final.</summary>
    private void DrawBracket(Tournament t)
    {
        // How many matches each round has, up to the final: the rounds played so far, then the ones still to come.
        var counts = Tournament.BracketCounts(t.Bracket[0].Pairings.Count);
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
            // Being played: a life total beside each name. Otherwise the result, or who is to play whom.
            string text = playing is not { } now ? t.Line(p)
                : $"{t.NameOf(p.P1)}  ♥{now.One}  {(p.Started ? $"{p.Wins1}–{p.Wins2}" : "v")}  ♥{now.Two}  {t.NameOf(p.P2)}";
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
                if (p.Started)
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
}
