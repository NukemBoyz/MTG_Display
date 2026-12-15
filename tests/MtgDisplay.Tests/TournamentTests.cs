using System.Net;
using System.Text;
using System.Text.Json;
using MtgDisplay.Core;

namespace MtgDisplay.Tests;

public class CommanderTests
{
    private readonly StateStore _store = new(null);

    [Fact]
    public void Magic_and_YuGiOh_keep_the_shape_phones_and_obs_already_read()
    {
        var root = JsonDocument.Parse(_store.Snapshot().ToJson()).RootElement;
        Assert.Equal(new[] { "lifeMode", "matches", "updated_at" }, root.EnumerateObject().Select(p => p.Name));
        var match = root.GetProperty("matches")[0];
        Assert.Equal(new[] { "title", "hidden", "players" }, match.EnumerateObject().Select(p => p.Name));
        Assert.Equal(2, match.GetProperty("players").GetArrayLength());
        Assert.Equal(new[] { "name", "life" }, match.GetProperty("players")[0].EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void Commander_seats_up_to_four_at_forty_life()
    {
        var state = _store.SetLifeMode(GameState.Commander);
        Assert.Equal(40, GameState.StartingLife(GameState.Commander));
        Assert.All(state.Matches[0].Players, p => Assert.Equal(40, p.Life));
        Assert.Equal(4, state.SeatsAt(0));
        _store.SetSeats(0, 3);
        _store.SetSeats(1, 9);
        _store.SetName(0, 3, "Carmen");
        var root = JsonDocument.Parse(_store.Snapshot().ToJson()).RootElement;
        var players = root.GetProperty("matches")[0].GetProperty("players");
        Assert.Equal(3, players.GetArrayLength());
        Assert.Equal("Carmen", players[2].GetProperty("name").GetString());
        Assert.Equal(3, players[2].GetProperty("commanderDamage").GetArrayLength());
        Assert.Equal(4, root.GetProperty("matches")[1].GetProperty("players").GetArrayLength());
        Assert.Equal(new[] { 0, 1, 2 }, Paging.PageIndexes(_store.Snapshot(), 0));     // three tables to a page
        Assert.Equal(7, Paging.PageCount(_store.Snapshot()));
    }

    [Fact]
    public void Commander_damage_comes_off_life_and_21_from_one_commander_is_out()
    {
        _store.SetLifeMode(GameState.Commander);
        _store.AdjustCommanderDamage(0, player: 1, from: 2, delta: 7);
        _store.AdjustCommanderDamage(0, player: 1, from: 3, delta: 13);
        var state = _store.Snapshot();
        var ava = state.Matches[0].Players[0];
        Assert.Equal((20, 7, 13), (ava.Life, ava.CommanderDamage[1], ava.CommanderDamage[2]));
        Assert.False(state.IsOut(ava));                              // 20 in total, but from two commanders

        state = _store.AdjustCommanderDamage(0, 1, 3, 8);
        Assert.Equal((12, 21), (state.Matches[0].Players[0].Life, state.Matches[0].Players[0].CommanderDamage[2]));
        Assert.True(state.IsOut(state.Matches[0].Players[0]));

        state = _store.AdjustCommanderDamage(0, 1, 3, -30);          // taken back: never below zero, and the life returns
        Assert.Equal((33, 0), (state.Matches[0].Players[0].Life, state.Matches[0].Players[0].CommanderDamage[2]));
        state = _store.AdjustCommanderDamage(0, 1, 1, 5);            // your own commander does not count
        Assert.Equal(33, state.Matches[0].Players[0].Life);

        state = _store.Adjust(0, 4, -40);
        Assert.True(state.IsOut(state.Matches[0].Players[3]));
        state = _store.ResetLife(0);
        Assert.All(state.Matches[0].Players, p => Assert.Equal((40, 0), (p.Life, p.CommanderDamage.Sum())));
    }

    [Fact]
    public void The_save_file_keeps_all_four_seats_and_the_tournament()
    {
        string folder = Path.Combine(Path.GetTempPath(), "mtgdisplay-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StateStore(folder, new Random(3));
            store.SetName(2, 4, "Dev");
            Assert.Null(store.StartTournament("Friday", new[] { "Ava", "Ben", "Carmen", "Dev", "Elena" }, Tournament.Swiss, 0, 2, false));
            store.ReportResult(0, 2, 1, 0);

            var again = new StateStore(folder).Snapshot();
            Assert.Equal("Dev", again.Matches[2].Players[3].Name);
            var t = again.Tournament!;
            Assert.Equal(("Friday", 3, 2, 5, 1), (t.Name, t.SwissRounds, t.TopCut, t.Players.Count, t.Rounds.Count));
            Assert.Equal((2, 1, true), (t.Rounds[0].Pairings[0].Wins1, t.Rounds[0].Pairings[0].Wins2, t.Rounds[0].Pairings[0].Done));
            Assert.Contains(t.Rounds[0].Pairings, p => p.IsBye && p.Done);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void A_save_file_from_before_commander_still_loads()
    {
        var state = GameState.FromJson("""{"lifeMode":"yugioh","matches":[{"title":"A","hidden":false,"players":[{"name":"x","life":7000},{"name":"y","life":100}]}]}""");
        Assert.Equal((7000, 100, 8000, "Player 3"), (state.Matches[0].Players[0].Life, state.Matches[0].Players[1].Life, state.Matches[0].Players[2].Life, state.Matches[0].Players[2].Name));
        Assert.Null(state.Tournament);
    }

    [Fact]
    public void The_rules_sheets_are_carried_in_the_program()
    {
        Assert.Equal(new[] { "mtg", "commander", "giant", "kings", "yugioh" }, Rules.Sheets.Select(s => s.Id));
        Assert.All(Rules.Sheets, s =>
        {
            Assert.NotEmpty(s.Title);
            Assert.InRange(s.Sections.Count, 4, 6);
            Assert.All(s.Sections, sec => Assert.InRange(sec.Points.Count, 2, 5));
        });
        Assert.Equal("commander", Rules.SheetFor(GameState.Commander));
        Assert.Matches(@"^\d+\.\d+\.\d+$", AppInfo.Version);
    }
}

public class TournamentTests
{
    private static readonly string[] Eight = { "Ava", "Ben", "Carmen", "Dev", "Elena", "Felix", "Gus", "Hana" };
    private readonly StateStore _store = new(null, new Random(7));

    private Tournament T => _store.Snapshot().Tournament!;

    /// <summary>Reports every open result of the round: the player listed first wins 2-0.</summary>
    private void FirstPlayersWin()
    {
        var round = T.CurrentRound!;
        for (int i = 0; i < round.Pairings.Count; i++)
            if (!round.Pairings[i].Done) _store.ReportResult(i, 2, 0, 0);
    }

    [Fact]
    public void Round_one_seats_every_pairing_at_a_table_and_hides_the_rest()
    {
        _store.Adjust(0, 1, -9);
        Assert.Null(_store.StartTournament("Friday Night", Eight, Tournament.Swiss, 0, 4, false));
        var state = _store.Snapshot();
        var t = state.Tournament!;
        Assert.Equal((3, "Round 1 of 3", "swiss"), (t.SwissRounds, t.StageName, t.Phase));
        var round = t.CurrentRound!;
        Assert.Equal(new[] { 1, 2, 3, 4 }, round.Pairings.Select(p => p.Table));
        Assert.Equal(Eight.Order(), round.Pairings.SelectMany(p => new[] { t.NameOf(p.P1), t.NameOf(p.P2) }).Order());
        for (int i = 0; i < 4; i++)
        {
            var m = state.Matches[i];
            Assert.Equal((false, "Round 1", t.NameOf(round.Pairings[i].P1), t.NameOf(round.Pairings[i].P2), 20, 20),
                (m.Hidden, m.Title, m.Players[0].Name, m.Players[1].Name, m.Players[0].Life, m.Players[1].Life));
        }
        Assert.All(state.Matches.Skip(4), m => Assert.True(m.Hidden));
        Assert.Equal("Start round 2", t.NextStep);
    }

    [Fact]
    public void The_next_round_waits_for_every_result_and_never_repeats_a_pairing()
    {
        _store.StartTournament(null, Eight, Tournament.Swiss, 3, 0, false);
        _store.ReportResult(0, 2, 1, 0);
        _store.AdvanceTournament();
        Assert.Single(T.Rounds);                                    // three results are still missing

        FirstPlayersWin();
        _store.AdvanceTournament();
        FirstPlayersWin();
        _store.AdvanceTournament();
        var t = T;
        Assert.Equal(3, t.Rounds.Count);
        var met = t.Rounds.SelectMany(r => r.Pairings).Select(p => (Math.Min(p.P1, p.P2), Math.Max(p.P1, p.P2))).ToList();
        Assert.Equal(met.Count, met.Distinct().Count());
        // Winners play winners: the two players on two wins meet in round three.
        var top = t.Rounds[2].Pairings[0];
        Assert.Equal(6, t.Standings().First(s => s.Id == top.P1).Points);
        Assert.Equal(6, t.Standings().First(s => s.Id == top.P2).Points);
        Assert.Equal("Finish the tournament", t.NextStep);
    }

    [Fact]
    public void Standings_count_points_and_break_ties_on_opponents()
    {
        _store.StartTournament(null, new[] { "Ava", "Ben", "Carmen", "Dev" }, Tournament.Swiss, 2, 0, false);
        var first = T.Rounds[0].Pairings;
        _store.ReportResult(0, 2, 0, 0);
        _store.ReportResult(1, 1, 1, 1);                            // a drawn match
        var standings = T.Standings();
        Assert.Equal(new[] { 3, 1, 1, 0 }, standings.Select(s => s.Points));
        Assert.Equal((first[0].P1, "1-0", 1), (standings[0].Id, standings[0].Record, standings[0].Rank));
        Assert.Equal("0-0-1", standings[1].Record);
        Assert.Equal((first[0].P2, "0-1"), (standings[3].Id, standings[3].Record));
        Assert.All(standings, s => Assert.InRange(s.OpponentWin, 0.33, 1.0));
        Assert.Equal(1.0, standings[3].OpponentWin);               // lost to the leader
        Assert.Equal(0.33, standings[0].OpponentWin);              // beat the player on no points: the floor applies

        _store.AdvanceTournament();
        FirstPlayersWin();
        _store.AdvanceTournament();
        var t = T;
        Assert.Equal((Tournament.PhaseDone, "Finished", null), (t.Phase, t.StageName, t.NextStep));
        Assert.Equal(t.Standings()[0].Id, t.Champion);
    }

    [Fact]
    public void An_odd_player_gets_a_bye_once_and_it_counts_as_a_win()
    {
        _store.StartTournament(null, Eight.Take(5), Tournament.Swiss, 3, 0, false);
        var byes = new List<int>();
        for (int round = 0; round < 3; round++)
        {
            var bye = T.CurrentRound!.Pairings.Single(p => p.IsBye);
            Assert.Equal((0, true), (bye.Table, bye.Done));
            byes.Add(bye.P1);
            Assert.False(_store.Snapshot().Tournament!.Report(T.CurrentRound!.Pairings.IndexOf(bye), 0, 2, 0));
            FirstPlayersWin();
            if (round < 2) _store.AdvanceTournament();
        }
        Assert.Equal(3, byes.Distinct().Count());
        Assert.All(byes, id => Assert.True(T.Standings().First(s => s.Id == id).Wins >= 1));
        Assert.Equal(2, _store.Snapshot().Matches.Count(m => !m.Hidden));
    }

    [Fact]
    public void The_top_cut_is_seeded_from_the_standings_and_ends_with_a_champion()
    {
        _store.StartTournament(null, Eight, Tournament.Swiss, 3, 4, false);
        for (int round = 0; round < 3; round++)
        {
            Assert.Equal(round < 2 ? $"Start round {round + 2}" : "Start the top 4", T.NextStep);
            FirstPlayersWin();
            _store.AdvanceTournament();
        }
        var state = _store.Snapshot();
        var t = state.Tournament!;
        var ranked = t.Standings().Select(s => s.Id).ToList();
        Assert.Equal((Tournament.PhaseBracket, "Semifinals", "Start the final"), (t.Phase, t.StageName, t.NextStep));
        var semis = t.Bracket[0].Pairings;
        Assert.Equal(new[] { (ranked[0], ranked[3]), (ranked[1], ranked[2]) }, semis.Select(p => (p.P1, p.P2)));
        Assert.Equal(("Semifinal", t.NameOf(ranked[0]), t.NameOf(ranked[3])), (state.Matches[0].Title, state.Matches[0].Players[0].Name, state.Matches[0].Players[1].Name));
        Assert.Equal(2, state.Matches.Count(m => !m.Hidden));

        _store.ReportResult(0, 1, 1, 1);                            // a bracket match needs a winner
        Assert.False(T.Bracket[0].Pairings[0].Done);
        _store.ReportResult(0, 2, 1, 0);
        _store.ReportResult(1, 0, 2, 0);
        _store.AdvanceTournament();
        state = _store.Snapshot();
        var final = state.Tournament!.Bracket[1].Pairings.Single();
        Assert.Equal((ranked[0], ranked[2], "Final", "Finish the tournament"), (final.P1, final.P2, state.Matches[0].Title, state.Tournament.NextStep));
        Assert.Equal(1, state.Matches.Count(m => !m.Hidden));

        _store.ReportResult(0, 0, 2, 0);
        _store.AdvanceTournament();
        Assert.Equal((Tournament.PhaseDone, ranked[2]), (T.Phase, T.Champion));
        _store.EndTournament();
        Assert.Null(_store.Snapshot().Tournament);
    }

    [Fact]
    public void A_knockout_plays_everyone_in_the_first_round_and_only_an_odd_winner_waits()
    {
        // Six players as listed: three matches at once, nobody sits the first round out.
        _store.StartTournament("Knockout", Eight.Take(6), Tournament.Knockout, 0, 8, keepOrder: true);
        var t = T;
        Assert.Equal((Tournament.PhaseBracket, "Round of 6", 0), (t.Phase, t.StageName, t.TopCut));
        Assert.Equal(new[] { (1, 2, false), (3, 4, false), (5, 6, false) }, t.Bracket[0].Pairings.Select(p => (p.P1, p.P2, p.Done)));
        Assert.Equal(new[] { 1, 2, 3 }, t.Bracket[0].Pairings.Select(p => p.Table));
        Assert.Equal(3, Paging.Visible(_store.Snapshot()).Count);
        Assert.Equal("Start the semifinals", t.NextStep);

        FirstPlayersWin();
        _store.AdvanceTournament();
        // Three winners: two play, the last one goes through to the final.
        Assert.Equal(new[] { (1, 3, false, 1), (5, 0, true, 0) }, T.Bracket[1].Pairings.Select(p => (p.P1, p.P2, p.Done, p.Table)));
        Assert.Equal(("Semifinals", "Start the final", "Semifinal"), (T.StageName, T.NextStep, _store.Snapshot().Matches[0].Title));
        _store.ReportResult(0, 1, 2, 0);
        _store.AdvanceTournament();
        Assert.Equal(new[] { (3, 5) }, T.Bracket[2].Pairings.Select(p => (p.P1, p.P2)));
        _store.ReportResult(0, 0, 2, 0);
        _store.AdvanceTournament();
        Assert.Equal((Tournament.PhaseDone, 5), (T.Phase, T.Champion));
    }

    [Fact]
    public void A_match_is_scored_game_by_game_and_two_wins_end_it()
    {
        _store.StartTournament(null, Eight.Take(4), Tournament.Swiss, 2, 2, keepOrder: true);
        Pairing P(int index) => T.CurrentRound!.Pairings[index];
        _store.AddGame(0, 1);
        Assert.Equal((1, 0, false, 0), (P(0).Wins1, P(0).Wins2, P(0).Done, P(0).Winner));
        Assert.All(T.Standings(), s => Assert.Equal(0, s.Points));       // a match under way is not in the standings yet
        _store.AddGame(0, 2);
        Assert.Equal((1, 1, false), (P(0).Wins1, P(0).Wins2, P(0).Done));
        _store.AddGame(0, 2);
        Assert.Equal((1, 2, true, P(0).P2), (P(0).Wins1, P(0).Wins2, P(0).Done, P(0).Winner));
        _store.AddGame(0, 2); _store.AddGame(0, 1); _store.AddGame(0, 3);
        Assert.Equal((1, 2), (P(0).Wins1, P(0).Wins2));                 // over: no more games, and there is no player 3

        // Out of time in a Swiss round: 1 – 1 ends as a draw, a point each.
        _store.AddGame(1, 1); _store.AddGame(1, 2);
        Assert.False(T.CurrentRoundComplete);
        _store.EndMatch(1);
        Assert.Equal((true, 0, true), (P(1).Done, P(1).Winner, T.CurrentRoundComplete));
        Assert.Equal(new[] { 3, 1, 1, 0 }, T.Standings().Select(s => s.Points));
        _store.ClearResult(1);
        Assert.Equal((0, 0, false), (P(1).Wins1, P(1).Wins2, P(1).Done));
        _store.AddGame(1, 1); _store.AddGame(1, 1);

        // The final needs a winner: it cannot end level, but it can end 1 – 0.
        _store.AdvanceTournament(); FirstPlayersWin(); _store.AdvanceTournament();
        Assert.Equal(Tournament.PhaseBracket, T.Phase);
        _store.EndMatch(0);
        Assert.False(P(0).Done);
        _store.AddGame(0, 2);
        _store.EndMatch(0);
        Assert.Equal((true, P(0).P2), (P(0).Done, P(0).Winner));
    }

    [Fact]
    public void A_pairing_says_how_far_along_it_is_and_reads_as_one_line()
    {
        // Five players: two matches and one player waiting.
        _store.StartTournament(null, new[] { "Ava", "Ben", "Carmen", "Dev", "Elena" }, Tournament.Knockout, 0, 0, keepOrder: true);
        var round = T.CurrentRound!.Pairings;
        Assert.Equal(new[] { "Ava  v  Ben", "Carmen  v  Dev", "Elena  –  bye" }, round.Select(T.Line));
        Assert.Equal((false, false), (round[0].Started, round[0].Scored));
        string before = T.Signature();

        _store.AddGame(0, 2);                                   // under way: a score, not a result
        Assert.Equal("Ava  0–1  Ben", T.Line(T.CurrentRound!.Pairings[0]));
        Assert.Equal((true, true, false), (T.CurrentRound.Pairings[0].Started, T.CurrentRound.Pairings[0].Scored, T.CurrentRound.Pairings[0].Done));
        Assert.NotEqual(before, T.Signature());                 // what a screen shows has changed

        _store.ClearResult(0);
        Assert.Equal(before, T.Signature());
        Assert.False(T.CurrentRound!.Pairings[0].Scored);

        // The bye cannot be scored, ended or reset, and nor can a match that is not there.
        foreach (int pairing in new[] { 2, 3, -1 })
        {
            _store.AddGame(pairing, 1);
            _store.EndMatch(pairing);
            _store.ClearResult(pairing);
        }
        Assert.Equal(before, T.Signature());
    }

    [Fact]
    public void The_bracket_is_as_many_rounds_as_halving_takes()
    {
        Assert.Equal(new[] { 1 }, Tournament.BracketCounts(1));
        Assert.Equal(new[] { 4, 2, 1 }, Tournament.BracketCounts(4));
        Assert.Equal(new[] { 5, 3, 2, 1 }, Tournament.BracketCounts(5));
        Assert.Equal(new[] { 20, 10, 5, 3, 2, 1 }, Tournament.BracketCounts(20));
    }

    [Fact]
    public void An_odd_number_of_matches_takes_turns_at_who_waits()
    {
        Assert.Empty(Tournament.Feeders(1, 0));
        Assert.Equal(new[] { (0, 1), (2, 3) }, Tournament.Feeders(4, 0));
        Assert.Equal(new[] { (0, 1), (2, 3), (4, -1) }, Tournament.Feeders(5, 0));      // after round one the last winner waits
        Assert.Equal(new[] { (0, -1), (1, 2) }, Tournament.Feeders(3, 1));              // then the first: the one who waited plays
        Assert.Equal(new[] { (0, 1), (2, -1) }, Tournament.Feeders(3, 2));

        // Ten players: 5 matches, then 2 and one waiting, then 1 and one waiting, then the final.
        _store.StartTournament(null, Enumerable.Range(1, 10).Select(i => "P" + i), Tournament.Knockout, 0, 0, keepOrder: true);
        var sizes = new List<string>();
        while (T.Phase == Tournament.PhaseBracket)
        {
            sizes.Add($"{T.StageName}: {T.CurrentRound!.Pairings.Count(p => !p.IsBye)} + {T.CurrentRound.Pairings.Count(p => p.IsBye)}");
            FirstPlayersWin();
            _store.AdvanceTournament();
        }
        Assert.Equal(new[] { "Round of 10: 5 + 0", "Round of 5: 2 + 1", "Semifinals: 1 + 1", "Final: 1 + 0" }, sizes);
        Assert.Equal(1, T.Champion);
        // Nobody was waved through twice: player 9 waited in round two and played in the semifinal.
        Assert.Equal(new[] { (1, 0), (5, 9) }, T.Bracket[2].Pairings.Select(p => (p.P1, p.P2)));
    }

    [Fact]
    public void A_tournament_takes_the_players_at_the_tables_that_are_shown_and_puts_them_back_at_the_end()
    {
        string[] names = { "Ivan", "Jade", "Kofi", "Lena", "Ava", "Ben" };
        for (int i = 0; i < 6; i++) _store.SetName(i / 2, i % 2 + 1, names[i]);
        _store.SetTitle(1, "Feature");
        _store.SetHidden(Enumerable.Range(3, 17), true);                // tables 1 to 3 are shown: six players
        _store.SetHidden(1, true);                                      // and table 2 is left out: four
        Assert.Equal(new[] { ("Ivan", 1), ("Jade", 1), ("Ava", 3), ("Ben", 3) }, _store.Snapshot().TournamentSeats());

        Assert.Null(_store.StartTournament("Friday", Tournament.Knockout, 0, 0, random: false));
        var t = T;
        Assert.Equal((4, "1,3"), (t.Players.Count, string.Join(",", t.Tables)));
        // Round one is the tables as they sit, at their own tables, both at once.
        Assert.Equal(new[] { ("Ivan", "Jade", 1), ("Ava", "Ben", 3) }, t.Bracket[0].Pairings.Select(p => (t.NameOf(p.P1), t.NameOf(p.P2), p.Table)));
        var state = _store.Snapshot();
        Assert.Equal(new[] { 0, 2 }, Paging.Visible(state));
        Assert.Equal(("Semifinal", "Ava", "Ben"), (state.Matches[2].Title, state.Matches[2].Players[0].Name, state.Matches[2].Players[1].Name));

        _store.ReportResult(0, 2, 0, 0);
        _store.ReportResult(1, 0, 2, 0);
        _store.AdvanceTournament();
        state = _store.Snapshot();
        Assert.Equal(new[] { 0 }, Paging.Visible(state));               // the final is at the tournament's first table
        Assert.Equal(("Final", "Ivan", "Ben"), (state.Matches[0].Title, state.Matches[0].Players[0].Name, state.Matches[0].Players[1].Name));
        _store.Adjust(0, 1, -7);

        // The save file remembers where everybody sat; phones and OBS are not sent it.
        Assert.Equal(20, JsonDocument.Parse(_store.Snapshot().ToJson(forSave: true)).RootElement.GetProperty("tournament").GetProperty("before").GetArrayLength());
        Assert.False(JsonDocument.Parse(_store.Snapshot().ToJson()).RootElement.GetProperty("tournament").TryGetProperty("before", out _));
        var again = GameState.FromJson(_store.Snapshot().ToJson(forSave: true));
        Assert.Equal((20, "Feature", "1,3"), (again.Tournament!.Before.Count, again.Tournament.Before[1].Title, string.Join(",", again.Tournament.Tables)));

        state = _store.EndTournament();
        Assert.Null(state.Tournament);
        Assert.Equal(new[] { 0, 2 }, Paging.Visible(state));            // the same tables as before, table 2 still left out
        Assert.Equal(("#1", "Ivan", "Jade", 20), (state.Matches[0].Title, state.Matches[0].Players[0].Name, state.Matches[0].Players[1].Name, state.Matches[0].Players[0].Life));
        Assert.Equal(("Feature", "Kofi", "Lena", true), (state.Matches[1].Title, state.Matches[1].Players[0].Name, state.Matches[1].Players[1].Name, state.Matches[1].Hidden));
        Assert.Equal(("#3", "Ava", "Ben"), (state.Matches[2].Title, state.Matches[2].Players[0].Name, state.Matches[2].Players[1].Name));
    }

    [Fact]
    public void Seats_nobody_named_get_a_number_of_their_own_and_a_draw_mixes_the_same_tables()
    {
        _store.SetHidden(Enumerable.Range(4, 16), true);                // four tables, nobody named
        _store.SetName(0, 2, "Jade");
        Assert.Equal(new[] { "Player 1", "Jade", "Player 3", "Player 4", "Player 5", "Player 6", "Player 7", "Player 8" },
            _store.Snapshot().TournamentSeats().Select(s => s.Name));

        Assert.Null(_store.StartTournament(null, Tournament.Swiss, 0, 4, random: true));
        var t = T;
        Assert.Equal((8, 3, 4), (t.Players.Count, t.SwissRounds, t.Rounds[0].Pairings.Count));
        Assert.Equal(new[] { 1, 2, 3, 4 }, t.Rounds[0].Pairings.Select(p => p.Table));
        Assert.Equal(Enumerable.Range(1, 8), t.Rounds[0].Pairings.SelectMany(p => new[] { p.P1, p.P2 }).OrderBy(id => id));
        _store.EndTournament();

        _store.SetHidden(Enumerable.Range(0, 20), true);
        Assert.Contains("Show at least one table", _store.StartTournament(null, Tournament.Swiss, 0, 0, random: false));
    }

    [Fact]
    public void Commander_can_be_a_one_against_one_tournament()
    {
        _store.SetLifeMode(GameState.Commander);
        _store.SetSeatsEverywhere(2);
        Assert.Equal(2, _store.Snapshot().SeatsAt(7));
        _store.SetSeats(1, 4);                                          // one pod of four among the duels
        _store.SetHidden(Enumerable.Range(2, 18), true);
        Assert.Equal(6, _store.Snapshot().TournamentSeats().Count);

        Assert.Null(_store.StartTournament("Duel Commander", Tournament.Knockout, 0, 0, random: false));
        var state = _store.Snapshot();
        Assert.Equal(3, T.Bracket[0].Pairings.Count);                   // the pod of four became two matches
        Assert.Equal(new[] { 1, 2, 3 }, T.Bracket[0].Pairings.Select(p => p.Table));
        Assert.Equal((2, 2, 40), (state.SeatsAt(1), state.SeatsAt(2), state.Matches[2].Players[1].Life));
        Assert.Equal(2, _store.SetSeats(0, 4).SeatsAt(0));              // tournament tables stay one against one
        Assert.Equal(GameState.Commander, _store.SetLifeMode(GameState.Kings).LifeMode);

        state = _store.EndTournament();
        Assert.Equal((2, 4, "0,1"), (state.SeatsAt(0), state.SeatsAt(1), string.Join(",", Paging.Visible(state))));
    }

    [Fact]
    public void The_scoreboard_can_leave_the_qr_codes_out_and_the_save_file_remembers()
    {
        Assert.False(_store.Snapshot().HideCodes);
        var state = _store.SetHideCodes(true);
        Assert.True(state.HideCodes);
        Assert.True(GameState.FromJson(state.ToJson(forSave: true)).HideCodes);
        Assert.False(JsonDocument.Parse(state.ToJson()).RootElement.TryGetProperty("hideCodes", out _));   // phones and OBS: the shape they know
        Assert.False(_store.SetHideCodes(false).HideCodes);
    }

    [Fact]
    public void A_dropped_player_is_not_paired_again()
    {
        _store.StartTournament(null, Eight.Take(4), Tournament.Swiss, 2, 0, false);
        FirstPlayersWin();
        int gone = T.Rounds[0].Pairings[0].P2;
        _store.DropPlayer(gone, true);
        _store.AdvanceTournament();
        var round = T.Rounds[1];
        Assert.DoesNotContain(round.Pairings, p => p.P1 == gone || p.P2 == gone);
        Assert.Single(round.Pairings, p => p.IsBye);
        Assert.True(T.Standings().Single(s => s.Id == gone).Dropped);
    }

    [Fact]
    public void Tournaments_and_team_games_do_not_mix_and_bad_entries_are_refused()
    {
        Assert.Contains("at least two", _store.StartTournament(null, new[] { "Ava", "  " }, Tournament.Swiss, 0, 0, false));
        Assert.Contains("at most 40", _store.StartTournament(null, Enumerable.Range(1, 41).Select(i => "P" + i), Tournament.Swiss, 0, 0, false));
        _store.SetLifeMode(GameState.Kings);                             // the team games have no tournament
        Assert.Contains("Switch the game", _store.StartTournament(null, Eight, Tournament.Swiss, 0, 0, false));
        Assert.Contains("Switch the game", _store.StartTournament(null, Tournament.Swiss, 0, 0, random: false));
        Assert.Null(_store.Snapshot().Tournament);

        _store.SetLifeMode(GameState.YuGiOh);
        Assert.Null(_store.StartTournament(null, Enumerable.Range(1, 40).Select(i => "P" + i), Tournament.Swiss, 0, 8, false));
        Assert.Equal((20, 6), (T.CurrentRound!.Pairings.Count, T.SwissRounds));
        Assert.Equal(8000, _store.Snapshot().Matches[19].Players[1].Life);
        Assert.Equal(GameState.YuGiOh, _store.SetLifeMode(GameState.Commander).LifeMode);     // not while the tournament runs
        _store.ResetEverything();
        Assert.Null(_store.Snapshot().Tournament);
    }
}

public class BoardRouteTests : IDisposable
{
    private readonly StateStore _store = new(null, new Random(5));
    private readonly DisplayState _display = new();
    private readonly WebServer _server;
    private readonly HttpClient _http;

    public BoardRouteTests()
    {
        _server = new WebServer(_store, 0, () => "192.168.1.50", IPAddress.Loopback, _display);
        _server.Start();
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_server.Port}") };
    }

    public void Dispose() { _http.Dispose(); _server.Dispose(); }

    private async Task<JsonElement> Get(string path) => JsonDocument.Parse(await _http.GetStringAsync(path)).RootElement;

    private async Task<JsonElement> Post(string path, string json)
    {
        using var response = await _http.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    [Fact]
    public async Task The_web_scoreboard_reads_what_the_apps_scoreboard_is_showing()
    {
        var board = await Get("/api/board");
        Assert.Equal(AppInfo.Version, board.GetProperty("version").GetString());
        Assert.Equal(("life", 0, 4), (board.GetProperty("display").GetProperty("view").GetString(),
            board.GetProperty("display").GetProperty("page").GetInt32(), board.GetProperty("display").GetProperty("pageCount").GetInt32()));
        Assert.Equal(0, board.GetProperty("standings").GetArrayLength());

        _display.Current = new DisplaySnapshot(DisplaySnapshot.Tournament, "yugioh", 9, 0);
        board = await Get("/api/board");
        Assert.Equal("life", board.GetProperty("display").GetProperty("view").GetString());     // no tournament to show
        Assert.Equal(3, board.GetProperty("display").GetProperty("page").GetInt32());            // kept inside the pages there are

        _store.StartTournament("Locals", new[] { "Ava", "Ben", "Carmen", "Dev" }, Tournament.Swiss, 0, 2, false);
        _store.ReportResult(0, 2, 0, 0);
        board = await Get("/api/board");
        Assert.Equal(("tournament", "yugioh"), (board.GetProperty("display").GetProperty("view").GetString(), board.GetProperty("display").GetProperty("rules").GetString()));
        Assert.Equal(new[] { 0, 1 }, board.GetProperty("display").GetProperty("pageMatches").EnumerateArray().Select(e => e.GetInt32()));
        Assert.Equal("Round 1 of 2", board.GetProperty("state").GetProperty("tournament").GetProperty("stage").GetString());
        var leader = board.GetProperty("standings")[0];
        Assert.Equal((1, 3, "1-0"), (leader.GetProperty("rank").GetInt32(), leader.GetProperty("points").GetInt32(), leader.GetProperty("record").GetString()));
        using var response = await _http.GetAsync("/api/board");
        Assert.Equal("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Phones_at_a_commander_table_track_commander_damage_and_their_own_name()
    {
        _store.SetLifeMode(GameState.Commander);
        var root = await Post("/api/match/2/commander-damage", """{"player": 3, "from": 1, "delta": 6}""");
        var carmen = root.GetProperty("matches")[1].GetProperty("players")[2];
        Assert.Equal((34, 6, false), (carmen.GetProperty("life").GetInt32(), carmen.GetProperty("commanderDamage")[0].GetInt32(), carmen.GetProperty("out").GetBoolean()));
        root = await Post("/api/match/2/names", """{"player": 3, "name": "Carmen"}""");
        Assert.Equal(("Player 1", "Carmen"), (root.GetProperty("matches")[1].GetProperty("players")[0].GetProperty("name").GetString(),
            root.GetProperty("matches")[1].GetProperty("players")[2].GetProperty("name").GetString()));
        root = await Post("/api/match/2/adjust", """{"player": 4, "delta": -1}""");
        Assert.Equal(39, root.GetProperty("matches")[1].GetProperty("players")[3].GetProperty("life").GetInt32());
        using var bad = await _http.PostAsync("/api/match/2/commander-damage", new StringContent("""{"player": "x"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        using var page = await _http.GetAsync("/match/2/player/4");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var rules = await Get("/rules.json");
        Assert.Equal(5, rules.GetProperty("sheets").GetArrayLength());
    }

    [Fact]
    public async Task The_web_scoreboard_gets_its_qr_codes_from_the_app_itself()
    {
        using var response = await _http.GetAsync("/qr/match/3/player/4.svg");
        Assert.Equal((HttpStatusCode.OK, "image/svg+xml"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
        string svg = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("<svg xmlns=\"http://www.w3.org/2000/svg\"", svg);
        Assert.Contains($"fill=\"{QrSvg.ColorFor(2)}\"", svg);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/qr/match/21/player/1.svg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/qr/match/1/player/7.svg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/operator.html")).StatusCode);   // the web operator page is gone: the app is the operator
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/rules.html")).StatusCode);
    }
}

public class TeamGameTests
{
    private static JsonElement Api(StateStore store) => JsonDocument.Parse(store.Snapshot().ToJson()).RootElement;

    [Fact]
    public void Two_headed_giant_seats_two_teams_of_two_that_share_thirty_life()
    {
        var store = new StateStore(null);
        store.SetLifeMode(GameState.Giant);
        var state = store.Snapshot();
        Assert.Equal((4, 30, 3), (state.SeatsAt(0), state.Matches[0].Players[3].Life, Paging.SizeFor(state)));

        store.Adjust(0, 2, -7);                  // either head changes the team's total
        store.Adjust(0, 3, 4);
        state = store.Snapshot();
        Assert.Equal(new[] { 23, 23, 34, 34 }, state.Matches[0].Players.Take(4).Select(p => p.Life));
        store.SetLife(0, 4, 12);
        Assert.Equal((12, 12), (store.Snapshot().Matches[0].Players[2].Life, store.Snapshot().Matches[0].Players[3].Life));

        var match = Api(store).GetProperty("matches")[0];
        Assert.Equal((4, 0, 4), (match.GetProperty("seats").GetInt32(), match.GetProperty("loser").GetInt32(), match.GetProperty("players").GetArrayLength()));
        Assert.Equal(new[] { 1, 1, 2, 2 }, match.GetProperty("players").EnumerateArray().Select(p => p.GetProperty("team").GetInt32()));

        store.Adjust(0, 1, -23);
        match = Api(store).GetProperty("matches")[0];
        Assert.Equal(1, match.GetProperty("loser").GetInt32());
        Assert.True(match.GetProperty("players")[1].GetProperty("out").GetBoolean());
        Assert.False(match.GetProperty("players")[2].GetProperty("out").GetBoolean());
    }

    [Fact]
    public void Kings_seats_a_king_and_two_lords_a_side_and_the_lords_shield_their_king()
    {
        var store = new StateStore(null);
        store.SetLifeMode(GameState.Kings);
        var state = store.Snapshot();
        Assert.Equal((6, 20, 2, 10), (state.SeatsAt(0), state.Matches[0].Players[5].Life, Paging.SizeFor(state), Paging.PageCount(state)));
        Assert.Equal("Player 6", state.Matches[0].Players[5].Name);

        var players = Api(store).GetProperty("matches")[0].GetProperty("players");
        Assert.Equal(new[] { "king", "lord", "lord", "king", "lord", "lord" }, players.EnumerateArray().Select(p => p.GetProperty("role").GetString()));
        Assert.Equal(new[] { 1, 1, 1, 2, 2, 2 }, players.EnumerateArray().Select(p => p.GetProperty("team").GetInt32()));
        Assert.True(players[0].GetProperty("protected").GetBoolean());
        Assert.False(players[1].TryGetProperty("protected", out _));

        store.Adjust(0, 5, -20);                 // one lord of the second team falls: the king is still shielded
        state = store.Snapshot();
        Assert.Equal((true, true, 0), (state.IsOut(state.Matches[0].Players[4]), state.KingProtected(0, 2), state.LosingTeam(0)));
        Assert.Equal(20, state.Matches[0].Players[5].Life);      // life is each player's own
        store.Adjust(0, 6, -25);                 // the front line is gone
        state = store.Snapshot();
        Assert.Equal((false, true, 0), (state.KingProtected(0, 2), state.KingProtected(0, 1), state.LosingTeam(0)));
        store.SetLife(0, 4, 0);                  // the king falls and the team with him
        var match = Api(store).GetProperty("matches")[0];
        Assert.Equal(2, match.GetProperty("loser").GetInt32());
        Assert.False(match.GetProperty("players")[3].GetProperty("protected").GetBoolean());

        store.ResetLife(0);
        Assert.Equal((20, 0), (store.Snapshot().Matches[0].Players[4].Life, store.Snapshot().LosingTeam(0)));
    }

    [Fact]
    public void Team_games_keep_their_players_in_the_save_file_and_have_no_tournament()
    {
        string folder = Path.Combine(Path.GetTempPath(), "mtg-display-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StateStore(folder);
            store.SetLifeMode(GameState.Kings);
            store.SetName(2, 6, "Zed");
            store.Adjust(2, 6, -3);
            Assert.NotNull(store.StartTournament("Night", new[] { "Ava", "Ben" }, Tournament.Knockout, 0, 0, true));
            Assert.Null(store.Snapshot().Tournament);

            var again = new StateStore(folder).Snapshot();
            Assert.Equal((GameState.Kings, "Zed", 17), (again.LifeMode, again.Matches[2].Players[5].Name, again.Matches[2].Players[5].Life));

            store.SetLifeMode(GameState.Magic);          // back to a duel: the contract shape again, two players and nothing extra
            var match = JsonDocument.Parse(store.Snapshot().ToJson()).RootElement.GetProperty("matches")[2];
            Assert.Equal(new[] { "title", "hidden", "players" }, match.EnumerateObject().Select(p => p.Name));
            Assert.Equal(2, match.GetProperty("players").GetArrayLength());

            store.StartTournament("Night", new[] { "Ava", "Ben" }, Tournament.Knockout, 0, 0, true);
            store.SetLifeMode(GameState.Giant);
            Assert.Equal(GameState.Magic, store.Snapshot().LifeMode);      // refused while a tournament runs
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
