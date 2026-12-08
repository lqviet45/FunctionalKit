# FunctionalKit (core)

```bash
dotnet add package FunctionalKit
```

No dependencies. Namespaces: `FunctionalKit.Core`, `FunctionalKit.Extensions`.

| Type | Use it for |
|---|---|
| `Optional<T>` | A value that may be missing, instead of `null` |
| `Result<T>` / `Result<T, TError>` | An operation that can fail in an expected way, instead of throwing |
| `Either<TLeft, TRight>` | One of two types |
| `Validation<T>` / `Validation<T, TError>` | Checks that collect every error instead of stopping at the first |
| `Unit` | "No value", for `Result<Unit>` and `Validation<Unit>` |
| `Functional` | Short helpers: `Some`, `None`, `Maybe`, `Ok`, `Err`, `Try`, `TryAsync` |

## A taste

```csharp
using FunctionalKit.Core;
using static FunctionalKit.Core.Functional;

Optional<User> user = await repository.GetByIdAsync(id);
string name = user.Map(u => u.Name).OrElse("guest");

Result<Order> order = Ok(cart)
    .FlatMap(ValidateStock)
    .FlatMap(ChargeCard)
    .Map(CreateOrder);

return order.Match(
    onSuccess: o => $"Order {o.Id} placed",
    onFailure: error => $"Could not place order: {error}");

Validation<Unit> check = Validation<Unit>.Failure("Email is required", "Name is too long");
// check.Errors has both messages
```

## JSON

`Optional<T>` and `Result<T>` serialize with System.Text.Json through `OptionalJsonConverterFactory` and `ResultJsonConverterFactory`, so they can be cached in Redis and returned from APIs.

## Learn more

- [Core patterns guide](../../guides/core-patterns.md): every operation, with examples
- [API reference](../../api/FunctionalKit.Core.yml)
