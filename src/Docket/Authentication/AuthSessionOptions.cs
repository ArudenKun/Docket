namespace Docket.Authentication;

public sealed class AuthSessionOptions
{
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(15);

    public TimeSpan RefreshWindow { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan ActivityWindow { get; set; } = TimeSpan.FromMinutes(2);

    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromSeconds(15);

    public TimeSpan InitialRefreshRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan MaxRefreshRetryDelay { get; set; } = TimeSpan.FromMinutes(5);
}
