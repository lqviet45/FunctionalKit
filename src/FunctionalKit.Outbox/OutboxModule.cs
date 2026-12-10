using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.Outbox;
using Microsoft.Extensions.DependencyInjection;

[assembly: FunctionalKitModule(typeof(OutboxModule))]
[assembly: FunctionalKit.Configuration.FunctionalKitSettingsSection("Outbox", typeof(OutboxOptions))]

namespace FunctionalKit.Outbox;

/// <summary>
/// Turns on the outbox and inbox when the package is installed and the queue is on. The DbContext and the
/// transport are found when the application starts.
/// </summary>
public sealed class OutboxModule : IFunctionalKitModule
{
    public string Name => "outbox";

    public string? SectionName => "Outbox";

    public Type? OptionsType => typeof(OutboxOptions);

    public IEnumerable<string> Validate(FunctionalKitModuleContext context)
    {
        var options = context.GetOptions<OutboxOptions>();
        if (!options.Enabled)
            yield break;

        if (options.BatchSize < 1)
            yield return Fix("BatchSize", options.BatchSize, "at least 1", "100");
        if (options.MaxAttempts < 1)
            yield return Fix("MaxAttempts", options.MaxAttempts, "at least 1", "10");
        foreach (var (name, value, example) in new[]
                 {
                     ("PollingInterval", options.PollingInterval, "00:00:01"),
                     ("LockTimeout", options.LockTimeout, "00:00:30"),
                     ("Retention", options.Retention, "7.00:00:00"),
                     ("CleanupInterval", options.CleanupInterval, "01:00:00"),
                     ("MaxPendingAge", options.MaxPendingAge, "00:05:00")
                 })
            if (value <= TimeSpan.Zero)
                yield return Fix(name, value, "greater than zero", example);
        if (options.RetryDelay < TimeSpan.Zero)
            yield return Fix("RetryDelay", options.RetryDelay, "zero or more", "00:00:05");
    }

    public string? Register(FunctionalKitModuleContext context)
    {
        var options = context.GetOptions<OutboxOptions>();
        if (!options.Enabled || !context.Options.EnableQueue)
            return null;

        context.Services.AddSingleton(options);
        context.Services.AddFunctionalKitOutbox();
        context.AddHealthCheck("outbox", sp => ActivatorUtilities.CreateInstance<OutboxHealthCheck>(sp), "outbox", "database");
        context.AddTracingSources(OutboxDispatcher.DiagnosticsName);
        context.AddMeters(OutboxDispatcher.DiagnosticsName);

        return (options.DbContext ?? "DbContext found at startup") + (options.Inbox ? ", inbox on" : ", inbox off");
    }

    private static string Fix(string name, object value, string rule, string example) =>
        $"FunctionalKit:Outbox:{name} is {value}, but it must be {rule}.\n" +
        FunctionalKitConfigurationMessages.SettingFix($"FunctionalKit:Outbox:{name}", example);
}
