using System.Security.Cryptography;
using System.Text;

namespace Deadzone.App.Input;

/// <summary>Serial strings are optional, and some controllers ship with identical placeholders.</summary>
internal sealed class ControllerIdentity
{
    private readonly HashSet<string> _collisions = new(StringComparer.OrdinalIgnoreCase);

    public static string? SerialKey(string modelKey, string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return null;
        string normalized = new string(serial.Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
        if (normalized.Length < 6 || normalized.All(c => c == normalized[0]) ||
            normalized is "UNKNOWN" or "DEFAULT" or "SERIAL" or "SERIALNUMBER" or "NOTAVAILABLE"
                or "NOSERIAL" or "NOTAPPLICABLE" or "UNDEFINED" or "001122334455" or "AABBCCDDEEFF"
                or "000000000001" or "123456789ABC" or "0123456789AB" or "0123456789ABCDEF" ||
            "01234567890123456789".StartsWith(normalized, StringComparison.Ordinal) ||
            "12345678901234567890".StartsWith(normalized, StringComparison.Ordinal))
            return null;

        // Only the digest belongs in a profile key. Never persist the reported serial.
        return modelKey + "#serial:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    public void RejectDuplicates(IEnumerable<string?> keys)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? key in keys)
            if (key != null && !seen.Add(key))
                _collisions.Add(key);
    }

    public bool IsReliable(string? key) => key != null && !_collisions.Contains(key);
}
