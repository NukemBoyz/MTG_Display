using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MtgDisplay.Core;

/// <summary>
/// Picks the address phones can reach. A PC often has several (VPN, Hyper-V, Docker, VirtualBox); they are ranked so
/// a real home or venue network wins and the QR codes do not point at a virtual adapter.
/// </summary>
public static class LanAddress
{
    /// <summary>Higher means more likely to be reachable by phones; -1 is not usable at all.</summary>
    public static int Score(string ip)
    {
        if (!TryParts(ip, out int a, out int b, out int c)) return -1;
        if (a == 127) return -1;
        if (a == 169 && b == 254) return 1;
        if (a == 100 && b >= 64 && b <= 127) return 5;
        if (a == 192 && b == 168) return c is 56 or 137 or 99 ? 25 : 100;
        if (a == 10) return 85;
        if (a == 172 && b >= 16 && b <= 31) return b is 17 or 18 or 19 or 20 ? 30 : 65;
        if (a == 198 && b == 18) return 2;
        return 20;
    }

    public static string Describe(string ip)
    {
        if (!TryParts(ip, out int a, out int b, out int c)) return "unrecognised";
        if (a == 127) return "loopback, this PC only";
        if (a == 169 && b == 254) return "no DHCP - cable unplugged or Wi-Fi not joined";
        if (a == 100 && b >= 64 && b <= 127) return "VPN or carrier NAT (Tailscale uses this) - not your Wi-Fi";
        if (a == 192 && b == 168 && c == 56) return "VirtualBox host-only adapter";
        if (a == 192 && b == 168 && c == 137) return "Windows hotspot / internet sharing";
        if (a == 192 && b == 168) return "home network - phones can reach this";
        if (a == 10) return "private network - phones can probably reach this";
        if (a == 172 && b >= 17 && b <= 20) return "Docker or Hyper-V virtual adapter";
        if (a == 172 && b >= 16 && b <= 31) return "private network";
        return "public address - unusual for a home LAN";
    }

    private static bool TryParts(string ip, out int a, out int b, out int c)
    {
        a = b = c = 0;
        var parts = ip.Split('.');
        if (parts.Length != 4) return false;
        var n = new int[4];
        for (int i = 0; i < 4; i++)
            if (!int.TryParse(parts[i], out n[i]) || n[i] < 0 || n[i] > 255) return false;
        a = n[0]; b = n[1]; c = n[2];
        return true;
    }

    public static List<string> Candidates()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var address in nic.GetIPProperties().UnicastAddresses)
                    if (address.Address.AddressFamily == AddressFamily.InterNetwork) found.Add(address.Address.ToString());
            }
        }
        catch (NetworkInformationException) { }
        try
        {
            // The address Windows would use to reach the internet. Nothing is sent: a UDP "connect" only picks the route.
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect("8.8.8.8", 80);
            if (probe.LocalEndPoint is IPEndPoint local) found.Add(local.Address.ToString());
        }
        catch (SocketException) { }
        return found.ToList();
    }

    /// <summary>Usable addresses, best first.</summary>
    public static List<string> Ranked(IEnumerable<string>? candidates = null) =>
        (candidates ?? Candidates()).Where(ip => Score(ip) >= 0).OrderByDescending(Score).ThenBy(ip => ip, StringComparer.Ordinal).ToList();

    public static string Best(string? forced = null)
    {
        if (!string.IsNullOrEmpty(forced)) return forced;
        var ranked = Ranked();
        return ranked.Count > 0 ? ranked[0] : "127.0.0.1";
    }

    // ---------------------------------------------------------------- who is asking

    private static readonly object NetworksGate = new();
    private static DateTime _networksRead = DateTime.MinValue;
    private static List<(byte[] Address, byte[] Mask)> _networks = new();

    /// <summary>This PC's own IPv4 addresses and their network masks, read again at most every 30 seconds.</summary>
    private static List<(byte[] Address, byte[] Mask)> OwnNetworks(TimeSpan maxAge)
    {
        lock (NetworksGate)
        {
            if (DateTime.UtcNow - _networksRead < maxAge) return _networks;
            var found = new List<(byte[], byte[])>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var address in nic.GetIPProperties().UnicastAddresses)
                        if (address.Address.AddressFamily == AddressFamily.InterNetwork && address.IPv4Mask != null)
                            found.Add((address.Address.GetAddressBytes(), address.IPv4Mask.GetAddressBytes()));
                }
            }
            catch (NetworkInformationException) { }
            _networks = found;
            _networksRead = DateTime.UtcNow;
            return found;
        }
    }

    private static IPAddress Plain(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    /// <summary>A request from this PC itself: loopback, or one of the PC's own addresses.</summary>
    public static bool IsThisPc(IPAddress remote)
    {
        remote = Plain(remote);
        if (IPAddress.IsLoopback(remote)) return true;
        byte[] bytes = remote.GetAddressBytes();
        return Any(maxAge => OwnNetworks(maxAge).Any(n => n.Address.AsSpan().SequenceEqual(bytes)));
    }

    /// <summary>
    /// A device on one of the networks this PC is on, what Windows Firewall calls the local subnet: the phones at the
    /// tables. Anything further away (another network, the internet through a forwarded port) is turned away.
    /// </summary>
    public static bool IsNearby(IPAddress remote)
    {
        remote = Plain(remote);
        if (IPAddress.IsLoopback(remote)) return true;
        if (remote.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] r = remote.GetAddressBytes();
        return Any(maxAge => OwnNetworks(maxAge).Any(n => SameNetwork(r, n.Address, n.Mask)));
    }

    /// <summary>Asks the cached list first and, when it says no, a fresh one (the PC may have just joined a network).</summary>
    private static bool Any(Func<TimeSpan, bool> ask) => ask(TimeSpan.FromSeconds(30)) || ask(TimeSpan.FromSeconds(2));

    internal static bool SameNetwork(byte[] remote, byte[] own, byte[] mask)
    {
        if (remote.Length != 4 || own.Length != 4 || mask.Length != 4 || mask.All(b => b == 0)) return false;
        for (int i = 0; i < 4; i++)
            if ((remote[i] & mask[i]) != (own[i] & mask[i])) return false;
        return true;
    }
}
