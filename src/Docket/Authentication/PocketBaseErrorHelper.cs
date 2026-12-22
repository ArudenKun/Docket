using FluentResults;

namespace Docket.Authentication;

internal static class PocketBaseErrorHelper
{
    public static bool TryGetStatusCode(ResultBase result, out int statusCode)
    {
        foreach (var error in result.Errors)
        {
            if (TryGetStatusCode(error, out statusCode))
                return true;
        }

        statusCode = 0;
        return false;
    }

    public static bool TryGetStatusCode(IError error, out int statusCode)
    {
        if (
            error.Metadata.TryGetValue("Statuscode", out var statusValue)
            && TryParseStatusCode(statusValue, out statusCode)
        )
        {
            return true;
        }

        statusCode = 0;
        return false;
    }

    private static bool TryParseStatusCode(object? value, out int statusCode)
    {
        switch (value)
        {
            case int intValue:
                statusCode = intValue;
                return true;
            case long longValue when longValue is >= int.MinValue and <= int.MaxValue:
                statusCode = (int)longValue;
                return true;
            case string stringValue when int.TryParse(stringValue, out var parsed):
                statusCode = parsed;
                return true;
            default:
                statusCode = 0;
                return false;
        }
    }
}
