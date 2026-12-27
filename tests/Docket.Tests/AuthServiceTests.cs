using System.Text.Json;
using Docket.Authentication;
using Docket.Core.PocketBase;
using Microsoft.Extensions.Logging;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;

namespace Docket.Tests;

public sealed class AuthServiceTests
{
    private const string UserCollection = PocketBaseCollections.Users;
    private const string SuperUserCollection = PocketBaseCollections.System.SuperUsers;

    [Fact]
    public async Task SignInAsync_selects_the_collection_and_returns_the_mapped_session()
    {
        foreach (var kind in new[] { AuthPrincipalKind.User, AuthPrincipalKind.SuperUser })
        {
            var collectionName = CollectionName(kind);
            var id = kind == AuthPrincipalKind.SuperUser ? "admin_1" : "user_1";
            var email = $"{id}@example.com";
            var token = Token(kind, TestTime.Origin.AddHours(1));
            string? capturedPath = null;
            var fixture = Create(
                transport =>
                    transport.Handler = (path, _, _) =>
                    {
                        capturedPath = path;
                        return Task.FromResult(
                            AuthResponseWithProfile(
                                token,
                                id,
                                collectionName,
                                email,
                                "Jane Doe",
                                "avatar.png"
                            )
                        );
                    }
            );

            var result = await fixture.Service.SignInAsync(kind, email, "secret");

            Assert.True(result.IsSuccess);
            Assert.Null(result.Failure);
            var session = Assert.IsType<AuthSession>(result.Session);
            Assert.Equal(kind, session.Kind);
            Assert.Equal(id, session.UserId);
            Assert.Equal("Jane Doe", session.Name);
            Assert.Equal(email, session.Email);
            Assert.EndsWith($"api/files/{TestJwt.GetCollectionId(collectionName)}/{id}/avatar.png", session.AvatarUrl);
            Assert.Equal($"/api/collections/{collectionName}/auth-with-password", capturedPath);
            Assert.Equal(token, fixture.Store.Token);
        }
    }

    [Fact]
    public async Task SignInAsync_preserves_existing_credential_normalization()
    {
        foreach (var kind in new[] { AuthPrincipalKind.SuperUser, AuthPrincipalKind.User })
        {
            var collectionName = CollectionName(kind);
            var token = Token(kind, TestTime.Origin.AddHours(1));
            string? capturedBody = null;
            var fixture = Create(
                transport =>
                    transport.Handler = (_, options, _) =>
                    {
                        capturedBody = JsonSerializer.Serialize(options?.Body);
                        return Task.FromResult(
                            TestJwt.AuthResponse(
                                token,
                                kind == AuthPrincipalKind.SuperUser ? "admin_1" : "user_1",
                                collectionName
                            )
                        );
                    }
            );

            await fixture.Service.SignInAsync(kind, "  user@example.com  ", "  secret pass  ");

            var bodyValues = GetBodyStringValues(capturedBody);
            Assert.Contains("user@example.com", bodyValues);
            if (kind == AuthPrincipalKind.SuperUser)
            {
                Assert.Contains("secret pass", bodyValues);
            }
            else
            {
                Assert.Contains("  secret pass  ", bodyValues);
            }
        }
    }

    [Fact]
    public async Task SignInAsync_maps_expected_failures_to_typed_reasons()
    {
        var cases = new (int Status, AuthFailureReason Reason)[]
        {
            (400, AuthFailureReason.InvalidCredentials),
            (401, AuthFailureReason.InvalidCredentials),
            (403, AuthFailureReason.InvalidCredentials),
            (0, AuthFailureReason.ServerUnavailable),
            (502, AuthFailureReason.ServerUnavailable),
            (503, AuthFailureReason.ServerUnavailable),
            (504, AuthFailureReason.ServerUnavailable),
            (404, AuthFailureReason.Unknown),
            (429, AuthFailureReason.Unknown),
            (500, AuthFailureReason.Unknown),
        };

        foreach (var (status, expectedReason) in cases)
        {
            var fixture = Create(
                transport =>
                    transport.Handler = (path, _, _) =>
                        throw new PocketBaseException(
                            "http://localhost" + path,
                            status,
                            default
                        )
            );

            var result = await fixture.Service.SignInAsync(
                AuthPrincipalKind.User,
                "user@example.com",
                "wrong"
            );

            Assert.False(result.IsSuccess);
            Assert.Null(result.Session);
            Assert.Equal(expectedReason, result.Failure);
            Assert.True(fixture.Logs.Contains("Sign in failed for User"));
        }
    }

    [Fact]
    public async Task SignInAsync_propagates_cancellation_and_unexpected_exceptions()
    {
        var cancelledFixture = Create(
            transport =>
                transport.Handler = (_, _, cancellationToken) =>
                    Task.FromCanceled<JsonElement>(cancellationToken)
        );
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelledFixture.Service.SignInAsync(
                AuthPrincipalKind.User,
                "user@example.com",
                "secret",
                cancellation.Token
            )
        );

        var unexpectedFixture = Create(
            transport =>
                transport.Handler = (_, _, _) =>
                    throw new InvalidOperationException("boom")
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            unexpectedFixture.Service.SignInAsync(
                AuthPrincipalKind.User,
                "user@example.com",
                "secret"
            )
        );
    }

    [Fact]
    public void GetCurrentSession_maps_record_profile_for_each_principal()
    {
        var fixture = Create();
        Assert.Null(fixture.Service.GetCurrentSession());

        foreach (var kind in new[] { AuthPrincipalKind.User, AuthPrincipalKind.SuperUser })
        {
            var collectionName = CollectionName(kind);
            var id = kind == AuthPrincipalKind.SuperUser ? "admin_1" : "user_1";
            var email = $"{id}@example.com";
            var record = CreateRecord(id, collectionName, email, "Jane Doe", "avatar.png");
            fixture.Store.Save(Token(kind, TestTime.Origin.AddHours(1)), record);

            var session = fixture.Service.GetCurrentSession();

            Assert.NotNull(session);
            Assert.Equal(kind, session.Kind);
            Assert.Equal(id, session.UserId);
            Assert.Equal("Jane Doe", session.Name);
            Assert.Equal(email, session.Email);
            Assert.EndsWith(
                $"api/files/{TestJwt.GetCollectionId(collectionName)}/{id}/avatar.png",
                session.AvatarUrl
            );
        }
    }

    [Fact]
    public void SignOut_clears_the_store_and_is_idempotent()
    {
        var fixture = Create(store: CreateStoreWithSession(AuthPrincipalKind.User));

        fixture.Service.SignOut();

        Assert.Equal(string.Empty, fixture.Store.Token);
        Assert.Null(fixture.Store.Record);

        fixture.Service.SignOut();

        Assert.Equal(string.Empty, fixture.Store.Token);
        Assert.Null(fixture.Store.Record);
    }

    [Fact]
    public void ClearSession_is_a_no_op_for_an_empty_store_and_clears_a_session()
    {
        var fixture = Create();

        fixture.Service.ClearSession();
        Assert.Equal(string.Empty, fixture.Store.Token);
        Assert.Null(fixture.Store.Record);

        TestJwt.SaveSession(
            fixture.Store,
            AuthPrincipalKind.User,
            TestTime.Origin.AddHours(1)
        );
        fixture.Service.ClearSession();

        Assert.Equal(string.Empty, fixture.Store.Token);
        Assert.Null(fixture.Store.Record);
    }

    [Fact]
    public void GetSessionState_and_OnSessionChanged_forward_auth_store_state()
    {
        var fixture = Create();
        var notifications = new List<AuthSessionState>();
        using var subscription = fixture.Service.OnSessionChanged(
            (token, record) => notifications.Add(new AuthSessionState(token, record))
        );

        var initial = fixture.Service.GetSessionState();
        Assert.Equal(fixture.Store.Token, initial.Token);
        Assert.Null(initial.Record);

        var record = CreateRecord("user_1", UserCollection, "user@example.com", "Jane Doe", "avatar.png");
        var token = Token(AuthPrincipalKind.User, TestTime.Origin.AddHours(1));
        fixture.Store.Save(token, record);

        var saved = fixture.Service.GetSessionState();
        Assert.Equal(token, saved.Token);
        Assert.Same(record, saved.Record);
        var notification = Assert.Single(notifications);
        Assert.Equal(token, notification.Token);
        Assert.Same(record, notification.Record);

        fixture.Store.Clear();

        var cleared = fixture.Service.GetSessionState();
        Assert.Equal(string.Empty, cleared.Token);
        Assert.Null(cleared.Record);
        Assert.Equal(2, notifications.Count);
        Assert.Equal(string.Empty, notifications[1].Token);
        Assert.Null(notifications[1].Record);
    }

    [Fact]
    public void RestoreSession_saves_the_token_and_record()
    {
        var fixture = Create();
        var record = CreateRecord("user_1", UserCollection, "user@example.com");
        var token = Token(AuthPrincipalKind.User, TestTime.Origin.AddHours(1));

        fixture.Service.RestoreSession(token, record);

        Assert.Equal(token, fixture.Store.Token);
        Assert.Same(record, fixture.Store.Record);
        var state = fixture.Service.GetSessionState();
        Assert.Equal(token, state.Token);
        Assert.Same(record, state.Record);
    }

    [Fact]
    public async Task RefreshSessionAsync_routes_to_the_matching_collection()
    {
        foreach (var kind in new[] { AuthPrincipalKind.User, AuthPrincipalKind.SuperUser })
        {
            var collectionName = CollectionName(kind);
            var store = CreateStoreWithSession(kind);
            var refreshedToken = Token(kind, TestTime.Origin.AddHours(2));
            string? capturedPath = null;
            var fixture = Create(
                transport =>
                    transport.Handler = (path, _, _) =>
                    {
                        capturedPath = path;
                        return Task.FromResult(
                            TestJwt.AuthResponse(
                                refreshedToken,
                                kind == AuthPrincipalKind.SuperUser ? "admin_1" : "user_1",
                                collectionName
                            )
                        );
                    },
                store
            );

            var token = await fixture.Service.RefreshSessionAsync(kind);

            Assert.Equal(refreshedToken, token);
            Assert.Equal($"/api/collections/{collectionName}/auth-refresh", capturedPath);
            Assert.Equal(refreshedToken, fixture.Store.Token);
        }
    }

    private static (
        AuthService Service,
        AuthStore Store,
        FakePocketBaseTransport Transport,
        TestLogCollector Logs
    ) Create(
        Action<FakePocketBaseTransport>? configureTransport = null,
        AuthStore? store = null
    )
    {
        store ??= new AuthStore();
        var transport = new FakePocketBaseTransport { AuthStore = store };
        configureTransport?.Invoke(transport);
        var client = new PocketBaseClient(
            transport,
            new PocketBaseOptions { BaseUrl = "http://localhost" }
        );
        var logs = new TestLogCollector();
        var service = new AuthService(client, logs.CreateLogger<AuthService>());
        return (service, store, transport, logs);
    }

    private static AuthStore CreateStoreWithSession(AuthPrincipalKind kind)
    {
        var store = new AuthStore();
        var collectionName = CollectionName(kind);
        store.Save(
            Token(kind, TestTime.Origin.AddHours(1)),
            CreateRecord(
                kind == AuthPrincipalKind.SuperUser ? "admin_1" : "user_1",
                collectionName,
                kind == AuthPrincipalKind.SuperUser
                    ? "admin_1@example.com"
                    : "user_1@example.com"
            )
        );
        return store;
    }

    private static string CollectionName(AuthPrincipalKind kind) =>
        kind == AuthPrincipalKind.SuperUser ? SuperUserCollection : UserCollection;

    private static string Token(AuthPrincipalKind kind, DateTimeOffset expiresAt) =>
        TestJwt.Create(expiresAt, TestJwt.GetCollectionId(CollectionName(kind)));

    private static JsonElement AuthResponseWithProfile(
        string token,
        string id,
        string collectionName,
        string email,
        string name,
        string avatar
    )
    {
        var json = JsonSerializer.Serialize(
            new
            {
                token,
                record = new
                {
                    id,
                    collectionId = TestJwt.GetCollectionId(collectionName),
                    collectionName,
                    email,
                    name,
                    avatar,
                },
            }
        );
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static RecordModel CreateRecord(
        string id,
        string collectionName,
        string email,
        string name = "",
        string avatar = ""
    )
    {
        var json = JsonSerializer.Serialize(
            new
            {
                id,
                collectionId = TestJwt.GetCollectionId(collectionName),
                collectionName,
                email,
                name,
                avatar,
            }
        );
        using var document = JsonDocument.Parse(json);
        return RecordModel.FromJson(document.RootElement.Clone())
            ?? throw new InvalidOperationException("Failed to create a test record.");
    }

    private static string[] GetBodyStringValues(string? bodyJson)
    {
        using var document = JsonDocument.Parse(bodyJson ?? "null");
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            return [];

        return document
            .RootElement.EnumerateObject()
            .Select(property =>
                property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? string.Empty
                    : property.Value.GetRawText()
            )
            .ToArray();
    }
}
