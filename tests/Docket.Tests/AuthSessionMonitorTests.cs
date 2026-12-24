// using Avalonia.Headless.XUnit;
// using Docket.Authentication;
// using Docket.Core.PocketBase;
// using Microsoft.Extensions.Time.Testing;
// using PocketBase.SDK;
// using PocketBase.SDK.Abstractions;
//
// namespace Docket.Tests;
//
// public class AuthSessionMonitorTests
// {
//     private static string CollectionName(AuthPrincipalKind kind) =>
//         kind == AuthPrincipalKind.SuperUser
//             ? PocketBaseCollections.System.SuperUsers
//             : PocketBaseCollections.Users;
//
//     private static string RefreshPath(AuthPrincipalKind kind) =>
//         $"/api/collections/{CollectionName(kind)}/auth-refresh";
//
//     private static string Token(AuthPrincipalKind kind, DateTimeOffset expiresAt)
//     {
//         var collectionName = CollectionName(kind);
//         return TestJwt.Create(
//             expiresAt,
//             TestJwt.GetCollectionId(collectionName),
//             type: "auth"
//         );
//     }
//
//     private static void SaveSession(
//         AuthStore store,
//         AuthPrincipalKind kind,
//         DateTimeOffset expiresAt,
//         string? id = null
//     )
//     {
//         id ??= kind == AuthPrincipalKind.SuperUser ? "admin1" : "user1";
//         store.Save(Token(kind, expiresAt), TestJwt.CreateRecord(id, CollectionName(kind)));
//     }
//
//     private static void Advance(FakeTimeProvider clock, TimeSpan amount)
//     {
//         clock.Advance(amount);
//         TestWait.Pump();
//     }
//
//     [Fact]
//     public void Auth_session_defaults_match_expected_windows()
//     {
//         var options = new AuthSessionOptions();
//
//         Assert.Equal(TimeSpan.FromMinutes(15), options.IdleTimeout);
//         Assert.Equal(TimeSpan.FromMinutes(5), options.RefreshWindow);
//         Assert.Equal(TimeSpan.FromMinutes(2), options.ActivityWindow);
//     }
//
//     [AvaloniaFact]
//     public void Startup_seeds_valid_session_before_start_and_cleans_stale_state_without_redirect()
//     {
//         foreach (var kind in new[] { AuthPrincipalKind.SuperUser, AuthPrincipalKind.User })
//         {
//             var clock = TestTime.CreateClock();
//             var store = new AuthStore();
//             SaveSession(store, kind, clock.GetUtcNow().AddHours(1));
//             var env = AuthTestEnvironment.Create(store, clock: clock);
//
//             Assert.True(env.Monitor.IsAuthenticated);
//
//             TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//             Assert.True(env.Monitor.IsAuthenticated);
//             env.StopAndDispose();
//         }
//
//         foreach (var staleToken in new[]
//         {
//             Token(AuthPrincipalKind.SuperUser, TestTime.Origin.AddMinutes(-1)),
//             "not-a-jwt",
//         })
//         {
//             var store = new AuthStore();
//             store.Save(
//                 staleToken,
//                 TestJwt.CreateRecord("admin1", PocketBaseCollections.System.SuperUsers)
//             );
//             var env = AuthTestEnvironment.Create(store, clock: TestTime.CreateClock());
//
//             Assert.False(env.Monitor.IsAuthenticated);
//
//             TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//             TestWait.WaitUntil(
//                 () => store.Token.Length == 0 && store.Record is null,
//                 "stale auth state cleared"
//             );
//             TestWait.WaitTime(80);
//
//             Assert.False(env.Monitor.IsAuthenticated);
//             Assert.Equal(0, env.RegionProxy.NavigateCount);
//             env.StopAndDispose();
//         }
//     }
//
//     [AvaloniaFact]
//     public void Proactive_refresh_updates_store_and_monitor_for_both_principals()
//     {
//         foreach (var kind in new[] { AuthPrincipalKind.SuperUser, AuthPrincipalKind.User })
//         {
//             var clock = TestTime.CreateClock();
//             var store = new AuthStore();
//             SaveSession(store, kind, clock.GetUtcNow().AddMinutes(4));
//             var refreshedToken = Token(kind, clock.GetUtcNow().AddHours(1));
//             var env = AuthTestEnvironment.Create(
//                 store,
//                 transport =>
//                 {
//                     transport.Handler = (path, _, _) =>
//                     {
//                         Assert.Equal(RefreshPath(kind), path);
//                         return Task.FromResult(
//                             TestJwt.AuthResponse(
//                                 refreshedToken,
//                                 kind == AuthPrincipalKind.SuperUser ? "admin1" : "user1",
//                                 CollectionName(kind)
//                             )
//                         );
//                     };
//                 },
//                 MonitorOptions.Create(
//                     checkInterval: TimeSpan.FromMinutes(1),
//                     refreshWindow: TimeSpan.FromMinutes(5),
//                     activityWindow: TimeSpan.FromMinutes(2),
//                     idle: TimeSpan.FromMinutes(15)
//                 ),
//                 clock
//             );
//
//             Assert.True(env.Monitor.IsAuthenticated);
//             TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//
//             Advance(clock, TimeSpan.FromMinutes(1));
//             TestWait.WaitUntil(
//                 () => env.Transport.CallCount == 1 && store.Token == refreshedToken,
//                 $"{kind} refresh completed"
//             );
//             TestWait.WaitTime(60);
//
//             Assert.True(env.Monitor.IsAuthenticated);
//             Assert.Equal(1, env.Transport.CallCount);
//             Assert.True(
//                 env.Logs.Contains(
//                     $"Refreshed {kind} authentication token successfully"
//                 )
//             );
//             Assert.False(env.Logs.Contains(refreshedToken));
//             env.StopAndDispose();
//         }
//     }
//
//     [AvaloniaFact]
//     public void Refresh_waits_for_recent_activity_and_runs_again_after_touch()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(7));
//         var refreshedToken = Token(AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddHours(1));
//         var env = AuthTestEnvironment.Create(
//             store,
//             transport =>
//             {
//                 transport.Handler = (path, _, _) =>
//                 {
//                     Assert.Equal(RefreshPath(AuthPrincipalKind.SuperUser), path);
//                     return Task.FromResult(
//                         TestJwt.AuthResponse(refreshedToken, "admin1", CollectionName(AuthPrincipalKind.SuperUser))
//                     );
//                 };
//             },
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 refreshWindow: TimeSpan.FromMinutes(5),
//                 activityWindow: TimeSpan.FromSeconds(90),
//                 idle: TimeSpan.FromMinutes(15)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitTime(80);
//         Assert.Equal(0, env.Transport.CallCount);
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitTime(100);
//         Assert.Equal(0, env.Transport.CallCount);
//         Assert.True(env.Monitor.IsAuthenticated);
//         Assert.True(
//             env.Logs.Contains(
//                 "Skipping SuperUser authentication refresh because there has been no recent user activity"
//             )
//         );
//
//         env.Activity.Touch();
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(
//             () => env.Transport.CallCount == 1 && store.Token == refreshedToken,
//             "refresh after recent activity"
//         );
//         TestWait.WaitTime(60);
//         Assert.Equal(1, env.Transport.CallCount);
//         Assert.True(env.Monitor.IsAuthenticated);
//         env.StopAndDispose();
//     }
//
//     [AvaloniaFact]
//     public void Transient_refresh_failures_retry_with_capped_exponential_backoff()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(45));
//         var env = AuthTestEnvironment.Create(
//             store,
//             transport =>
//             {
//                 transport.Handler = (path, _, _) =>
//                 {
//                     Assert.Equal(RefreshPath(AuthPrincipalKind.SuperUser), path);
//                     throw new PocketBaseException("http://localhost" + path, 500, default);
//                 };
//             },
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 retry: TimeSpan.FromMinutes(1),
//                 maxRetry: TimeSpan.FromMinutes(3),
//                 refreshWindow: TimeSpan.FromHours(1),
//                 activityWindow: TimeSpan.FromHours(1),
//                 idle: TimeSpan.FromHours(4)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(() => env.Transport.CallCount == 1, "first retry attempt");
//         Assert.True(env.Monitor.IsAuthenticated);
//         Assert.Equal(store.Token, Token(AuthPrincipalKind.SuperUser, TestTime.Origin.AddMinutes(45)));
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(() => env.Transport.CallCount == 2, "second retry attempt");
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitTime(80);
//         Assert.Equal(2, env.Transport.CallCount);
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(() => env.Transport.CallCount == 3, "third retry attempt");
//
//         Advance(clock, TimeSpan.FromMinutes(2));
//         TestWait.WaitTime(80);
//         Assert.Equal(3, env.Transport.CallCount);
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(() => env.Transport.CallCount == 4, "capped retry attempt");
//
//         Advance(clock, TimeSpan.FromMinutes(2));
//         TestWait.WaitTime(80);
//         Assert.Equal(4, env.Transport.CallCount);
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(() => env.Transport.CallCount == 5, "retry after capped delay");
//
//         Assert.True(env.Monitor.IsAuthenticated);
//         Assert.True(env.Logs.Contains("Scheduling next SuperUser authentication refresh attempt"));
//         env.StopAndDispose();
//     }
//
//     [AvaloniaFact]
//     public void Fatal_refresh_failures_end_session_once_and_do_not_retry()
//     {
//         foreach (var status in new[] { 401, 403, 404 })
//         {
//             var clock = TestTime.CreateClock();
//             var store = new AuthStore();
//             SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(4));
//             var originalToken = store.Token;
//             var env = AuthTestEnvironment.Create(
//                 store,
//                 transport =>
//                 {
//                     transport.Handler = (path, _, _) =>
//                     {
//                         Assert.Equal(RefreshPath(AuthPrincipalKind.SuperUser), path);
//                         if (status == 401)
//                             store.Clear();
//                         throw new PocketBaseException("http://localhost" + path, status, default);
//                     };
//                 },
//                 MonitorOptions.Create(
//                     checkInterval: TimeSpan.FromMinutes(1),
//                     refreshWindow: TimeSpan.FromMinutes(5),
//                     activityWindow: TimeSpan.FromMinutes(2),
//                     idle: TimeSpan.FromMinutes(15)
//                 ),
//                 clock
//             );
//
//             TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//             Advance(clock, TimeSpan.FromMinutes(1));
//
//             TestWait.WaitUntil(
//                 () =>
//                     !env.Monitor.IsAuthenticated
//                     && store.Token.Length == 0
//                     && store.Record is null
//                     && env.RegionProxy.NavigateCount >= 1,
//                 $"fatal status {status} ends session"
//             );
//             TestWait.WaitTime(150);
//
//             Assert.Equal(1, env.Transport.CallCount);
//             Assert.Equal(1, env.RegionProxy.NavigateCount);
//             Assert.False(env.Logs.Contains(originalToken));
//             Assert.True(
//                 env.Logs.Contains($"Authentication refresh for SuperUser was rejected (status {status})")
//                     || env.Logs.Contains(
//                         "Authentication refresh for SuperUser was canceled because the auth state changed"
//                     )
//             );
//             env.StopAndDispose();
//         }
//     }
//
//     [AvaloniaFact]
//     public void Idle_timeout_signs_out_and_activity_extends_the_session()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddHours(2));
//         var env = AuthTestEnvironment.Create(
//             store,
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 refreshWindow: TimeSpan.FromMinutes(5),
//                 activityWindow: TimeSpan.FromMinutes(2),
//                 idle: TimeSpan.FromMinutes(15)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//
//         Advance(clock, TimeSpan.FromMinutes(10));
//         TestWait.WaitTime(80);
//         Assert.True(env.Monitor.IsAuthenticated);
//
//         env.Activity.Touch();
//         Advance(clock, TimeSpan.FromMinutes(5));
//         TestWait.WaitTime(80);
//         Assert.True(env.Monitor.IsAuthenticated);
//         Assert.Equal(0, env.RegionProxy.NavigateCount);
//
//         Advance(clock, TimeSpan.FromMinutes(10));
//         TestWait.WaitUntil(
//             () =>
//                 !env.Monitor.IsAuthenticated
//                 && store.Token.Length == 0
//                 && env.RegionProxy.NavigateCount >= 1,
//             "idle timeout logout"
//         );
//         TestWait.WaitTime(150);
//
//         Assert.Equal(1, env.RegionProxy.NavigateCount);
//         Assert.Equal(0, env.Transport.CallCount);
//         Assert.True(env.Logs.Contains("You were signed out due to inactivity."));
//         env.StopAndDispose();
//     }
//
//     [AvaloniaFact]
//     public void Expired_token_signs_out_without_refreshing_when_activity_is_stale()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(2));
//         var env = AuthTestEnvironment.Create(
//             store,
//             transport =>
//             {
//                 transport.Handler = (_, _, _) =>
//                     throw new InvalidOperationException("Refresh must not run");
//             },
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 refreshWindow: TimeSpan.FromMinutes(5),
//                 activityWindow: TimeSpan.FromSeconds(30),
//                 idle: TimeSpan.FromMinutes(15)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitTime(80);
//         Assert.Equal(0, env.Transport.CallCount);
//         Assert.True(env.Monitor.IsAuthenticated);
//
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(
//             () =>
//                 !env.Monitor.IsAuthenticated
//                 && store.Token.Length == 0
//                 && env.RegionProxy.NavigateCount >= 1,
//             "expired token logout"
//         );
//         TestWait.WaitTime(150);
//
//         Assert.Equal(0, env.Transport.CallCount);
//         Assert.Equal(1, env.RegionProxy.NavigateCount);
//         Assert.True(env.Logs.Contains("Your session has expired. Please sign in again."));
//         env.StopAndDispose();
//     }
//
//     [AvaloniaFact]
//     public void External_store_clear_signs_out_and_redirects_once()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddHours(1));
//         var env = AuthTestEnvironment.Create(
//             store,
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 idle: TimeSpan.FromMinutes(15)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//         Assert.True(env.Monitor.IsAuthenticated);
//
//         store.Clear();
//         TestWait.WaitUntil(
//             () => !env.Monitor.IsAuthenticated && env.RegionProxy.NavigateCount >= 1,
//             "external clear redirect"
//         );
//         TestWait.WaitTime(150);
//
//         Assert.Equal(1, env.RegionProxy.NavigateCount);
//         Assert.True(env.Logs.Contains("Redirecting to the login view after an external logout"));
//         env.StopAndDispose();
//     }
//
//     [AvaloniaFact]
//     public void Late_refresh_save_after_external_clear_is_rejected_with_single_redirect()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(4));
//         var completion = new TaskCompletionSource<System.Text.Json.JsonElement>(
//             TaskCreationOptions.RunContinuationsAsynchronously
//         );
//         var env = AuthTestEnvironment.Create(
//             store,
//             transport =>
//             {
//                 transport.Handler = (path, _, _) =>
//                 {
//                     Assert.Equal(RefreshPath(AuthPrincipalKind.SuperUser), path);
//                     return completion.Task;
//                 };
//             },
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 refreshWindow: TimeSpan.FromMinutes(5),
//                 activityWindow: TimeSpan.FromMinutes(2),
//                 idle: TimeSpan.FromMinutes(15)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(() => env.Transport.CallCount == 1, "refresh request started");
//
//         store.Clear();
//         TestWait.WaitUntil(
//             () => !env.Monitor.IsAuthenticated && store.Token.Length == 0,
//             "store cleared while refreshing"
//         );
//
//         var lateToken = Token(AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddHours(1));
//         completion.SetResult(
//             TestJwt.AuthResponse(lateToken, "admin1", CollectionName(AuthPrincipalKind.SuperUser))
//         );
//
//         TestWait.WaitUntil(
//             () =>
//                 env.RegionProxy.NavigateCount >= 1
//                 && store.Token.Length == 0
//                 && store.Record is null,
//             "late refresh rejected"
//         );
//         TestWait.WaitTime(150);
//
//         Assert.False(env.Monitor.IsAuthenticated);
//         Assert.Equal(1, env.RegionProxy.NavigateCount);
//         Assert.False(env.Logs.Contains(lateToken));
//         env.StopAndDispose();
//     }
//
//     [AvaloniaFact]
//     public void New_login_during_refresh_survives_late_refresh_save_without_redirect()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(4));
//         var completion = new TaskCompletionSource<System.Text.Json.JsonElement>(
//             TaskCreationOptions.RunContinuationsAsynchronously
//         );
//         var env = AuthTestEnvironment.Create(
//             store,
//             transport =>
//             {
//                 transport.Handler = (path, _, _) =>
//                 {
//                     Assert.Equal(RefreshPath(AuthPrincipalKind.SuperUser), path);
//                     return completion.Task;
//                 };
//             },
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 refreshWindow: TimeSpan.FromMinutes(5),
//                 activityWindow: TimeSpan.FromMinutes(2),
//                 idle: TimeSpan.FromMinutes(15)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(() => env.Transport.CallCount == 1, "refresh request started");
//
//         store.Clear();
//         TestWait.WaitUntil(() => !env.Monitor.IsAuthenticated, "store cleared");
//
//         var newerToken = Token(AuthPrincipalKind.User, clock.GetUtcNow().AddHours(2));
//         var newerRecord = TestJwt.CreateRecord("user9", CollectionName(AuthPrincipalKind.User));
//         store.Save(newerToken, newerRecord);
//         Assert.True(env.Monitor.IsAuthenticated);
//
//         var staleToken = Token(AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddHours(1));
//         completion.SetResult(
//             TestJwt.AuthResponse(staleToken, "admin1", CollectionName(AuthPrincipalKind.SuperUser))
//         );
//         TestWait.WaitTime(200);
//
//         Assert.True(env.Monitor.IsAuthenticated);
//         Assert.Equal(newerToken, store.Token);
//         Assert.Same(newerRecord, store.Record);
//         Assert.Equal(0, env.RegionProxy.NavigateCount);
//         Assert.False(env.Logs.Contains(newerToken));
//         Assert.False(env.Logs.Contains(staleToken));
//         env.StopAndDispose();
//     }
//
//     [AvaloniaFact]
//     public void Invalid_refresh_result_ends_session_and_clears_store()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(4));
//         var expiredToken = Token(AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(-1));
//         var env = AuthTestEnvironment.Create(
//             store,
//             transport =>
//             {
//                 transport.Handler = (path, _, _) =>
//                 {
//                     Assert.Equal(RefreshPath(AuthPrincipalKind.SuperUser), path);
//                     return Task.FromResult(
//                         TestJwt.AuthResponse(
//                             expiredToken,
//                             "admin1",
//                             CollectionName(AuthPrincipalKind.SuperUser)
//                         )
//                     );
//                 };
//             },
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 refreshWindow: TimeSpan.FromMinutes(5),
//                 activityWindow: TimeSpan.FromMinutes(2),
//                 idle: TimeSpan.FromMinutes(15)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//         Advance(clock, TimeSpan.FromMinutes(1));
//
//         TestWait.WaitUntil(
//             () =>
//                 env.Transport.CallCount == 1
//                 && !env.Monitor.IsAuthenticated
//                 && store.Token.Length == 0
//                 && env.RegionProxy.NavigateCount >= 1,
//             "invalid refresh result ends session"
//         );
//         TestWait.WaitTime(150);
//
//         Assert.Equal(1, env.RegionProxy.NavigateCount);
//         Assert.False(env.Logs.Contains(expiredToken));
//         env.StopAndDispose();
//     }
//
//     [AvaloniaFact]
//     public void Stopping_monitor_cancels_inflight_refresh_without_redirect_or_clearing_store()
//     {
//         var clock = TestTime.CreateClock();
//         var store = new AuthStore();
//         SaveSession(store, AuthPrincipalKind.SuperUser, clock.GetUtcNow().AddMinutes(4));
//         var originalToken = store.Token;
//         var started = new TaskCompletionSource(
//             TaskCreationOptions.RunContinuationsAsynchronously
//         );
//         var env = AuthTestEnvironment.Create(
//             store,
//             transport =>
//             {
//                 transport.Handler = async (path, _, cancellationToken) =>
//                 {
//                     Assert.Equal(RefreshPath(AuthPrincipalKind.SuperUser), path);
//                     started.TrySetResult();
//                     await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
//                     return default;
//                 };
//             },
//             MonitorOptions.Create(
//                 checkInterval: TimeSpan.FromMinutes(1),
//                 refreshWindow: TimeSpan.FromMinutes(5),
//                 activityWindow: TimeSpan.FromMinutes(2),
//                 idle: TimeSpan.FromMinutes(15)
//             ),
//             clock
//         );
//
//         TestWait.WaitTask(env.Monitor.StartAsync(CancellationToken.None), "monitor start");
//         Advance(clock, TimeSpan.FromMinutes(1));
//         TestWait.WaitUntil(() => started.Task.IsCompleted, "refresh request started");
//
//         TestWait.WaitTask(env.Monitor.StopAsync(CancellationToken.None), "monitor stop");
//         TestWait.WaitTime(80);
//
//         Assert.Equal(originalToken, store.Token);
//         Assert.Equal(0, env.RegionProxy.NavigateCount);
//         env.Monitor.Dispose();
//     }
// }
