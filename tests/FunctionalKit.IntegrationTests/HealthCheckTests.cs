using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FunctionalKit.IntegrationTests;

[Collection(RedisCollection.Name)]
public class RedisHealthCheckTests(RedisFixture redis)
{
    [Fact]
    public async Task Redis_health_check_is_healthy_against_a_real_server()
    {
        using var host = TestHost.Create(new Dictionary<string, string?> { ["ConnectionStrings:Redis"] = redis.ConnectionString });

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, report.Entries["redis"].Status);
    }

    [Fact]
    public async Task Redis_url_form_works_end_to_end()
    {
        using var host = TestHost.Create(new Dictionary<string, string?> { ["ConnectionStrings:Redis"] = "redis://" + redis.ConnectionString + "/0" });

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, report.Entries["redis"].Status);
    }
}

[Collection(RabbitMqCollection.Name)]
public class RabbitMqHealthCheckTests(RabbitMqFixture rabbit)
{
    [Fact]
    public async Task RabbitMq_health_check_is_healthy_against_a_real_server()
    {
        using var host = TestHost.Create(new Dictionary<string, string?> { ["ConnectionStrings:RabbitMQ"] = rabbit.ConnectionString });

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, report.Entries["rabbitmq"].Status);
    }
}
