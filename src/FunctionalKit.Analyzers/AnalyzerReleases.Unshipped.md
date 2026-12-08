; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
FK001 | FunctionalKit | Warning | IgnoredResultAnalyzer, Result, Optional, Validation or Either return value is ignored
FK002 | FunctionalKit | Warning | UncheckedValueAnalyzer, .Value or .Error read without checking the state first
FK003 | FunctionalKit | Warning | BlockingWaitAnalyzer, .Result, .Wait() or GetAwaiter().GetResult() on a task of a result
FK004 | FunctionalKit | Warning | ConfigurationKeyAnalyzer, unknown key in the FunctionalKit section of appsettings*.json
