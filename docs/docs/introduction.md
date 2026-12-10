# Introduction

FunctionalKit is a set of .NET 10 packages with two goals:

1. **Functional types for everyday C#.** `Optional<T>` instead of `null`, `Result<T>` instead of exceptions for expected failures, `Validation<T>` to collect every error at once, and helpers to chain them.
2. **A new project that runs without configuration.** A fresh ASP.NET Core project usually needs pages of `appsettings.json`, YAML and registration code before it talks to a database, a cache and a message broker. With FunctionalKit it needs one call, `builder.AddFunctionalKit()`, and one connection string per service you actually use.

## What "zero-config" means here

- **Nothing is required.** With no configuration at all, the app starts: queries are cached in memory, the queue runs in-process, health checks and telemetry are on.
- **Connection strings are the switch.** Add `ConnectionStrings:Redis` and the cache becomes memory plus Redis. Add `ConnectionStrings:RabbitMQ` and the queue moves to RabbitMQ. Your code does not change. See [Connection strings](connection-strings.md).
- **Every default can be overridden**, in a single `FunctionalKit` section of `appsettings.json`, with environment variables, or in code. See [Overriding defaults](configuration.md).
- **Bad configuration fails at startup**, with a message that says what is wrong and how to fix it, instead of failing on the first request. See [Startup errors](startup-errors.md).
- **The app tells you what it chose.** One log line at startup lists the cache, queue, health checks and telemetry in use.

## Where to go next

| I want to | Read |
|---|---|
| Start a new API now | [From zero to running in 5 minutes](getting-started.md) |
| Add FunctionalKit to an existing project | [Getting started, existing project](getting-started.md#option-2-add-it-to-an-existing-project) |
| See which settings are detected | [Connection strings](connection-strings.md) |
| Pick packages | [Packages](packages/index.md) |
| Learn `Optional`, `Result` and `Validation` | [Core patterns guide](../guides/core-patterns.md) |
| Look up a type or method | [API reference](../api/FunctionalKit.Core.yml) |
