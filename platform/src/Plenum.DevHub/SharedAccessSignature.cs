using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Plenum.DevHub;

/// <summary>
/// Checks the shared access signatures of Azure IoT Hub:
/// "SharedAccessSignature sr={resource}&amp;sig={signature}&amp;se={expiry}[&amp;skn={policy}]".
/// </summary>
public static class SharedAccessSignature
{
    private const string Prefix = "SharedAccessSignature ";

    public static bool IsValid(string? token, string expectedResource, string base64Key, DateTimeOffset now)
    {
        if (token is null || !token.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var fields = token[Prefix.Length..].Split('&')
            .Select(field => field.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1]);
        if (!fields.TryGetValue("sr", out var resource) || !fields.TryGetValue("sig", out var signature) ||
            !fields.TryGetValue("se", out var expiry) ||
            !long.TryParse(expiry, CultureInfo.InvariantCulture, out var seconds) || seconds <= now.ToUnixTimeSeconds())
            return false;
        if (!string.Equals(WebUtility.UrlDecode(resource), expectedResource, StringComparison.OrdinalIgnoreCase)) return false;

        // The signature covers the resource exactly as it is written in the token.
        var expected = HMACSHA256.HashData(Convert.FromBase64String(base64Key), Encoding.UTF8.GetBytes($"{resource}\n{expiry}"));
        var actual = new byte[expected.Length];
        return Convert.TryFromBase64String(WebUtility.UrlDecode(signature), actual, out var length)
            && length == expected.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
