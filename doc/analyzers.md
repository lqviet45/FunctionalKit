# Analyzers

The `FunctionalKit` package includes Roslyn analyzers. They run in the IDE while you type and during `dotnet build`,
and they need no setup: any project that references FunctionalKit, directly or through another FunctionalKit
package such as `FunctionalKit.Hosting`, gets them.

| Rule | What it catches | Quick fix |
|------|-----------------|-----------|
| [FK001](#fk001-result-is-ignored) | A `Result`, `Optional`, `Validation` or `Either` return value is ignored | `_ = ...` |
| [FK002](#fk002-value-read-without-checking-first) | `.Value` (or `Result.Error`) read without checking the state first | |
| [FK003](#fk003-blocking-wait-on-an-asynchronous-result) | `.Result`, `.Wait()` or `.GetAwaiter().GetResult()` on a `Task<Result<T>>` | `await` |
| [FK004](#fk004-unknown-functionalkit-setting) | An unknown key in the `FunctionalKit` section of `appsettings*.json` | |

All rules are warnings. To change a rule's severity or turn it off, use `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.FK002.severity = none       # off
dotnet_diagnostic.FK001.severity = error      # fail the build
```

or suppress one place with `#pragma warning disable FK002`.

## FK001: Result is ignored

A call returns a `Result`, `Optional`, `Validation` or `Either` (or a `Task` of one) and the statement throws it away,
so a failure goes unnoticed.

```csharp
repository.Save(order);              // FK001: the Result is ignored
await sender.SendAsync(email);       // FK001

var saved = repository.Save(order);  // fine: check it, return it...
_ = repository.Save(order);          // ...or discard it on purpose (the quick fix)
```

Methods that take a callback returning nothing and hand the same value back for chaining, such as
`Match(onSuccess, onFailure)` with actions, `OnSuccess`, `OnFailure`, `IfPresent` or `TapAsync`, are not reported.

## FK002: Value read without checking first

`Value` throws `InvalidOperationException` when a `Result` failed, an `Optional` is empty or a `Validation` is
invalid, and `Result.Error` throws when the result succeeded.

```csharp
var user = FindUser(id);
return user.Value.Name;                       // FK002

if (user.HasValue) return user.Value.Name;    // fine
return user.Map(u => u.Name).OrElse("guest"); // fine, and no check needed
```

A read counts as checked when the same variable's `IsSuccess`, `IsFailure`, `HasValue`, `IsEmpty`, `IsValid` or
`IsInvalid` appears earlier in the same method: in an `if`, a ternary, an early `return`, a pattern such as
`is { IsSuccess: true }` or an assertion such as `Assert.True(result.IsSuccess)`. LINQ chains such as
`.Where(r => r.IsSuccess).Select(r => r.Value)` are fine too.

## FK003: Blocking wait on an asynchronous result

`.Result`, `.Wait()` and `.GetAwaiter().GetResult()` block a thread until the task finishes, and can deadlock where
there is a synchronization context.

```csharp
var order = LoadOrderAsync(id).Result;   // FK003
var order = await LoadOrderAsync(id);    // fine (the quick fix, offered inside async code)
```

## FK004: Unknown FunctionalKit setting

A key in the `FunctionalKit` section of `appsettings.json` (or `appsettings.Development.json` and the like) that
`AddFunctionalKit()` does not read, usually a typo. `AddFunctionalKit()` already refuses to start with it; this rule
reports it at build time, on the line of the key, with the closest valid name:

```
appsettings.json(4,5): warning FK004: FunctionalKit:Behaviours is not a FunctionalKit setting, so it would be
ignored. Did you mean FunctionalKit:Behaviors? Settings allowed in FunctionalKit: Behaviors, EnableQueue, ...
```

It runs only in projects that reference `FunctionalKit.Hosting`, and reads the allowed keys from the options
classes in that package, so it always matches the version you use. Comments and trailing commas in the JSON are fine.

The FunctionalKit package adds `appsettings*.json` from the project folder to the analyzer's inputs. To turn that
off, set this in the project file:

```xml
<PropertyGroup>
  <FunctionalKitAnalyzeAppSettings>false</FunctionalKitAnalyzeAppSettings>
</PropertyGroup>
```

### For package authors

A package that reads its own section under `FunctionalKit` (for example `FunctionalKit:MongoDB`) declares it so FK004
accepts that section and checks the keys inside it:

```csharp
[assembly: FunctionalKit.Configuration.FunctionalKitSettingsSection("MongoDB", typeof(MongoDbOptions))]
```
