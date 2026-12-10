using static FunctionalKit.Analyzers.Tests.AnalyzerHarness;

namespace FunctionalKit.Analyzers.Tests;

public class BlockingWaitTests
{
    private const string Members = """
            Task<Result<int>> LoadAsync() => Task.FromResult(Result<int>.Success(1));
            Task<int> CountAsync() => Task.FromResult(1);
        """;

    [Fact]
    public async Task Reports_result_wait_and_getresult()
    {
        var found = await Diagnose(new BlockingWaitAnalyzer(), $$"""
            class C
            {
            {{Members}}
                void Run()
                {
                    var a = LoadAsync().Result;
                    LoadAsync().Wait();
                    var b = LoadAsync().GetAwaiter().GetResult();
                }
            }
            """);
        Assert.Equal(["LoadAsync().Result", "LoadAsync().Wait()", "LoadAsync().GetAwaiter().GetResult()"], found.Select(f => f.Text));
        Assert.All(found, f => Assert.Equal("FK003", f.Id));
    }

    [Fact]
    public async Task Ignores_tasks_of_other_types_and_awaits()
    {
        var found = await Diagnose(new BlockingWaitAnalyzer(), $$"""
            class C
            {
            {{Members}}
                async Task Run()
                {
                    var a = CountAsync().Result;
                    var b = await LoadAsync();
                }
            }
            """);
        Assert.Empty(found);
    }

    [Fact]
    public async Task Code_fix_uses_await_in_async_method()
    {
        var source = $$"""
            class C
            {
            {{Members}}
                async Task<int> Run()
                {
                    var a = LoadAsync().Result;
                    return a.OrElse(0);
                }
            }
            """;
        var fixedSource = await Fix(new BlockingWaitAnalyzer(), new UseAwaitCodeFix(), source);
        Assert.Contains("var a = await LoadAsync();", fixedSource);
    }

    [Fact]
    public async Task Code_fix_keeps_parentheses_when_needed()
    {
        var source = $$"""
            class C
            {
            {{Members}}
                async Task<bool> Run() => LoadAsync().GetAwaiter().GetResult().IsSuccess;
            }
            """;
        var fixedSource = await Fix(new BlockingWaitAnalyzer(), new UseAwaitCodeFix(), source);
        Assert.Contains("(await LoadAsync()).IsSuccess", fixedSource);
    }

    [Fact]
    public async Task No_code_fix_outside_async_code()
    {
        var source = $$"""
            class C
            {
            {{Members}}
                int Run() => LoadAsync().Result.OrElse(0);
            }
            """;
        Assert.Equal(source, await Fix(new BlockingWaitAnalyzer(), new UseAwaitCodeFix(), source));
    }
}
