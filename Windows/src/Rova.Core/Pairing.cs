using System.Security.Cryptography;

namespace Rova.Core;

/// <summary>The 32-byte certificate fingerprint and 32-byte secret from the pairing code.</summary>
public sealed class Pairing
{
    public byte[] Fingerprint { get; }
    public byte[] Token { get; }

    public Pairing(byte[] fingerprint, byte[] token)
    {
        if (fingerprint.Length != 32 || token.Length != 32) throw new ArgumentException("Fingerprint and token must be 32 bytes.");
        Fingerprint = fingerprint;
        Token = token;
    }

    public string Code => Convert.ToBase64String(Fingerprint.Concat(Token).ToArray());

    public static Pairing? FromCode(string text)
    {
        try
        {
            var bytes = Convert.FromBase64String(text.Trim());
            return bytes.Length == 64 ? new Pairing(bytes[..32], bytes[32..]) : null;
        }
        catch (FormatException) { return null; }
    }

    public static Pairing Create(byte[] fingerprint) => new(fingerprint, RandomNumberGenerator.GetBytes(32));
}

/// <summary>Hosts and Port are optional address hints from the QR code, used when Wi-Fi discovery is blocked.</summary>
public sealed record ScannedPairing(Pairing Pairing, string? ComputerName, IReadOnlyList<string>? Hosts = null, int? Port = null);

public static class PairingLink
{
    public static string Make(Pairing pairing, string computerName, IEnumerable<string>? hosts = null, int? port = null)
    {
        var link = $"rovalink://pair?n={Uri.EscapeDataString(computerName)}&c={Uri.EscapeDataString(pairing.Code)}";
        var list = hosts?.Where(IsPrivateIPv4).Take(4).ToList();
        if (list is { Count: > 0 } && port is > 0 and <= 65535) link += $"&h={string.Join(",", list)}&p={port}";
        return link;
    }

    /// <summary>Only private network addresses are ever offered or dialled from a scanned code.</summary>
    public static bool IsPrivateIPv4(string text)
    {
        var parts = text.Split('.');
        if (parts.Length != 4 || !parts.All(p => int.TryParse(p, out var n) && n is >= 0 and <= 255 && p == n.ToString())) return false;
        int a = int.Parse(parts[0]), b = int.Parse(parts[1]);
        return a == 10 || (a == 172 && b is >= 16 and <= 31) || (a == 192 && b == 168);
    }

    /// <summary>Accepts rovalink://pair?n=Name&amp;c=Code or a bare code. A plus sign in the code is never turned into a space.</summary>
    public static ScannedPairing? Parse(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("rovalink://pair", StringComparison.OrdinalIgnoreCase))
        {
            var query = trimmed.Contains('?') ? trimmed[(trimmed.IndexOf('?') + 1)..] : "";
            string? name = null, code = null;
            var hosts = new List<string>();
            int? port = null;
            foreach (var part in query.Split('&'))
            {
                var eq = part.IndexOf('=');
                if (eq < 0) continue;
                var value = Uri.UnescapeDataString(part[(eq + 1)..]);
                switch (part[..eq])
                {
                    case "n": name = value; break;
                    case "c": code = value; break;
                    case "h": hosts = value.Split(',').Select(h => h.Trim()).Where(IsPrivateIPv4).Take(4).ToList(); break;
                    case "p": if (int.TryParse(value, out var p) && p is >= 1 and <= 65535) port = p; break;
                }
            }
            var pairing = code is null ? null : Pairing.FromCode(code);
            return pairing is null ? null : new ScannedPairing(pairing, name, hosts, port);
        }
        var bare = Pairing.FromCode(trimmed);
        return bare is null ? null : new ScannedPairing(bare, null);
    }
}
