using System.Linq.Expressions;
using FunctionalKit.Core;

namespace FunctionalKit.Behaviors;

/// <summary>
/// Decides whether a query response may be cached. Failures are never cached, so a "not found" or an error
/// is not served again once the underlying data is fixed:
/// <list type="bullet">
/// <item><see cref="Result{T}"/> and <see cref="Result{T, TError}"/>: only when <c>IsSuccess</c>;</item>
/// <item><see cref="Validation{T}"/> and <see cref="Validation{T, TError}"/>: only when <c>IsValid</c>;</item>
/// <item><see cref="Optional{T}"/>: only when <c>HasValue</c>;</item>
/// <item><see cref="Either{TLeft, TRight}"/>: only when <c>IsRight</c>;</item>
/// <item>any other type: whenever it is not null.</item>
/// </list>
/// </summary>
public static class CachePolicy<T>
{
    private static readonly Func<T, bool> Check = Create();

    /// <summary>True when <paramref name="response"/> should be stored in the cache.</summary>
    public static bool ShouldCache(T response) => response is not null && Check(response);

    private static Func<T, bool> Create()
    {
        var type = typeof(T);
        if (!type.IsGenericType)
            return static _ => true;

        var definition = type.GetGenericTypeDefinition();
        var property =
            definition == typeof(Result<>) || definition == typeof(Result<,>) ? nameof(Result<int>.IsSuccess) :
            definition == typeof(Validation<>) || definition == typeof(Validation<,>) ? nameof(Validation<int>.IsValid) :
            definition == typeof(Optional<>) ? nameof(Optional<int>.HasValue) :
            definition == typeof(Either<,>) ? nameof(Either<int, int>.IsRight) :
            null;

        if (property is null)
            return static _ => true;

        var parameter = Expression.Parameter(type, "response");
        return Expression.Lambda<Func<T, bool>>(Expression.Property(parameter, property), parameter).Compile();
    }
}
