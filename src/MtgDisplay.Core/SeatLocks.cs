using System.Security.Cryptography;

namespace MtgDisplay.Core;

/// <summary>
/// Which phone holds which seat. The first phone to open a seat's QR code takes it and gets a token; from then on only
/// the phones holding a seat at that table (and this PC) can change the table. The operator can free a seat: the phone
/// that had it is told so and stops changing anything, and the next phone that opens the seat takes it. A table no
/// phone has taken stays open to everyone, as it always was. Kept in memory only: after a restart the phones that
/// still have their token take their seats back the next time they check in, which they do every few seconds.
/// </summary>
public sealed class SeatLocks
{
    /// <summary>The seat a whole-table page (/match/N, every player on one phone) holds.</summary>
    public const int WholeTable = 0;

    public const string Yours = "yours", Taken = "taken", Freed = "freed", Reseated = "reseated";

    private readonly object _gate = new();
    private readonly Dictionary<(int Match, int Seat), string> _held = new();
    private readonly Dictionary<string, string> _gone = new(StringComparer.Ordinal);   // token → Freed or Reseated

    /// <summary>Raised after a seat is taken or freed, on the thread that did it.</summary>
    public event Action? Changed;

    private static bool Valid(int match, int seat) =>
        match >= 0 && match < GameState.MatchCount && seat >= WholeTable && seat <= GameState.MaxSeats;

    /// <summary>A token as handed out: 32 lower-case hex digits.</summary>
    public static bool WellFormed(string? token) =>
        token is { Length: 32 } && token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>
    /// A phone opening (or checking in on) a seat. Gives <see cref="Yours"/> and the token to use, or says why not:
    /// <see cref="Taken"/> by another phone, or this phone's token was <see cref="Freed"/> by the operator or
    /// <see cref="Reseated"/> when the tables changed.
    /// </summary>
    public (string Status, string? Token) Claim(int match, int seat, string? token)
    {
        if (!Valid(match, seat)) return (Taken, null);
        if (!WellFormed(token)) token = null;
        lock (_gate)
        {
            if (token != null && _gone.TryGetValue(token, out string? why)) return (why, null);
            if (_held.TryGetValue((match, seat), out string? held))
                return token != null && CryptographicOperations.FixedTimeEquals(Bytes(held), Bytes(token)) ? (Yours, held) : (Taken, null);
            // Free: a phone coming back after a restart keeps its token, a new one gets one.
            token ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            _held[(match, seat)] = token;
        }
        Changed?.Invoke();
        return (Yours, token);
    }

    private static byte[] Bytes(string s) => System.Text.Encoding.ASCII.GetBytes(s);

    /// <summary>Whether a phone with this token may change the table: it holds a seat there, or nobody does.</summary>
    public bool MayChange(int match, string? token)
    {
        lock (_gate)
        {
            bool anyone = false;
            foreach (var ((m, _), held) in _held)
            {
                if (m != match) continue;
                anyone = true;
                if (token != null && held == token) return true;
            }
            return !anyone;
        }
    }

    /// <summary>The seats phones hold at a table, in order (<see cref="WholeTable"/> first).</summary>
    public IReadOnlyList<int> Held(int match)
    {
        lock (_gate) return _held.Keys.Where(k => k.Match == match).Select(k => k.Seat).OrderBy(s => s).ToList();
    }

    /// <summary>The operator frees a seat: its phone is told, and the next phone that opens the seat takes it.</summary>
    public void Free(int match, int seat) => Release(k => k.Match == match && k.Seat == seat, Freed);

    /// <summary>Every seat at once, when the people at the tables change (a new round, a reset, the end of a tournament).</summary>
    public void FreeAll() => Release(_ => true, Reseated);

    private void Release(Func<(int Match, int Seat), bool> which, string why)
    {
        lock (_gate)
        {
            var keys = _held.Keys.Where(which).ToList();
            if (keys.Count == 0) return;
            foreach (var key in keys)
            {
                _gone[_held[key]] = why;
                _held.Remove(key);
            }
        }
        Changed?.Invoke();
    }
}
