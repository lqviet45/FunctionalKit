using static FunctionalKit.Analyzers.Tests.AnalyzerHarness;

namespace FunctionalKit.Analyzers.Tests;

public class IgnoredResultTests
{
    private static Task<IReadOnlyList<Found>> Run(string body) => Diagnose(new IgnoredResultAnalyzer(), $$"""
        class Users
        {
            Result<int> Save(string name) => Result<int>.Success(1);
            Task<Result<int>> SaveAsync(string name) => Task.FromResult(Save(name));
            Optional<int> Find(int id) => Optional<int>.Empty();

            async Task Run()
            {
        {{body}}
            }
        }
        """);

    [Fact]
    public async Task Reports_ignored_result()
    {
        var found = await Run("""Save("a");""");
        var d = Assert.Single(found);
        Assert.Equal("FK001", d.Id);
        Assert.Equal("""Save("a")""", d.Text);
        Assert.Contains("Result", d.Message);
    }

    [Fact]
    public async Task Reports_ignored_optional_and_awaited_result()
    {
        var found = await Run("""
            Find(1);
            await SaveAsync("a");
            await SaveAsync("b").ConfigureAwait(false);
            """);
        Assert.Equal(3, found.Count);
        Assert.All(found, d => Assert.Equal("FK001", d.Id));
    }

    [Fact]
    public async Task Reports_task_of_result_not_awaited()
    {
        var found = await Run("""_ = 0; SaveAsync("a");""");
        Assert.Contains("Task<Result>", Assert.Single(found).Message);
    }

    [Fact]
    public async Task Ignores_used_results_and_explicit_discards()
    {
        var found = await Run("""
            var id = Save("a");
            _ = Save("b");
            if (Save("c").IsSuccess) { }
            var r = await SaveAsync("d");
            """);
        Assert.Empty(found);
    }

    [Fact]
    public async Task Ignores_side_effect_methods_that_return_the_same_value_for_chaining()
    {
        var found = await Run("""
            Save("a").Match(v => Console.WriteLine(v), e => Console.WriteLine(e));
            Save("b").OnSuccess(v => Console.WriteLine(v)).OnFailure(e => Console.WriteLine(e));
            Find(1).IfPresent(v => Console.WriteLine(v));
            """);
        Assert.Empty(found);
    }

    [Fact]
    public async Task Ignores_projects_without_functionalkit_types_in_use()
    {
        var found = await Run("""Console.WriteLine("hi");""");
        Assert.Empty(found);
    }

    [Fact]
    public async Task Code_fix_discards_explicitly()
    {
        var source = """
            class C
            {
                Result<int> Save() => Result<int>.Success(1);
                void Run()
                {
                    Save();
                }
            }
            """;
        var fixedSource = await Fix(new IgnoredResultAnalyzer(), new DiscardResultCodeFix(), source);
        Assert.Contains("_ = Save();", fixedSource);
    }
}
