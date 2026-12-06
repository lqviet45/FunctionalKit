using FunctionalKit.Core;
using Microsoft.AspNetCore.Http;

namespace FunctionalKit.AspNetCore;

/// <summary>
/// Turns FunctionalKit types into minimal API results, so endpoints can return them directly:
/// <c>app.MapGet("/users/{id}", async (int id, IMessenger m) =&gt; (await m.QueryAsync(new GetUser(id))).ToHttpResult());</c>
/// </summary>
public static class HttpResultExtensions
{
    /// <summary>200 with the value, or 400 ProblemDetails with the error.</summary>
    public static IResult ToHttpResult<T>(this Result<T> result, int failureStatusCode = StatusCodes.Status400BadRequest) =>
        result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.Error, statusCode: failureStatusCode);

    /// <summary>201 Created at <paramref name="location"/>, or 400 ProblemDetails with the error.</summary>
    public static IResult ToCreatedResult<T>(this Result<T> result, Func<T, string> location,
        int failureStatusCode = StatusCodes.Status400BadRequest) =>
        result.IsSuccess
            ? Results.Created(location(result.Value), result.Value)
            : Results.Problem(detail: result.Error, statusCode: failureStatusCode);

    /// <summary>200 with the value, or the result of <paramref name="onFailure"/> for the error.</summary>
    public static IResult ToHttpResult<T, TError>(this Result<T, TError> result, Func<TError, IResult> onFailure) =>
        result.IsSuccess ? Results.Ok(result.Value) : onFailure(result.Error);

    /// <summary>200 with the value, or 404 when empty.</summary>
    public static IResult ToHttpResult<T>(this Optional<T> optional, string? notFoundDetail = null) =>
        optional.HasValue
            ? Results.Ok(optional.Value)
            : Results.Problem(detail: notFoundDetail, statusCode: StatusCodes.Status404NotFound);

    /// <summary>200 with the value, or 400 validation ProblemDetails listing every error.</summary>
    public static IResult ToHttpResult<T>(this Validation<T> validation, string field = "request") =>
        validation.Match(
            value => Results.Ok(value),
            errors => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = errors.ToArray() }));

    /// <summary>Awaits the task, then applies <see cref="ToHttpResult{T}(Result{T}, int)"/>.</summary>
    public static async Task<IResult> ToHttpResult<T>(this Task<Result<T>> task, int failureStatusCode = StatusCodes.Status400BadRequest) =>
        (await task.ConfigureAwait(false)).ToHttpResult(failureStatusCode);

    /// <summary>Awaits the task, then applies <see cref="ToHttpResult{T}(Optional{T}, string?)"/>.</summary>
    public static async Task<IResult> ToHttpResult<T>(this Task<Optional<T>> task, string? notFoundDetail = null) =>
        (await task.ConfigureAwait(false)).ToHttpResult(notFoundDetail);
}
