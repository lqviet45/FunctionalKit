using Microsoft.CodeAnalysis;

namespace FunctionalKit.Analyzers;

/// <summary>Every diagnostic the FunctionalKit analyzers report.</summary>
public static class Descriptors
{
    private const string Category = "FunctionalKit";
    private const string HelpBase = "https://github.com/lqviet45/FunctionalKit/blob/main/doc/analyzers.md#";

    public const string IgnoredResultId = "FK001";
    public const string UncheckedValueId = "FK002";
    public const string BlockingWaitId = "FK003";
    public const string UnknownConfigurationKeyId = "FK004";

    public static readonly DiagnosticDescriptor IgnoredResult = new(
        IgnoredResultId,
        title: "Result is ignored",
        messageFormat: "The {0} returned by '{1}' is ignored, so a failure would go unnoticed",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A Result, Optional, Validation or Either carries the outcome of the call. Ignoring it swallows the error. " +
                     "Check it, return it, or discard it on purpose with '_ = ...'.",
        helpLinkUri: HelpBase + "fk001-result-is-ignored");

    public static readonly DiagnosticDescriptor UncheckedValue = new(
        UncheckedValueId,
        title: "Value read without checking first",
        messageFormat: "'{0}' throws when the {1} has no value; check '{2}' first, or use Match, Map or OrElse",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Value (and Result.Error) throw InvalidOperationException when the result is in the other state. " +
                     "Read it only after checking IsSuccess, HasValue or IsValid, or use Match, Map, OrElse instead.",
        helpLinkUri: HelpBase + "fk002-value-read-without-checking-first");

    public static readonly DiagnosticDescriptor BlockingWait = new(
        BlockingWaitId,
        title: "Blocking wait on an asynchronous result",
        messageFormat: "'{0}' blocks the thread until the {1} is ready and can deadlock; use 'await' instead",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Task.Result, Task.Wait() and GetAwaiter().GetResult() block a thread and can deadlock under a " +
                     "synchronization context. Await the task instead.",
        helpLinkUri: HelpBase + "fk003-blocking-wait-on-an-asynchronous-result");

    public static readonly DiagnosticDescriptor UnknownConfigurationKey = new(
        UnknownConfigurationKeyId,
        title: "Unknown FunctionalKit setting",
        messageFormat: "{0} is not a FunctionalKit setting, so it would be ignored{1}",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A key in the FunctionalKit section of appsettings.json that AddFunctionalKit() does not read, usually a typo. " +
                     "AddFunctionalKit() rejects it at startup; this reports it at build time.",
        helpLinkUri: HelpBase + "fk004-unknown-functionalkit-setting",
        customTags: WellKnownDiagnosticTags.CompilationEnd);
}
