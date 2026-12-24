using System.Globalization;
using System.Text.Json;
using PocketBase.SDK;

namespace Docket.Authentication;

internal static class AuthTokenHelper
{
    public static bool TryGetExpiry(string? token, out DateTimeOffset expiresAt)
    {
        expiresAt = default;

        if (string.IsNullOrWhiteSpace(token))
            return false;

        var payload = PocketBaseJwt.GetTokenPayload(token);
        if (!payload.TryGetValue("exp", out var expElement))
            return false;

        double seconds;
        switch (expElement.ValueKind)
        {
            case JsonValueKind.Number when expElement.TryGetDouble(out var numericSeconds):
                seconds = numericSeconds;
                break;
            case JsonValueKind.String
                when double.TryParse(
                    expElement.GetString(),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var parsedSeconds
                ):
                seconds = parsedSeconds;
                break;
            default:
                return false;
        }

        if (!double.IsFinite(seconds))
            return false;

        try
        {
            expiresAt = DateTimeOffset.FromUnixTimeSeconds((long)seconds);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
