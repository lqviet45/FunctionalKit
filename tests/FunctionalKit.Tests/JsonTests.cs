using System.Text.Json;
using FunctionalKit.Core;

namespace FunctionalKit.Tests;

public class JsonTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Result_round_trips()
    {
        var ok = Result<int>.Success(5);
        var failed = Result<int>.Failure("nope");

        Assert.Equal("""{"isSuccess":true,"value":5}""", JsonSerializer.Serialize(ok, Web));
        Assert.Equal(ok, JsonSerializer.Deserialize<Result<int>>(JsonSerializer.Serialize(ok, Web), Web));
        Assert.Equal(failed, JsonSerializer.Deserialize<Result<int>>(JsonSerializer.Serialize(failed, Web), Web));

        var typed = Result<string, int>.Failure(404);
        Assert.Equal(typed, JsonSerializer.Deserialize<Result<string, int>>(JsonSerializer.Serialize(typed)));
    }

    [Fact]
    public void Optional_is_the_value_or_null()
    {
        Assert.Equal("\"a\"", JsonSerializer.Serialize(Optional<string>.Of("a")));
        Assert.Equal("null", JsonSerializer.Serialize(Optional<string>.Empty()));
        Assert.True(JsonSerializer.Deserialize<Optional<string>>("null").IsEmpty);
        Assert.Equal(3, JsonSerializer.Deserialize<Optional<int>>("3").Value);
    }
}
