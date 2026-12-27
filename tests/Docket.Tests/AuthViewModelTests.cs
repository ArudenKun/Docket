using System.Text.Json;
using System.Windows.Input;
using Avalonia.Headless.XUnit;
using Docket.Authentication;
using Docket.Navigation.Regions;
using Docket.ViewModels;
using Docket.ViewModels.Pages;
using Docket.Views;
using Microsoft.Extensions.Logging;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;

namespace Docket.Tests;

public sealed class AuthViewModelTests
{
    [AvaloniaFact]
    public async Task Login_maps_auth_failures_to_existing_messages()
    {
        var cases = new (int Status, string ExpectedMessage)[]
        {
            (401, "Sign in failed. Please check your email address and password."),
            (503, "Unable to reach the server. Check your connection and try again."),
            (500, "Sign in failed. Please try again."),
        };

        foreach (var (status, expectedMessage) in cases)
        {
            var logs = new TestLogCollector();
            var (manager, regionProxy) = RegionManagerFactory.Create();
            var fixture = CreateAuthService(
                logs,
                transport =>
                    transport.Handler = (path, _, _) =>
                        throw new PocketBaseException(
                            "http://localhost" + path,
                            status,
                            default
                        )
            );
            using var services = new TestServices(manager, logs);
            var viewModel = new LoginViewModel(fixture.Service)
            {
                LazyServiceProvider = services.LazyServiceProvider,
                EmailAddress = "user@example.com",
                Password = "wrong",
            };

            await LoginTestHelper.InvokeLoginAsync(viewModel);

            Assert.Equal(expectedMessage, viewModel.LoginError);
            Assert.True(viewModel.HasLoginError);
            Assert.False(viewModel.LocalTaskRunner.IsBusy);
            Assert.Empty(regionProxy.Navigations);
            Assert.True(logs.Contains("Sign in failed for User"));
        }
    }

    [AvaloniaFact]
    public async Task Login_success_signs_in_through_auth_service_and_navigates_to_main()
    {
        var logs = new TestLogCollector();
        var (manager, regionProxy) = RegionManagerFactory.Create();
        var token = TestJwt.Create(
            TestTime.Origin.AddHours(1),
            TestJwt.GetCollectionId("users")
        );
        var fixture = CreateAuthService(
            logs,
            transport =>
                transport.Handler = (_, _, _) =>
                {
                    var json = JsonSerializer.Serialize(
                        new
                        {
                            token,
                            record = new
                            {
                                id = "user_1",
                                collectionId = TestJwt.GetCollectionId("users"),
                                collectionName = "users",
                                email = "user@example.com",
                                name = "Jane",
                                avatar = "avatar.png",
                            },
                        }
                    );
                    using var document = JsonDocument.Parse(json);
                    return Task.FromResult(document.RootElement.Clone());
                }
        );
        using var services = new TestServices(manager, logs);
        var viewModel = new LoginViewModel(fixture.Service)
        {
            LazyServiceProvider = services.LazyServiceProvider,
            EmailAddress = " user@example.com ",
            Password = "secret",
        };

        await LoginTestHelper.InvokeLoginAsync(viewModel);

        Assert.Null(viewModel.LoginError);
        Assert.False(viewModel.LocalTaskRunner.IsBusy);
        Assert.Equal(token, fixture.Store.Token);
        Assert.Equal([typeof(MainView).GetViewId().Value], regionProxy.Navigations);
    }

    [AvaloniaFact]
    public void Home_page_sign_out_command_clears_the_session_through_auth_service()
    {
        var logs = new TestLogCollector();
        var (manager, _) = RegionManagerFactory.Create();
        var store = new AuthStore();
        TestJwt.SaveSession(store, AuthPrincipalKind.User, TestTime.Origin.AddHours(1));
        var fixture = CreateAuthService(logs, store: store);
        using var services = new TestServices(manager, logs);
        var viewModel = new HomePageViewModel(fixture.Service)
        {
            LazyServiceProvider = services.LazyServiceProvider,
        };

        ((ICommand)viewModel.SignOutCommand).Execute(null);

        Assert.Equal(string.Empty, store.Token);
        Assert.Null(store.Record);
    }

    private static (
        AuthService Service,
        AuthStore Store,
        FakePocketBaseTransport Transport,
        TestLogCollector Logs
    ) CreateAuthService(
        TestLogCollector logs,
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
        var service = new AuthService(client, logs.CreateLogger<AuthService>());
        return (service, store, transport, logs);
    }
}
