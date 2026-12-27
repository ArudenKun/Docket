namespace Docket.Tasks;

public enum BusyMode
{
    /// <summary>Cancels any in-flight busy operation and replaces it (e.g., search/filter).</summary>
    CancelPrevious,

    /// <summary>Ignores the call if another busy operation is already running (e.g., double-click protection).</summary>
    IgnoreIfBusy,

    /// <summary>Runs operations in parallel and keeps busy state until all finish.</summary>
    Concurrent,
}
