namespace FunctionalKit.Exceptions;

/// <summary>
/// Thrown at startup when FunctionalKit's configuration is missing or invalid. The message lists every
/// problem found, each with the setting involved and how to fix it, so one failed start shows them all.
/// </summary>
public sealed class FunctionalKitConfigurationException : InvalidOperationException
{
    public FunctionalKitConfigurationException(IReadOnlyList<string> problems)
        : base(Format(problems))
    {
        Problems = problems;
    }

    /// <summary>The problems found, one entry each, already including how to fix them.</summary>
    public IReadOnlyList<string> Problems { get; }

    private static string Format(IReadOnlyList<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        if (problems.Count == 1)
            return "FunctionalKit configuration problem:" + Environment.NewLine + Environment.NewLine +
                   problems[0].ReplaceLineEndings() + Environment.NewLine;

        var lines = new List<string>
        {
            $"FunctionalKit found {problems.Count} configuration problems:",
            ""
        };
        for (var i = 0; i < problems.Count; i++)
        {
            var body = problems[i].Split('\n').Select(line => line.TrimEnd('\r'));
            lines.Add($"{i + 1}. " + string.Join(Environment.NewLine + "   ", body));
            lines.Add("");
        }
        return string.Join(Environment.NewLine, lines);
    }
}
