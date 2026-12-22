using System.Net;
using System.Net.Sockets;

namespace BlueDrive.Application.Security;

/// <summary>Addresses and CIDR ranges an administrator types (SP-297): "203.0.113.7", "203.0.113.0/24", "2001:db8::/32".</summary>
public static class NetworkRanges
{
    /// <summary>An address without a length is that one address; bits after the length are ignored (203.0.113.7/24 is 203.0.113.0/24).</summary>
    public static bool TryParse(string? text, out byte[] network, out int length)
    {
        (network, length) = ([], 0);
        var parts = (text ?? "").Trim().Split('/');
        if (parts.Length > 2 || !IPAddress.TryParse(parts[0], out var address)) return false;
        // "10" and "10.1" are addresses to .NET (0.0.0.10): a typing mistake here.
        if (address.AddressFamily == AddressFamily.InterNetwork && parts[0].Count(c => c == '.') != 3) return false;
        network = Bytes(address);
        length = network.Length * 8;
        return parts.Length == 1 || (int.TryParse(parts[1], System.Globalization.NumberStyles.None, null, out var l) && l <= length && (length = l) >= 0);
    }

    /// <summary>An unknown address is in no range.</summary>
    public static bool Contains(IEnumerable<string> ranges, IPAddress? address)
    {
        if (address is null) return false;
        var bytes = Bytes(address);
        return ranges.Any(r => TryParse(r, out var network, out var length) && network.Length == bytes.Length && SamePrefix(network, bytes, length));
    }

    private static byte[] Bytes(IPAddress a) => (a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).GetAddressBytes();

    private static bool SamePrefix(byte[] a, byte[] b, int length)
    {
        var whole = length / 8;
        if (!a.AsSpan(0, whole).SequenceEqual(b.AsSpan(0, whole))) return false;
        var rest = length % 8;
        return rest == 0 || (a[whole] ^ b[whole]) >> (8 - rest) == 0;
    }
}
