using System.Text.Json;
using MtgDisplay.Core;

namespace MtgDisplay.Tests;

public class StateTests
{
    [Fact]
    public void A_new_state_is_twenty_magic_matches_at_twenty_life()
    {
        var state = new GameState();
        Assert.Equal("mtg", state.LifeMode);
        Assert.Equal(20, state.Matches.Length);
        Assert.Equal("#7", state.Matches[6].Title);
        Assert.All(state.Matches, m =>
        {
            Assert.False(m.Hidden);
            Assert.Equal(("Player 1", 20), (m.Players[0].Name, m.Players[0].Life));
            Assert.Equal(("Player 2", 20), (m.Players[1].Name, m.Players[1].Life));
        });
    }

    [Fact]
    public void The_json_shape_is_the_one_phones_and_obs_read()
    {
        var state = new GameState();
        state.Matches[0].Title = "Finals"; state.Matches[0].Players[0].Name = "Nukem"; state.Matches[0].Players[1].Life = 13;
        using var doc = JsonDocument.Parse(state.ToJson());
        var root = doc.RootElement;
        Assert.Equal(new[] { "lifeMode", "matches", "updated_at" }, root.EnumerateObject().Select(p => p.Name));
        var first = root.GetProperty("matches")[0];
        Assert.Equal(new[] { "title", "hidden", "players" }, first.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Finals", first.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.False, first.GetProperty("hidden").ValueKind);
        Assert.Equal(new[] { "name", "life" }, first.GetProperty("players")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal("Nukem", first.GetProperty("players")[0].GetProperty("name").GetString());
        Assert.Equal(13, first.GetProperty("players")[1].GetProperty("life").GetInt32());
        Assert.Equal(20, root.GetProperty("matches").GetArrayLength());
    }

    [Fact]
    public void A_save_file_written_by_the_python_versions_loads_unchanged()
    {
        const string saved = """
        {
          "lifeMode": "yugioh",
          "matches": [
            { "title": "#1", "hidden": false, "players": [ { "name": "ava", "life": 13 }, { "name": "Ben K", "life": 32 } ] },
            { "title": "Table 2", "hidden": true, "players": [ { "name": "A", "life": 7600 }, { "name": "B", "life": -200 } ] }
          ],
          "updated_at": "2026-11-14T21:10:03.123456+00:00"
        }
        """;
        var state = GameState.FromJson(saved);
        Assert.Equal("yugioh", state.LifeMode);
        Assert.Equal(("ava", 13, "Ben K", 32), (state.Matches[0].Players[0].Name, state.Matches[0].Players[0].Life, state.Matches[0].Players[1].Name, state.Matches[0].Players[1].Life));
        Assert.True(state.Matches[1].Hidden);
        Assert.Equal(("Table 2", 7600, -200), (state.Matches[1].Title, state.Matches[1].Players[0].Life, state.Matches[1].Players[1].Life));
        Assert.Equal("#3", state.Matches[2].Title);        // matches missing from the file come back as defaults
        Assert.Equal(20, state.Matches[19].Players[1].Life);
    }

    [Theory]
    [InlineData("""{"matches": "nope"}""")]
    [InlineData("""[1, 2, 3]""")]
    [InlineData("""{"lifeMode": "poker"}""")]
    public void Nonsense_reads_as_a_fresh_state(string json)
    {
        var state = GameState.FromJson(json);
        Assert.Equal("mtg", state.LifeMode);
        Assert.Equal("#1", state.Matches[0].Title);
    }

    [Fact]
    public void Bad_fields_fall_back_one_by_one()
    {
        var state = GameState.FromJson("""
        {"lifeMode": "poker", "matches": [
          {"title": "   ", "hidden": 1, "players": [{"name": "  Nukem  ", "life": "17"}, {"name": 5, "life": "lots"}]},
          "not a match",
          {"players": [{"life": 12.9}]}
        ]}
        """);
        Assert.Equal("mtg", state.LifeMode);
        Assert.Equal("#1", state.Matches[0].Title);
        Assert.True(state.Matches[0].Hidden);
        Assert.Equal(("Nukem", 17), (state.Matches[0].Players[0].Name, state.Matches[0].Players[0].Life));
        Assert.Equal(("Player 2", 20), (state.Matches[0].Players[1].Name, state.Matches[0].Players[1].Life));
        Assert.Equal("#2", state.Matches[1].Title);
        Assert.Equal(12, state.Matches[2].Players[0].Life);
        Assert.Equal(20, state.Matches[2].Players[1].Life);
    }

    [Fact]
    public void Pages_hold_five_visible_matches_and_close_ranks_around_hidden_ones()
    {
        var state = new GameState();
        Assert.Equal(4, Paging.PageCount(state));
        Assert.Equal(new[] { 5, 6, 7, 8, 9 }, Paging.PageIndexes(state, 1));
        state.Matches[0].Hidden = true; state.Matches[6].Hidden = true;
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Paging.PageIndexes(state, 0));
        Assert.Equal(new[] { 7, 8, 9, 10, 11 }, Paging.PageIndexes(state, 1));
        Assert.Equal(-1, Paging.PageOf(state, 6));
        Assert.Equal(1, Paging.PageOf(state, 7));
        Assert.Equal(new[] { 17, 18, 19 }, Paging.PageIndexes(state, 99));   // past the end shows the last page
        foreach (var m in state.Matches) m.Hidden = true;
        Assert.Equal(1, Paging.PageCount(state));
        Assert.Empty(Paging.PageIndexes(state, 0));
    }
}

public class StoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mtgdisplay-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    [Fact]
    public void Every_change_is_saved_and_a_restart_reads_it_back()
    {
        var store = new StateStore(_folder);
        int announced = 0;
        store.Changed += () => announced++;
        store.Adjust(0, 1, -3);
        store.SetNames(0, " Nukem ", "");
        store.SetTitle(0, "Finals");
        store.SetHidden(4, true);
        Assert.Equal(4, announced);
        Assert.False(File.Exists(Path.Combine(_folder, "state.tmp")));

        var again = new StateStore(_folder).Snapshot();
        Assert.Equal(("Finals", "Nukem", 17, "Player 2", 20), (again.Matches[0].Title, again.Matches[0].Players[0].Name, again.Matches[0].Players[0].Life, again.Matches[0].Players[1].Name, again.Matches[0].Players[1].Life));
        Assert.True(again.Matches[4].Hidden);
    }

    [Fact]
    public void A_damaged_save_file_starts_fresh_instead_of_failing()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "state.json"), "{ this is not json");
        Assert.Equal("#1", new StateStore(_folder).Snapshot().Matches[0].Title);
    }

    [Fact]
    public void Switching_game_sets_every_match_to_its_starting_life_and_resets_follow_it()
    {
        var store = new StateStore(null);
        store.Adjust(3, 2, -9);
        var state = store.SetLifeMode("yugioh");
        Assert.All(state.Matches, m => Assert.Equal((8000, 8000), (m.Players[0].Life, m.Players[1].Life)));
        store.Adjust(3, 2, -2500);
        Assert.Equal(8000, store.ResetLife(3).Matches[3].Players[1].Life);
        Assert.Equal("yugioh", store.SetLifeMode("poker").LifeMode);       // unknown game: nothing changes

        int announced = 0;
        store.Changed += () => announced++;
        store.SetLifeMode("yugioh");                                         // already playing it: life totals are left alone
        Assert.Equal(0, announced);
    }

    [Fact]
    public void Reset_everything_keeps_the_game_and_clears_the_rest()
    {
        var store = new StateStore(null);
        store.SetLifeMode("yugioh");
        store.SetTitle(2, "Semi"); store.SetNames(2, "A", "B"); store.SetHidden(2, true); store.Adjust(2, 1, -400);
        var state = store.ResetEverything();
        Assert.Equal("yugioh", state.LifeMode);
        Assert.Equal(("#3", false, "Player 1", 8000, "Player 2"), (state.Matches[2].Title, state.Matches[2].Hidden, state.Matches[2].Players[0].Name, state.Matches[2].Players[0].Life, state.Matches[2].Players[1].Name));
    }

    [Fact]
    public void Life_can_go_below_zero_and_never_wraps_around()
    {
        var store = new StateStore(null);
        Assert.Equal(-5, store.Adjust(0, 1, -25).Matches[0].Players[0].Life);
        store.SetLife(0, 2, int.MaxValue);
        Assert.Equal(int.MaxValue, store.Adjust(0, 2, 10).Matches[0].Players[1].Life);
        Assert.Equal(20, store.Adjust(99, 1, -1).Matches[0].Players[0].Life + 25);   // a match that does not exist changes nothing
    }

    [Fact]
    public void Hiding_a_page_and_showing_all()
    {
        var store = new StateStore(null);
        var state = store.SetHidden(Paging.PageIndexes(store.Snapshot(), 0), true);
        Assert.Equal(new[] { 5, 6, 7, 8, 9 }, Paging.PageIndexes(state, 0));
        Assert.Equal(20, Paging.Visible(store.ShowAll()).Count);
    }
}
