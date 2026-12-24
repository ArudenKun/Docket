namespace Docket.Core.PocketBase.Filters;

/// <summary>
/// Compile-time constants and path helpers for PocketBase filter and API rule macros.
/// Date/time macros are evaluated in UTC.
/// </summary>
public static class PocketBaseMacros
{
    // --- Current Date & Time Components (UTC) ---

    /// <summary>Current datetime string.</summary>
    public const string Now = "@now";

    /// <summary>Current second number (0-59).</summary>
    public const string Second = "@second";

    /// <summary>Current minute number (0-59).</summary>
    public const string Minute = "@minute";

    /// <summary>Current hour number (0-23).</summary>
    public const string Hour = "@hour";

    /// <summary>Current weekday number (0-6).</summary>
    public const string Weekday = "@weekday";

    /// <summary>Current day of the month number.</summary>
    public const string Day = "@day";

    /// <summary>Current month number (1-12).</summary>
    public const string Month = "@month";

    /// <summary>Current four-digit year number.</summary>
    public const string Year = "@year";

    // --- Relative Date & Time Boundaries (UTC) ---

    /// <summary>Yesterday's datetime relative to the current time.</summary>
    public const string Yesterday = "@yesterday";

    /// <summary>Tomorrow's datetime relative to the current time.</summary>
    public const string Tomorrow = "@tomorrow";

    /// <summary>Start of the current day as a datetime string.</summary>
    public const string TodayStart = "@todayStart";

    /// <summary>End of the current day as a datetime string.</summary>
    public const string TodayEnd = "@todayEnd";

    /// <summary>Start of the current month as a datetime string.</summary>
    public const string MonthStart = "@monthStart";

    /// <summary>End of the current month as a datetime string.</summary>
    public const string MonthEnd = "@monthEnd";

    /// <summary>Start of the current year as a datetime string.</summary>
    public const string YearStart = "@yearStart";

    /// <summary>End of the current year as a datetime string.</summary>
    public const string YearEnd = "@yearEnd";

    // --- Request Macros (primarily for API rules & server-evaluated filters) ---

    public static class Request
    {
        /// <summary>Context in which the rule is being evaluated (e.g., default, oauth2, realtime).</summary>
        public const string Context = "@request.context";

        /// <summary>HTTP request method (GET, POST, PATCH, DELETE, etc.).</summary>
        public const string Method = "@request.method";

        public const string QueryPrefix = "@request.query.";
        public const string HeadersPrefix = "@request.headers.";

        /// <summary>
        /// Submitted request body prefix (PocketBase v0.23+; older versions used <c>@request.data.</c>).
        /// </summary>
        public const string BodyPrefix = "@request.body.";

        /// <summary>Builds a <c>@request.query.&lt;param&gt;</c> macro.</summary>
        public static string Query(string parameterName) =>
            $"{QueryPrefix}{RequireName(parameterName, nameof(parameterName))}";

        /// <summary>
        /// Builds a normalized <c>@request.headers.&lt;header&gt;</c> macro
        /// (lowercased with hyphens replaced by underscores, matching PocketBase's convention).
        /// </summary>
        public static string Header(string headerName)
        {
            var normalized = RequireName(headerName, nameof(headerName))
                .ToLowerInvariant()
                .Replace('-', '_');
            return $"{HeadersPrefix}{normalized}";
        }

        /// <summary>Builds a <c>@request.body.&lt;field&gt;</c> macro (PocketBase v0.23+).</summary>
        public static string Body(string fieldPath) =>
            $"{BodyPrefix}{RequireName(fieldPath, nameof(fieldPath))}";

        /// <summary>Common fields on the currently authenticated record (<c>@request.auth.*</c>).</summary>
        public static class Auth
        {
            public const string Prefix = "@request.auth.";
            public const string Id = "@request.auth.id";
            public const string CollectionId = "@request.auth.collectionId";
            public const string CollectionName = "@request.auth.collectionName";
            public const string Email = "@request.auth.email";
            public const string EmailVisibility = "@request.auth.emailVisibility";
            public const string Verified = "@request.auth.verified";

            /// <summary>Builds a custom <c>@request.auth.&lt;field&gt;</c> macro.</summary>
            public static string Field(string fieldPath) =>
                $"{Prefix}{RequireName(fieldPath, nameof(fieldPath))}";
        }
    }

    // --- Cross-Collection Macros ---

    public static class Collection
    {
        public const string Prefix = "@collection.";

        /// <summary>Builds a <c>@collection.&lt;collection&gt;.&lt;field&gt;</c> macro.</summary>
        public static string Field(string collectionName, string fieldPath) =>
            $"{Prefix}{RequireName(collectionName, nameof(collectionName))}.{RequireName(fieldPath, nameof(fieldPath))}";
    }

    private static string RequireName(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Macro segment cannot be null or whitespace.", paramName);

        return value.Trim();
    }
}
