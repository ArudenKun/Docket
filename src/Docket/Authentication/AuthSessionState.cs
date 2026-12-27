using PocketBase.SDK.Abstractions;

namespace Docket.Authentication;

public sealed record AuthSessionState(string Token, RecordModel? Record);
