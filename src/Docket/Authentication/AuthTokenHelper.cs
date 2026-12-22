using System.Text;
using System.Text.Json;

namespace Docket.Authentication;

internal static class AuthTokenHelper
{
    public static bool TryGetExpiry(string? token, out DateTimeOffset expiresAt)
    {
        expiresAt = default;

        if (string.IsNullOrWhiteSpace(token))
            return false;

        var parts = token.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
            return false;

        try
        {
            var payload = Base64UrlDecode(parts[1]);
            using var document = JsonDocument.Parse(payload);

            if (
                !document.RootElement.TryGetProperty("exp", out var expElement)
                || expElement.ValueKind != JsonValueKind.Number
            )
            {
                return false;
            }

            if (expElement.TryGetInt64(out var seconds))
            {
                expiresAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
                return true;
            }

            if (expElement.TryGetDouble(out var fractionalSeconds))
            {
                expiresAt = DateTimeOffset.FromUnixTimeSeconds((long)fractionalSeconds);
                return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static byte[] Base64UrlDecode(string payload)
    {
        var builder = new StringBuilder(payload.Length + 3);
        foreach (var character in payload)
        {
            switch (character)
            {
                case '-':
                    builder.Append('+');
                    break;
                case '_':
                    builder.Append('/');
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        switch (builder.Length % 4)
        {
            case 2:
                builder.Append("==");
                break;
            case 3:
                builder.Append('=');
                break;
            case 1:
                throw new FormatException("Invalid base64url payload.");
        }

        return Convert.FromBase64String(builder.ToString());
    }
}
