using Avalonia.Headless.XUnit;
using Microsoft.Extensions.Time.Testing;

namespace Docket.Tests;

public class SanityTests
{
    [Fact]
    public void Fake_clock_advances()
    {
        var clock = new FakeTimeProvider();
        var start = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(start.AddSeconds(1), clock.GetUtcNow());
    }

    [AvaloniaFact]
    public void Avalonia_headless_runs()
    {
        Assert.True(Avalonia.Threading.Dispatcher.UIThread.CheckAccess());
    }
}
