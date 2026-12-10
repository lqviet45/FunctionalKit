using static FunctionalKit.Analyzers.Tests.AnalyzerHarness;

namespace FunctionalKit.Analyzers.Tests;

public class UncheckedValueTests
{
    private static Task<IReadOnlyList<Found>> Run(string body) => Diagnose(new UncheckedValueAnalyzer(), $$"""
        class Users
        {
            Result<int> Load() => Result<int>.Success(1);
            Optional<string> Find() => Optional<string>.Empty();
            Validation<int> Check() => Validation<int>.Success(1);

            int Run(int[] ids)
            {
        {{body}}
                return 0;
            }
        }
        """);

    [Fact]
    public async Task Reports_value_read_with_no_check()
    {
        var found = await Run("""
            var result = Load();
            var x = result.Value;
            """);
        var d = Assert.Single(found);
        Assert.Equal("FK002", d.Id);
        Assert.Equal("Value", d.Text);
        Assert.Contains("result.IsSuccess", d.Message);
    }

    [Fact]
    public async Task Reports_optional_validation_error_and_direct_calls()
    {
        var found = await Run("""
            var name = Find();
            var check = Check();
            var result = Load();
            Console.WriteLine(name.Value);
            Console.WriteLine(check.Value);
            Console.WriteLine(result.Error);
            Console.WriteLine(Load().Value);
            """);
        Assert.Equal(4, found.Count);
        Assert.Contains("name.HasValue", found[0].Message);
        Assert.Contains("check.IsValid", found[1].Message);
        Assert.Contains("check 'IsSuccess' first", found[3].Message);
    }

    [Fact]
    public async Task Accepts_the_usual_checks()
    {
        var found = await Run("""
            var a = Load();
            if (a.IsSuccess) Console.WriteLine(a.Value);

            var b = Load();
            if (b.IsFailure) return -1;
            Console.WriteLine(b.Value);

            var c = Find();
            var len = c.HasValue ? c.Value.Length : 0;

            var d = Find();
            if (d is { HasValue: true }) Console.WriteLine(d.Value);

            var e = Load();
            if (!e.IsSuccess) Console.WriteLine(e.Error);

            var ok = ids.Select(i => Load()).Where(r => r.IsSuccess).Select(r => r.Value).ToList();
            """);
        Assert.Empty(found);
    }

    [Fact]
    public async Task A_check_on_another_variable_does_not_count()
    {
        var found = await Run("""
            var a = Load();
            var b = Load();
            if (a.IsSuccess) Console.WriteLine(b.Value);
            """);
        Assert.Single(found);
    }

    [Fact]
    public async Task Ignores_nameof_and_unrelated_value_properties()
    {
        var found = await Run("""
            var n = nameof(Result<int>.Value);
            int? maybe = 3;
            var v = maybe.Value;
            """);
        Assert.Empty(found);
    }
}
