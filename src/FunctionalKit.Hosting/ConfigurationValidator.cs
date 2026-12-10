using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using FunctionalKit.Extensions;
using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;
using StackExchange.Redis;

namespace FunctionalKit.Hosting;

/// <summary>
/// Checks the <c>FunctionalKit</c> section and the connection strings <c>AddFunctionalKit()</c> uses, and
/// describes each problem with the setting, what is wrong and how to fix it.
/// </summary>
internal static class ConfigurationValidator
{
    private const string Root = FunctionalKitHostingOptions.SectionName;

    /// <summary>
    /// Problems in the raw <c>FunctionalKit</c> section that binding would hide: unknown keys (usually typos,
    /// which the binder silently ignores) and values that cannot be converted.
    /// </summary>
    public static List<string> CheckSection(IConfiguration configuration, IReadOnlyList<IFunctionalKitModule> modules)
    {
        var problems = new List<string>();
        var moduleSections = modules
            .Where(m => m.SectionName is not null && m.OptionsType is not null)
            .ToDictionary(m => m.SectionName!, m => m.OptionsType!, StringComparer.OrdinalIgnoreCase);
        CheckSection(configuration.GetSection(Root), typeof(FunctionalKitHostingOptions), problems, moduleSections);
        return problems;
    }

    private static void CheckSection(IConfigurationSection section, Type type, List<string> problems,
        IReadOnlyDictionary<string, Type>? extraSections = null)
    {
        if (DictionaryValueType(type) is { } valueType)
        {
            // Any key is allowed (for example integration names); each value is checked against its type.
            foreach (var entry in section.GetChildren())
            {
                var entryHasChildren = entry.GetChildren().Any();
                if (IsScalar(valueType))
                {
                    if (entryHasChildren)
                        problems.Add($"{entry.Path} must be a single value, not a section.\n" + Fix(entry.Path, valueType));
                    else if (entry.Value is { } value && !CanConvert(value, valueType))
                        problems.Add($"{entry.Path} = \"{value}\" is not {Describe(valueType)}.\n" + Fix(entry.Path, valueType));
                }
                else if (entryHasChildren)
                {
                    CheckSection(entry, valueType, problems);
                }
            }

            return;
        }

        var properties = BindableProperties(type);
        foreach (var child in section.GetChildren())
        {
            Type propertyType;
            if (properties.TryGetValue(child.Key, out var property))
            {
                propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            }
            else if (extraSections is not null && extraSections.TryGetValue(child.Key, out var moduleType))
            {
                propertyType = moduleType;
            }
            else
            {
                var validKeys = properties.Values.Select(p => p.Name).Concat(extraSections?.Keys ?? []).ToList();
                var message = UnknownKey(child.Path, validKeys);
                if (extraSections is not null && ModuleCatalog.PackageForSection(child.Key) is { } package)
                    message = $"{child.Path} is read by the {package} package, which is not installed.\n" +
                              $"Fix: dotnet add package {package}";
                problems.Add(message);
                continue;
            }

            var hasChildren = child.GetChildren().Any();
            if (IsScalar(propertyType))
            {
                if (hasChildren)
                    problems.Add($"{child.Path} must be a single value, not a section.\n" +
                                 Fix(child.Path, propertyType));
                else if (child.Value is { } value && !CanConvert(value, propertyType))
                    problems.Add($"{child.Path} = \"{value}\" is not {Describe(propertyType)}.\n" +
                                 Fix(child.Path, propertyType));
            }
            else if (hasChildren)
            {
                CheckSection(child, propertyType, problems);
            }
            else if (!string.IsNullOrEmpty(child.Value))
            {
                problems.Add($"{child.Path} is a section with its own settings ({string.Join(", ", BindableProperties(propertyType).Values.Select(p => p.Name))}), " +
                             $"so it cannot be set to \"{child.Value}\".\n" +
                             $"Fix: set one of its settings instead, for example {Env(child.Path + ":" + BindableProperties(propertyType).Values.First().Name)}=...");
            }
        }
    }

    /// <summary>
    /// Problems in the final options (after the configuration section and the code delegate) and in the
    /// connection strings they lead <c>AddFunctionalKit()</c> to use.
    /// </summary>
    public static List<string> CheckOptions(FunctionalKitHostingOptions options, IConfiguration configuration,
        IReadOnlyList<IFunctionalKitModule> modules, FunctionalKitModuleContext context)
    {
        var problems = new List<string>();
        var b = options.Behaviors;

        AtLeast(problems, $"{Root}:Behaviors:MaxRetries", b.MaxRetries, 0, "3");
        NotNegative(problems, $"{Root}:Behaviors:RetryDelay", b.RetryDelay);
        if (b.EnablePerformanceMonitoring)
            AtLeast(problems, $"{Root}:Behaviors:SlowQueryThresholdMs", b.SlowQueryThresholdMs, 1, "500");
        if (b.EnableCircuitBreaker)
        {
            AtLeast(problems, $"{Root}:Behaviors:CircuitBreaker:FailureThreshold", b.CircuitBreaker.FailureThreshold, 1, "5");
            if (b.CircuitBreaker.CircuitOpenDuration <= TimeSpan.Zero)
                problems.Add($"{Root}:Behaviors:CircuitBreaker:CircuitOpenDuration is {b.CircuitBreaker.CircuitOpenDuration}; it must be longer than zero.\n" +
                             Fix($"{Root}:Behaviors:CircuitBreaker:CircuitOpenDuration", typeof(TimeSpan), "00:01:00"));
        }

        if (options.EnableQueue)
        {
            AtLeast(problems, $"{Root}:Queue:MaxRetries", options.Queue.MaxRetries, 0, "3");
            NotNegative(problems, $"{Root}:Queue:RetryDelay", options.Queue.RetryDelay);
            AtLeast(problems, $"{Root}:Queue:MaxConcurrency", options.Queue.MaxConcurrency, 1, "1");
            AtLeast(problems, $"{Root}:Queue:PrefetchCount", options.Queue.PrefetchCount, 1, "10");
        }

        if (options.HealthChecks.Enabled &&
            (string.IsNullOrWhiteSpace(options.HealthChecks.Path) || !options.HealthChecks.Path.StartsWith('/')))
        {
            problems.Add($"{Root}:HealthChecks:Path = \"{options.HealthChecks.Path}\" must start with '/'.\n" +
                         Fix($"{Root}:HealthChecks:Path", typeof(string), "/health"));
        }

        CheckRedis(options, configuration, problems);
        CheckRabbitMq(options, configuration, problems);
        foreach (var module in modules)
            problems.AddRange(module.Validate(context));
        CheckOtlpEndpoint(options, configuration, problems);
        return problems;
    }

    private static void CheckRedis(FunctionalKitHostingOptions options, IConfiguration configuration, List<string> problems)
    {
        var found = FindConnectionString(configuration, RedisServiceCollectionExtensions.ConventionalNames);
        const string example = "localhost:6379";
        const string docker = "docker run -d -p 6379:6379 redis:7-alpine";

        if (options.RequireRedis)
        {
            if (!options.Behaviors.EnableCaching || !options.UseRedisWhenConfigured)
            {
                problems.Add($"{Root}:RequireRedis is true, but Redis is never used because " +
                             (options.Behaviors.EnableCaching ? $"{Root}:UseRedisWhenConfigured" : $"{Root}:Behaviors:EnableCaching") +
                             " is false.\nFix: remove one of the two settings.");
                return;
            }

            if (found is null)
            {
                problems.Add("Redis is required (FunctionalKit:RequireRedis = true) but no Redis connection string was found. " +
                             $"Looked for: {Names("ConnectionStrings", RedisServiceCollectionExtensions.ConventionalNames)}.\n" +
                             ConnectionStringFix("Redis", example, docker));
                return;
            }
        }

        if (found is null || !options.Behaviors.EnableCaching || !options.UseRedisWhenConfigured)
            return;

        var (name, value) = found.Value;
        string? error = null;
        try
        {
            var normalized = RedisServiceCollectionExtensions.NormalizeConnectionString(value);
            if (normalized.Contains("://", StringComparison.Ordinal))
                error = "only redis:// and rediss:// URLs are understood";
            else if (ConfigurationOptions.Parse(normalized).EndPoints.Count == 0)
                error = "it names no server";
        }
        catch (Exception ex)
        {
            error = ex.Message.TrimEnd('.');
        }

        if (error is not null)
            problems.Add($"ConnectionStrings:{name} = \"{RedactRedis(value)}\" is not a valid Redis connection string: {error}.\n" +
                         "Use host:port, with options after commas, for example localhost:6379 or " +
                         "redis.example.com:6380,password=secret,ssl=true, or a URL such as redis://:secret@redis.example.com:6379/0.\n" +
                         ConnectionStringFix(name, example, docker));
    }

    private static void CheckRabbitMq(FunctionalKitHostingOptions options, IConfiguration configuration, List<string> problems)
    {
        var found = FindConnectionString(configuration, RabbitMqServiceCollectionExtensions.ConventionalNames);
        const string example = "amqp://guest:guest@localhost:5672";
        const string docker = "docker run -d -p 5672:5672 -p 15672:15672 rabbitmq:4-management-alpine";

        if (options.RequireRabbitMq)
        {
            if (!options.EnableQueue || !options.UseRabbitMqWhenConfigured)
            {
                problems.Add($"{Root}:RequireRabbitMq is true, but RabbitMQ is never used because " +
                             (options.EnableQueue ? $"{Root}:UseRabbitMqWhenConfigured" : $"{Root}:EnableQueue") +
                             " is false.\nFix: remove one of the two settings.");
                return;
            }

            if (found is null)
            {
                problems.Add("RabbitMQ is required (FunctionalKit:RequireRabbitMq = true) but no RabbitMQ connection string was found. " +
                             $"Looked for: {Names("ConnectionStrings", RabbitMqServiceCollectionExtensions.ConventionalNames)}.\n" +
                             ConnectionStringFix("RabbitMQ", example, docker));
                return;
            }
        }

        if (found is null || !options.EnableQueue || !options.UseRabbitMqWhenConfigured)
            return;

        var (name, value) = found.Value;
        string? error = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != "amqp" && uri.Scheme != "amqps"))
        {
            error = "it must be an amqp:// or amqps:// URI";
        }
        else
        {
            try
            {
                _ = new ConnectionFactory { Uri = uri };
            }
            catch (Exception ex)
            {
                error = ex.Message.TrimEnd('.');
            }
        }

        if (error is not null)
            problems.Add($"ConnectionStrings:{name} = \"{Redact(value)}\" is not a valid RabbitMQ connection string: {error}.\n" +
                         "Use amqp://user:password@host:5672/vhost (amqps:// for TLS), for example amqp://guest:guest@localhost:5672.\n" +
                         ConnectionStringFix(name, example, docker));
    }

    private static void CheckOtlpEndpoint(FunctionalKitHostingOptions options, IConfiguration configuration, List<string> problems)
    {
        if (!options.OpenTelemetry.Enabled)
            return;

        var (key, value) = options.OpenTelemetry.OtlpEndpoint is { Length: > 0 } fromOptions
            ? ($"{Root}:OpenTelemetry:OtlpEndpoint", fromOptions)
            : ("OTEL_EXPORTER_OTLP_ENDPOINT", configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        if (string.IsNullOrWhiteSpace(value))
            return;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            problems.Add($"{key} = \"{value}\" is not a valid OTLP endpoint: it must be an http:// or https:// URL.\n" +
                         "Fix: use the collector's address, for example http://localhost:4317 (gRPC) " +
                         "or http://localhost:4318 with OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf.\n" +
                         $"Or turn telemetry export off by removing {key}.");
    }

    /// <summary>The first connection string among <paramref name="names"/> that has a value.</summary>
    public static (string Name, string Value)? FindConnectionString(IConfiguration configuration, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var value = configuration.GetConnectionString(name);
            if (!string.IsNullOrWhiteSpace(value))
                return (name, value);
        }
        return null;
    }

    // ---- message helpers ----

    private static string ConnectionStringFix(string name, string example, string docker) =>
        FunctionalKitConfigurationMessages.ConnectionStringFix(name, example, docker);

    private static string Fix(string path, Type type, string? example = null)
    {
        example ??= Example(type);
        var json = JsonValue(type, example);
        var segments = path.Split(':');
        var nested = $"\"{segments[^1]}\": {json}";
        for (var i = segments.Length - 2; i >= 0; i--)
            nested = $"\"{segments[i]}\": {{ {nested} }}";
        return $"Fix: use {Describe(type)}, for example in appsettings.json:\n  {nested}\n" +
               $"or as an environment variable: {Env(path)}={example}";
    }

    private static string UnknownKey(string path, IReadOnlyList<string> validKeys)
    {
        var key = path[(path.LastIndexOf(':') + 1)..];
        var parent = path[..path.LastIndexOf(':')];
        var closest = validKeys
            .Select(k => (Key: k, Distance: Distance(key.ToLowerInvariant(), k.ToLowerInvariant())))
            .Where(x => x.Distance <= Math.Max(2, key.Length / 3))
            .OrderBy(x => x.Distance)
            .Select(x => x.Key)
            .FirstOrDefault();

        var message = $"{path} is not a FunctionalKit setting, so it would be ignored.";
        if (closest is not null)
            message += $"\nDid you mean {parent}:{closest}?";
        return message + $"\nSettings allowed in {parent}: {string.Join(", ", validKeys)}.";
    }

    private static void AtLeast(List<string> problems, string path, long value, long min, string example)
    {
        if (value < min)
            problems.Add($"{path} is {value}; it must be {min} or more.\n" + Fix(path, typeof(int), example));
    }

    private static void NotNegative(List<string> problems, string path, TimeSpan value)
    {
        if (value < TimeSpan.Zero)
            problems.Add($"{path} is {value}; it cannot be negative.\n" + Fix(path, typeof(TimeSpan), "00:00:01"));
    }

    private static string Names(string prefix, IEnumerable<string> names) =>
        string.Join(", ", names.Select(n => $"{prefix}:{n}"));

    private static string Env(string path) => path.Replace(":", "__");

    private static string Redact(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.UserInfo.Contains(':')
            ? value.Replace(uri.UserInfo + "@", uri.UserInfo[..uri.UserInfo.IndexOf(':')] + ":***@")
            : value;

    private static string RedactRedis(string value) =>
        System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(value, "(password|user)=[^,]*", "$1=***",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            "^(rediss?://)[^@/]*@", "$1***@", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static Dictionary<string, PropertyInfo> BindableProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && (p.SetMethod?.IsPublic == true || !IsScalar(p.PropertyType)))
            .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    private static Type? DictionaryValueType(Type type)
    {
        var dictionary = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IDictionary<,>)
            ? type
            : type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>));
        return dictionary is not null && dictionary.GetGenericArguments()[0] == typeof(string)
            ? dictionary.GetGenericArguments()[1]
            : null;
    }

    private static bool IsScalar(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) ||
               type == typeof(TimeSpan) || type == typeof(Uri) || type == typeof(DateTime) || type == typeof(Guid);
    }

    private static bool CanConvert(string value, Type type)
    {
        if (type == typeof(string))
            return true;
        try
        {
            return TypeDescriptor.GetConverter(type).ConvertFromInvariantString(value) is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string Describe(Type type) => type switch
    {
        _ when type == typeof(bool) => "true or false",
        _ when type == typeof(TimeSpan) => "a duration written as hh:mm:ss (or d.hh:mm:ss)",
        _ when type == typeof(string) => "a text value",
        _ when type.IsEnum => "one of " + string.Join(", ", Enum.GetNames(type)),
        _ when type == typeof(ushort) => "a whole number from 0 to 65535",
        _ when type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) => "a whole number",
        _ when type == typeof(double) || type == typeof(float) || type == typeof(decimal) => "a number",
        _ => "a " + type.Name + " value"
    };

    private static string Example(Type type) => type switch
    {
        _ when type == typeof(bool) => "true",
        _ when type == typeof(TimeSpan) => "00:00:05",
        _ when type.IsEnum => Enum.GetNames(type).FirstOrDefault() ?? "",
        _ when type == typeof(string) => "...",
        _ => "1"
    };

    private static string JsonValue(Type type, string example) =>
        type == typeof(bool) || (IsNumber(type) && double.TryParse(example, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            ? example
            : $"\"{example}\"";

    private static bool IsNumber(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(ushort) ||
        type == typeof(byte) || type == typeof(double) || type == typeof(float) || type == typeof(decimal);

    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
