namespace FunctionalKit.Behaviors;

/// <summary>
/// Thrown by the validation behaviors when a request is invalid.
/// </summary>
public class ValidationException : Exception
{
    public ValidationException(string message) : this(message, (IReadOnlyList<string>)[message]) { }

    public ValidationException(string message, Exception innerException) : base(message, innerException)
    {
        Errors = [message];
    }

    public ValidationException(IReadOnlyList<string> errors) : this(string.Join("; ", errors), errors) { }

    public ValidationException(string message, IReadOnlyList<string> errors) : base(message)
    {
        Errors = errors;
    }

    /// <summary>
    /// Each validation error on its own.
    /// </summary>
    public IReadOnlyList<string> Errors { get; }
}
