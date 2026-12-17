using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MtgDisplay.Core;

namespace MtgDisplay.Tests;

/// <summary>The routes phones, the browser scoreboard and the OBS overlay use, over real HTTP on this PC only.</summary>
public class ServerTests : IDisposable
{
    private readonly StateStore _store = new(null);
    private readonly WebServer _server;
    private readonly HttpClient _http;

    public ServerTests()
    {
        _server = new WebServer(_store, 0, () => "192.168.1.50", IPAddress.Loopback);
        _server.Start();
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_server.Port}") };
    }

    public void Dispose() { _http.Dispose(); _server.Dispose(); }

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private async Task<JsonElement> Post(string path, string json = "{}")
    {
        using var response = await _http.PostAsync(path, Body(json));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));   // other sites may read, never change
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    [Fact]
    public async Task State_is_readable_from_another_origin_for_the_obs_overlay()
    {
        using var response = await _http.GetAsync("/api/state");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var root = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("mtg", root.GetProperty("lifeMode").GetString());
        Assert.Equal(20, root.GetProperty("matches").GetArrayLength());
    }

    [Fact]
    public async Task A_phone_changes_life_names_and_resets_its_match()
    {
        var root = await Post("/api/match/1/adjust", """{"player": 1, "delta": -3}""");
        Assert.Equal(17, root.GetProperty("matches")[0].GetProperty("players")[0].GetProperty("life").GetInt32());
        root = await Post("/api/match/1/adjust", """{"player": 2, "delta": 5}""");
        Assert.Equal(25, root.GetProperty("matches")[0].GetProperty("players")[1].GetProperty("life").GetInt32());
        root = await Post("/api/match/20/set-life", """{"player": 2, "life": 4}""");
        Assert.Equal(4, root.GetProperty("matches")[19].GetProperty("players")[1].GetProperty("life").GetInt32());
        root = await Post("/api/match/1/names", """{"player1": "Nukem", "player2": "  "}""");
        Assert.Equal("Nukem", root.GetProperty("matches")[0].GetProperty("players")[0].GetProperty("name").GetString());
        Assert.Equal("Player 2", root.GetProperty("matches")[0].GetProperty("players")[1].GetProperty("name").GetString());
        using (var reset = await _http.PostAsync("/api/match/1/reset", null))   // the phone page posts this with no body
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        var after = _store.Snapshot().Matches[0];
        Assert.Equal((20, 20, "Nukem"), (after.Players[0].Life, after.Players[1].Life, after.Players[0].Name));
    }

    [Theory]
    [InlineData("/api/match/1/adjust", "not json", HttpStatusCode.BadRequest)]
    [InlineData("/api/match/1/adjust", """{"delta": "many"}""", HttpStatusCode.BadRequest)]
    [InlineData("/api/match/1/adjust", "[1]", HttpStatusCode.BadRequest)]
    [InlineData("/api/match/0/adjust", "{}", HttpStatusCode.NotFound)]
    [InlineData("/api/match/21/reset", "{}", HttpStatusCode.NotFound)]
    [InlineData("/api/nothing", "{}", HttpStatusCode.NotFound)]
    public async Task Bad_requests_are_refused_and_change_nothing(string path, string body, HttpStatusCode expected)
    {
        using var response = await _http.PostAsync(path, Body(body));
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(20, _store.Snapshot().Matches[0].Players[0].Life);
    }

    [Fact]
    public async Task The_browser_scoreboard_can_post_its_whole_copy()
    {
        var copy = _store.Snapshot();
        copy.LifeMode = "yugioh"; copy.Matches[3].Title = "Table 4"; copy.Matches[3].Hidden = true; copy.Matches[3].Players[0].Life = 6500;
        var root = await Post("/api/state", copy.ToJson());
        Assert.Equal("yugioh", root.GetProperty("lifeMode").GetString());
        var now = _store.Snapshot();
        Assert.Equal(("Table 4", true, 6500), (now.Matches[3].Title, now.Matches[3].Hidden, now.Matches[3].Players[0].Life));
    }

    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/match/1", "text/html")]
    [InlineData("/match/20/player/2", "text/html")]
    [InlineData("/match.js", "text/javascript")]
    [InlineData("/styles.css", "text/css")]
    [InlineData("/Pictures/MTG.png", "image/png")]
    [InlineData("/Pictures/YuGiOh.png?v=2", "image/png")]
    public async Task Pages_and_their_files_are_served(string path, string type)
    {
        using var response = await _http.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType!.MediaType);
        Assert.True((await response.Content.ReadAsByteArrayAsync()).Length > 100);
    }

    [Theory]
    [InlineData("/match/21")]
    [InlineData("/match/1/player/7")]
    [InlineData("/missing.html")]
    [InlineData("/%2e%2e/secret.txt")]
    public async Task Anything_else_is_not_served(string path)
    {
        using var response = await _http.GetAsync(path);
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.BadRequest });
    }

    [Fact]
    public async Task Server_info_gives_the_address_for_qr_codes()
    {
        var root = JsonDocument.Parse(await _http.GetStringAsync("/api/server-info")).RootElement;
        Assert.Equal("192.168.1.50", root.GetProperty("lan_ip").GetString());
        Assert.Equal(_server.Port, root.GetProperty("port").GetInt32());
        Assert.Equal($"http://192.168.1.50:{_server.Port}", root.GetProperty("lan_origin").GetString());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("candidates").ValueKind);
    }

    [Fact]
    public async Task Many_phones_at_once_all_count()
    {
        await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => Post("/api/match/2/adjust", """{"player": 1, "delta": -1}""")));
        Assert.Equal(-20, _store.Snapshot().Matches[1].Players[0].Life);
    }

    [Fact]
    public void A_taken_port_is_reported_and_a_stopped_server_frees_it()
    {
        var second = new WebServer(_store, _server.Port, bind: IPAddress.Loopback);
        Assert.Throws<SocketException>(second.Start);
        _server.Dispose();
        using var probe = new TcpClient();
        Assert.ThrowsAny<SocketException>(() => probe.Connect(IPAddress.Loopback, _server.Port));
    }

    [Theory]
    [InlineData("192.168.1.20", 100)]
    [InlineData("10.0.0.5", 85)]
    [InlineData("172.22.0.1", 65)]
    [InlineData("172.17.0.1", 30)]
    [InlineData("192.168.56.1", 25)]
    [InlineData("100.100.1.1", 5)]
    [InlineData("169.254.3.4", 1)]
    [InlineData("127.0.0.1", -1)]
    [InlineData("300.1.1.1", -1)]
    [InlineData("not an address", -1)]
    public void A_home_network_outranks_vpns_and_virtual_adapters(string ip, int score) => Assert.Equal(score, LanAddress.Score(ip));

    [Fact]
    public void The_best_address_is_the_highest_ranked() =>
        Assert.Equal(new[] { "192.168.1.20", "10.0.0.5", "100.100.1.1" }, LanAddress.Ranked(new[] { "100.100.1.1", "127.0.0.1", "10.0.0.5", "192.168.1.20" }));
    // ---------------------------------------------------------------- phones keeping their seats

    /// <summary>A request the way a phone on the Wi-Fi sends it (the server is told it is not this PC).</summary>
    private async Task<(HttpStatusCode Status, JsonElement Body)> Phone(string path, string json = "{}", string? token = null)
    {
        _server.IsThisPc = _ => false;
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Body(json) };
        if (token != null) request.Headers.Add("X-Seat-Token", token);
        using var response = await _http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, JsonDocument.Parse(text.Length == 0 ? "{}" : text).RootElement.Clone());
    }

    private async Task<(string Status, string? Token)> Claim(int table, int seat, string? token = null)
    {
        var (status, body) = await Phone($"/api/match/{table}/claim", $$"""{"seat": {{seat}}}""", token);
        Assert.Equal(HttpStatusCode.OK, status);
        return (body.GetProperty("status").GetString()!, body.TryGetProperty("token", out var t) ? t.GetString() : null);
    }

    [Fact]
    public async Task The_first_phone_to_open_a_seat_keeps_it_and_strangers_can_only_watch()
    {
        // Nobody holds table 1 yet: any phone may change it, as before.
        Assert.Equal(HttpStatusCode.OK, (await Phone("/api/match/1/adjust", """{"player": 1, "delta": -1}""")).Status);

        var (status, ava) = await Claim(1, 1);
        Assert.Equal(("yours", 32), (status, ava!.Length));
        Assert.Equal(("yours", ava), await Claim(1, 1, ava));                  // checking in keeps the same token
        var (ben, benToken) = await Claim(1, 2);                               // the opponent takes the other seat
        Assert.Equal("yours", ben);
        Assert.Equal(("taken", null), await Claim(1, 1));                      // a third phone on Ava's code

        // Both players change their table (opponents' totals too); a phone without a seat there cannot.
        Assert.Equal(HttpStatusCode.OK, (await Phone("/api/match/1/adjust", """{"player": 2, "delta": -3}""", ava)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Phone("/api/match/1/names", """{"player": 2, "name": "Ben"}""", benToken)).Status);
        foreach (string path in new[] { "/api/match/1/adjust", "/api/match/1/set-life", "/api/match/1/names", "/api/match/1/reset", "/api/match/1/commander-damage" })
            Assert.Equal(HttpStatusCode.Forbidden, (await Phone(path, """{"player": 1, "delta": -5, "life": 1, "name": "x", "from": 2}""")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Phone("/api/match/1/adjust", """{"player": 1, "delta": -5}""", "0123456789abcdef0123456789abcdef")).Status);
        // A seat at another table is no key to this one.
        var (_, elsewhere) = await Claim(2, 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Phone("/api/match/1/adjust", """{"player": 1, "delta": -5}""", elsewhere)).Status);
        var match = _store.Snapshot().Matches[0];
        Assert.Equal((19, 17, "Ben"), (match.Players[0].Life, match.Players[1].Life, match.Players[1].Name));

        // This PC is never locked out and never takes a seat.
        _server.IsThisPc = _ => true;
        Assert.Equal(16, (await Post("/api/match/1/adjust", """{"player": 1, "delta": -3}""")).GetProperty("matches")[0].GetProperty("players")[0].GetProperty("life").GetInt32());
        Assert.Equal(new[] { 1, 2 }, _store.Locks.Held(0));
    }

    [Fact]
    public async Task A_freed_seat_goes_to_the_next_phone_and_the_old_one_is_told()
    {
        var (_, first) = await Claim(3, 1);
        Assert.Equal("taken", (await Claim(3, 1)).Status);
        _store.Locks.Free(2, 1);                                                // the operator frees table 3, seat 1
        Assert.Equal(("freed", null), await Claim(3, 1, first));
        Assert.Equal(HttpStatusCode.OK, (await Phone("/api/match/3/adjust", """{"player": 1, "delta": -1}""", first)).Status);   // nobody holds the table now
        var (now, second) = await Claim(3, 1);                                  // the phone that was waiting gets it
        Assert.Equal("yours", now);
        Assert.Equal(HttpStatusCode.Forbidden, (await Phone("/api/match/3/adjust", """{"player": 1, "delta": -1}""", first)).Status);
        Assert.Equal(("freed", null), await Claim(3, 1, first));               // the freed phone does not get it back by checking in
        Assert.Equal("taken", (await Claim(3, 1)).Status);                      // ... nor by asking afresh while it is held
        _store.ResetEverything();                                               // new people at the tables
        Assert.Equal(("reseated", null), await Claim(3, 1, second));
        Assert.Empty(_store.Locks.Held(2));
    }

    [Fact]
    public async Task Only_this_pc_replaces_every_match_at_once()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Phone("/api/state", """{"matches": []}""")).Status);
        _server.IsThisPc = _ => true;
        await Post("/api/state", """{"lifeMode": "yugioh", "matches": []}""");
        Assert.Equal("yugioh", _store.Snapshot().LifeMode);
    }

    [Fact]
    public async Task Devices_beyond_the_local_network_get_nothing()
    {
        _server.IsNearby = _ => false;
        using var response = await _http.GetAsync("/api/state");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        // A turned-away request that carries a body still gets its answer (the server reads it before closing).
        using var post = await _http.PostAsync("/api/match/1/adjust", new StringContent("{\"player\": 1, \"delta\": -3}" + new string(' ', 60_000)));
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
    }

    [Theory]
    [InlineData("192.168.1.77", "192.168.1.5", "255.255.255.0", true)]
    [InlineData("192.168.2.77", "192.168.1.5", "255.255.255.0", false)]
    [InlineData("10.4.200.1", "10.4.0.9", "255.255.0.0", true)]
    [InlineData("8.8.8.8", "192.168.1.5", "0.0.0.0", false)]
    public void The_local_network_is_the_pcs_own_subnets(string remote, string own, string mask, bool nearby) =>
        Assert.Equal(nearby, LanAddress.SameNetwork(IPAddress.Parse(remote).GetAddressBytes(), IPAddress.Parse(own).GetAddressBytes(), IPAddress.Parse(mask).GetAddressBytes()));
}
