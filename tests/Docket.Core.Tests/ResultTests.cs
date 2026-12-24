using Docket.Core.Results;

namespace Docket.Core.Tests;

public class ResultTests
{
    [Fact]
    public void Option_maps_binds_and_matches()
    {
        Option<int> some = Option.Some(21);
        Option<int> none = Option.None;

        Assert.True(some.HasValue);
        Assert.False(none.HasValue);
        Assert.Equal(42, some.Map(x => x * 2).Value);
        Assert.Equal("none", none.Match(_ => "some", () => "none"));
        Assert.Equal(43, none.Map(x => x + 1).Or(() => Option.Some(43)).Value);
        Assert.True(Option.From<string>(null).IsNone);
        int? nullable = 5;
        Assert.True(Option.From(nullable).HasValue);
        Assert.True(Option.From<int>(nullable).HasValue);
        Assert.True(Option.From<int>(null).IsNone);
        Assert.Equal(7, Option.Some(7).ToResult("missing").Value);
        Assert.Equal("missing", none.ToResult("missing").Error!.Message);
    }

    [Fact]
    public void Result_success_and_failure_paths()
    {
        var ok = Result.Success().Bind(() => Result.Success(7));
        Assert.True(ok.IsSuccess);
        Assert.Equal(7, ok.Value);

        Result<int> failed = Result<int>.Failure("bad", "Bad");
        Assert.True(failed.IsFailure);
        Assert.Equal("bad", failed.Error!.Message);
        Assert.Equal("Bad", failed.Error.Code);
        Assert.Throws<ResultException>(() => _ = failed.Value);

        Assert.True(Result<int>.Failure("no").Bind(_ => Result<int>.Success(1)).IsFailure);
        Assert.False(Result.Try(() => throw new InvalidOperationException("boom")).IsSuccess);
        Assert.True(Result<object?>.Success(null).TryGetValue(out var value));
        Assert.Null(value);

        var visited = new List<string>();
        Result.Success()
            .OnSuccess(() => visited.Add("success"))
            .OnFailure(_ => visited.Add("failure"));
        Result.Failure("x")
            .OnSuccess(() => visited.Add("bad"))
            .OnFailure(error => visited.Add(error.Message));
        Assert.Equal(["success", "x"], visited);
    }

    [Fact]
    public async Task Async_result_helpers_convert_exceptions_and_preserve_cancellation()
    {
        Assert.Equal(5, (await Result.TryAsync(async () => { await Task.Yield(); return 5; })).Value);
        Assert.True((await Result.TryAsync(async () => { await Task.Yield(); throw new InvalidOperationException(); })).IsFailure);

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await Result.TryAsync(async () =>
            {
                await Task.Yield();
                throw new OperationCanceledException();
            })
        );
    }
}
