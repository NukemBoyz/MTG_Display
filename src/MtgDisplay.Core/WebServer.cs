using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MtgDisplay.Core;

/// <summary>
/// The small web server phones and OBS talk to. Deliberately tiny (a TcpListener, one request per connection) so the
/// program needs nothing installed and no administrator rights to listen on the local network.
/// Routes are the ones the phone page (web/match.js), the browser scoreboard and the OBS overlay already use.
/// </summary>
public sealed class WebServer : IDisposable
{
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxBodyBytes = 1024 * 1024;
    private static readonly Regex MatchPage = new(@"^/match/(\d+)(/player/[1-6])?$", RegexOptions.CultureInvariant);
    private static readonly Regex QrPage = new(@"^/qr/match/(\d+)/player/([1-6])\.svg$", RegexOptions.CultureInvariant);
    private static readonly Regex MatchApi = new(@"^/api/match/(\d+)/(adjust|set-life|names|reset|commander-damage|claim)$", RegexOptions.CultureInvariant);

    private readonly StateStore _store;
    private readonly DisplayState _display;
    private readonly Func<string> _lanIp;
    private readonly IPAddress _bind;
    private readonly CancellationTokenSource _stop = new();
    private TcpListener? _listener;

    public int Port { get; private set; }

    /// <summary>Requests from this PC change anything and never take a seat. Tests swap these to play a phone.</summary>
    internal Func<IPAddress, bool> IsThisPc { get; set; } = LanAddress.IsThisPc;

    /// <summary>Devices further away than the local network get nothing at all.</summary>
    internal Func<IPAddress, bool> IsNearby { get; set; } = LanAddress.IsNearby;

    /// <param name="port">0 lets Windows pick a free one (tests).</param>
    /// <param name="lanIp">The address to hand out in QR codes.</param>
    /// <param name="display">What the app's scoreboard is showing, so the web-page scoreboard can follow it.</param>
    public WebServer(StateStore store, int port, Func<string>? lanIp = null, IPAddress? bind = null, DisplayState? display = null)
    {
        _store = store;
        _display = display ?? new DisplayState();
        Port = port;
        _lanIp = lanIp ?? (() => LanAddress.Best());
        _bind = bind ?? IPAddress.Any;
    }

    /// <summary>Starts listening. Throws <see cref="SocketException"/> when the port is taken.</summary>
    public void Start()
    {
        var listener = new TcpListener(_bind, Port);
        listener.Start();
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(() => AcceptLoop(listener, _stop.Token));
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { }
    }

    private async Task AcceptLoop(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false); }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { return; }
            _ = Task.Run(() => Serve(client, stop), CancellationToken.None);
        }
    }

    private async Task Serve(TcpClient client, CancellationToken stop)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var stream = client.GetStream();
                var from = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
                // Read the request even from a device that gets turned away: closing a connection with unread data in it
                // resets it, and the device may then never see the answer.
                var request = await ReadRequest(stream, timeout.Token).ConfigureAwait(false);
                var response = from != null && !IsNearby(from) ? Json(403, "{\"error\": \"only devices on this network\"}")
                    : request == null ? Json(400, "{\"error\": \"bad request\"}")
                    : Route(request with { From = from });
                await stream.WriteAsync(response.ToBytes(request?.Method == "HEAD"), timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    // ---- request ----

    /// <param name="From">Who sent it; null when a test calls <see cref="Route"/> directly, which counts as this PC.</param>
    /// <param name="Token">The X-Seat-Token header: the seat a phone holds (see <see cref="SeatLocks"/>).</param>
    internal sealed record Request(string Method, string Path, byte[] Body, IPAddress? From = null, string? Token = null);

    private static async Task<Request?> ReadRequest(NetworkStream stream, CancellationToken stop)
    {
        var buffer = new byte[4096];
        using var received = new MemoryStream();
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            int n = await stream.ReadAsync(buffer, stop).ConfigureAwait(false);
            if (n == 0) return null;
            received.Write(buffer, 0, n);
            headerEnd = IndexOfHeaderEnd(received.GetBuffer(), (int)received.Length);
            if (headerEnd < 0 && received.Length > MaxHeaderBytes) return null;
        }
        var all = received.GetBuffer();
        string[] lines = Encoding.ASCII.GetString(all, 0, headerEnd).Split("\r\n");
        string[] first = lines[0].Split(' ');
        if (first.Length < 2) return null;
        int length = 0;
        string? token = null;
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0 && line.AsSpan(0, colon).Trim().Equals("X-Seat-Token", StringComparison.OrdinalIgnoreCase))
                token = line.Substring(colon + 1).Trim();
            if (colon > 0 && line.AsSpan(0, colon).Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                && !int.TryParse(line.AsSpan(colon + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out length)) return null;
        }
        if (length < 0 || length > MaxBodyBytes) return null;
        var body = new byte[length];
        int have = Math.Min(length, (int)received.Length - (headerEnd + 4));
        Array.Copy(all, headerEnd + 4, body, 0, have);
        while (have < length)
        {
            int n = await stream.ReadAsync(body.AsMemory(have, length - have), stop).ConfigureAwait(false);
            if (n == 0) return null;
            have += n;
        }
        string target = first[1];
        int query = target.IndexOf('?');
        if (query >= 0) target = target.Substring(0, query);
        return new Request(first[0].ToUpperInvariant(), Uri.UnescapeDataString(target), body, Token: token);
    }

    private static int IndexOfHeaderEnd(byte[] data, int length)
    {
        for (int i = 0; i + 3 < length; i++)
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n') return i;
        return -1;
    }

    // ---- response ----

    internal sealed record Response(int Status, string ContentType, byte[] Body, bool Cors = false)
    {
        public byte[] ToBytes(bool headOnly)
        {
            string reason = Status switch { 200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
            var head = new StringBuilder()
                .Append("HTTP/1.1 ").Append(Status).Append(' ').Append(reason).Append("\r\n")
                .Append("Content-Type: ").Append(ContentType).Append("\r\n");
            if (Cors) head.Append("Access-Control-Allow-Origin: *\r\n");
            head.Append("Content-Length: ").Append(Body.Length).Append("\r\n")
                .Append("Cache-Control: no-store\r\n")
                .Append("Connection: close\r\n\r\n");
            byte[] headBytes = Encoding.ASCII.GetBytes(head.ToString());
            if (headOnly) return headBytes;
            var all = new byte[headBytes.Length + Body.Length];
            headBytes.CopyTo(all, 0);
            Body.CopyTo(all, headBytes.Length);
            return all;
        }
    }

    private static Response Json(int status, string json, bool cors = false) => new(status, "application/json", Encoding.UTF8.GetBytes(json), cors);
    private static Response Json(GameState state, bool cors = false) => new(200, "application/json", state.ToJsonBytes(), cors);
    private static Response NotFound() => Json(404, "{\"error\": \"not found\"}");

    // ---- routes ----

    internal Response Route(Request request)
    {
        if (request.Method is "GET" or "HEAD") return Get(request.Path);
        if (request.Method == "POST") return Post(request);
        return Json(405, "{\"error\": \"method not allowed\"}");
    }

    private Response Get(string path)
    {
        // Readable by pages from another origin: an OBS browser source showing an overlay from a local file reads the
        // life totals here. Read-only; the POST routes that change a match do not get the header.
        if (path == "/api/state") return Json(_store.Snapshot(), cors: true);

        if (path == "/api/board") return Board();

        if (path == "/api/server-info")
        {
            string ip = _lanIp();
            using var buffer = new MemoryStream();
            using (var w = new Utf8JsonWriter(buffer))
            {
                w.WriteStartObject();
                w.WriteString("lan_ip", ip);
                w.WriteNumber("port", Port);
                w.WriteString("lan_origin", $"http://{ip}:{Port}");
                w.WriteStartArray("candidates");
                foreach (string candidate in LanAddress.Ranked())
                {
                    w.WriteStartObject();
                    w.WriteString("ip", candidate);
                    w.WriteString("note", LanAddress.Describe(candidate));
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return new Response(200, "application/json", buffer.ToArray());
        }

        // The QR code that opens a player's phone counter, for the web-page scoreboard.
        var qr = QrPage.Match(path);
        if (qr.Success)
        {
            int table = MatchIndex(qr.Groups[1].Value);
            if (table < 0) return NotFound();
            // Team games colour a code by its team (blue above, red below), the other games by table.
            int team = GameState.TeamOf(_store.Snapshot().LifeMode, qr.Groups[2].Value[0] - '1');
            return new Response(200, "image/svg+xml",
                QrSvg.For($"http://{_lanIp()}:{Port}/match/{table + 1}/player/{qr.Groups[2].Value}", QrSvg.ColorFor(team == 0 ? table : team - 1)));
        }

        if (path == "/") return File("index.html");
        var page = MatchPage.Match(path);
        if (page.Success) return MatchIndex(page.Groups[1].Value) >= 0 ? File("match.html") : NotFound();
        if (path.Split('/').Contains("..")) return Json(400, "{\"error\": \"bad path\"}");
        return File(path.TrimStart('/'));
    }

    /// <summary>
    /// Everything the web-page scoreboard needs in one read: the matches, what the app's scoreboard is showing
    /// (view, page, rules sheet) and the tournament standings worked out here so the page does not redo the sums.
    /// </summary>
    private Response Board()
    {
        var state = _store.Snapshot();
        var display = _display.Current;
        int page = Paging.ClampPage(state, display.Page);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("version", AppInfo.Version);
            w.WriteStartObject("display");
            w.WriteString("view", display.View == DisplaySnapshot.Tournament && state.Tournament == null ? DisplaySnapshot.Life : display.View);
            w.WriteString("rules", display.Rules);
            w.WriteNumber("page", page);
            w.WriteNumber("pageCount", Paging.PageCount(state));
            w.WriteBoolean("hideCodes", state.HideCodes);
            w.WriteStartArray("pageMatches");
            foreach (int index in Paging.PageIndexes(state, page)) w.WriteNumberValue(index);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WritePropertyName("state");
            state.Write(w);
            w.WriteStartArray("standings");
            if (state.Tournament != null)
                foreach (var s in state.Tournament.Standings())
                {
                    w.WriteStartObject();
                    w.WriteNumber("rank", s.Rank);
                    w.WriteNumber("id", s.Id);
                    w.WriteString("name", s.Name);
                    w.WriteNumber("points", s.Points);
                    w.WriteString("record", s.Record);
                    w.WriteNumber("opponentWin", Math.Round(s.OpponentWin * 100, 1));
                    w.WriteNumber("gameWin", Math.Round(s.GameWin * 100, 1));
                    w.WriteBoolean("dropped", s.Dropped);
                    w.WriteEndObject();
                }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return new Response(200, "application/json", buffer.ToArray(), Cors: true);
    }

    private static Response File(string path)
    {
        byte[]? data = path.Length == 0 ? null : WebAssets.Read(path);
        return data == null ? NotFound() : new Response(200, WebAssets.ContentType(path), data);
    }

    /// <summary>Match number in a URL ("1".."20") to its index, or -1.</summary>
    private static int MatchIndex(string number) =>
        int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= GameState.MatchCount ? n - 1 : -1;

    private Response Post(Request request)
    {
        string path = request.Path;
        byte[] body = request.Body;
        var api = MatchApi.Match(path);
        if (path != "/api/state" && !(api.Success && MatchIndex(api.Groups[1].Value) >= 0)) return NotFound();
        bool thisPc = request.From == null || IsThisPc(request.From);
        // Replacing every match at once is for this PC only; earlier versions' browser pages ran here.
        if (path == "/api/state" && !thisPc) return Json(403, "{\"error\": \"only this PC can replace everything\"}");

        JsonDocument doc;
        try { doc = JsonDocument.Parse(body.Length == 0 ? "{}"u8.ToArray() : body); }
        catch (JsonException) { return Json(400, "{\"error\": \"invalid JSON\"}"); }
        using (doc)
        {
            var payload = doc.RootElement;
            if (path == "/api/state") return Json(_store.Replace(payload));

            int match = MatchIndex(api.Groups[1].Value);
            string action = api.Groups[2].Value;
            if (action == "claim") return Claim(match, payload, request.Token, thisPc);
            // Once a phone has taken a seat at this table, only the phones holding its seats (and this PC) change it.
            if (!thisPc && !_store.Locks.MayChange(match, request.Token))
                return Json(403, "{\"error\": \"another phone keeps this table\"}");
            if (action == "reset") return Json(_store.ResetLife(match));
            if (payload.ValueKind != JsonValueKind.Object) return Json(400, "{\"error\": \"bad payload\"}");

            switch (action)
            {
                case "adjust":
                    if (!WholeNumber(payload, "player", 1, out int player) || !WholeNumber(payload, "delta", 0, out int delta))
                        return Json(400, "{\"error\": \"bad payload\"}");
                    return Json(_store.Adjust(match, player, delta));
                case "set-life":
                    if (!WholeNumber(payload, "player", 1, out player)) player = 1;
                    return Json(_store.SetLife(match, player, payload.TryGetProperty("life", out var life) ? GameState.Life(life) : 20));
                case "commander-damage":
                    if (!WholeNumber(payload, "player", 1, out player) || !WholeNumber(payload, "from", 0, out int from)
                        || !WholeNumber(payload, "delta", 0, out delta))
                        return Json(400, "{\"error\": \"bad payload\"}");
                    return Json(_store.AdjustCommanderDamage(match, player, from, delta));
                default:   // names: one player ({player, name}) or the first two together ({player1, player2}), as earlier versions sent
                    if (payload.TryGetProperty("name", out var one) && one.ValueKind == JsonValueKind.String
                        && WholeNumber(payload, "player", 1, out player))
                        return Json(_store.SetName(match, player, one.GetString()));
                    return Json(_store.SetNames(match,
                        payload.TryGetProperty("player1", out var p1) && p1.ValueKind == JsonValueKind.String ? p1.GetString() : null,
                        payload.TryGetProperty("player2", out var p2) && p2.ValueKind == JsonValueKind.String ? p2.GetString() : null));
            }
        }
    }

    /// <summary>
    /// A phone opening a seat ({seat}: 1 to 6, or 0 for the whole-table page) or checking it still has it. Answers
    /// {status, token}: "yours" with the token to send as X-Seat-Token, or "taken", "freed" or "reseated".
    /// This PC never takes a seat: it may change everything anyway.
    /// </summary>
    private Response Claim(int match, JsonElement payload, string? token, bool thisPc)
    {
        if (payload.ValueKind != JsonValueKind.Object || !WholeNumber(payload, "seat", SeatLocks.WholeTable, out int seat))
            return Json(400, "{\"error\": \"bad payload\"}");
        var (status, held) = thisPc ? (SeatLocks.Yours, "") : _store.Locks.Claim(match, seat, token);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("status", status);
            if (held != null) w.WriteString("token", held);
            w.WriteEndObject();
        }
        return new Response(200, "application/json", buffer.ToArray());
    }

    /// <summary>A whole number from the payload (a number, or digits in text); missing gives the fallback; anything else fails.</summary>
    private static bool WholeNumber(JsonElement payload, string name, int fallback, out int value)
    {
        value = fallback;
        if (!payload.TryGetProperty(name, out var v)) return true;
        if (v.ValueKind == JsonValueKind.Number)
        {
            if (v.TryGetInt32(out value)) return true;
            if (v.TryGetDouble(out double d) && Math.Abs(d) < int.MaxValue) { value = (int)Math.Truncate(d); return true; }
            return false;
        }
        return v.ValueKind == JsonValueKind.String
            && int.TryParse(v.GetString()!.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }
}
