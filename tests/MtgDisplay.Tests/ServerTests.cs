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
}
