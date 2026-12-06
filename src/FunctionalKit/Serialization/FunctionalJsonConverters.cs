using System.Text.Json;
using System.Text.Json.Serialization;
using FunctionalKit.Core;

namespace FunctionalKit.Serialization;

/// <summary>
/// System.Text.Json support for <see cref="Optional{T}"/>.
/// An empty optional is written as <c>null</c>; a present value is written as the value itself.
/// </summary>
public sealed class OptionalJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Optional<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(
            typeof(OptionalJsonConverter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0]))!;

    private sealed class OptionalJsonConverter<T> : JsonConverter<Optional<T>>
    {
        public override bool HandleNull => true;

        public override Optional<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return Optional<T>.Empty();

            var value = JsonSerializer.Deserialize<T>(ref reader, options);
            return Optional<T>.OfNullable(value);
        }

        public override void Write(Utf8JsonWriter writer, Optional<T> value, JsonSerializerOptions options)
        {
            if (value.HasValue)
                JsonSerializer.Serialize(writer, value.Value, options);
            else
                writer.WriteNullValue();
        }
    }
}

/// <summary>
/// System.Text.Json support for <see cref="Result{T,TError}"/> and <see cref="Result{T}"/>.
/// Written as <c>{"isSuccess":true,"value":...}</c> or <c>{"isSuccess":false,"error":...}</c>.
/// </summary>
public sealed class ResultJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        if (!typeToConvert.IsGenericType) return false;
        var definition = typeToConvert.GetGenericTypeDefinition();
        return definition == typeof(Result<,>) || definition == typeof(Result<>);
    }

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var args = typeToConvert.GetGenericArguments();
        var converterType = typeToConvert.GetGenericTypeDefinition() == typeof(Result<>)
            ? typeof(SimpleResultJsonConverter<>).MakeGenericType(args)
            : typeof(ResultJsonConverter<,>).MakeGenericType(args);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }

    private static (bool IsSuccess, TValue? Value, TError? Error) ReadParts<TValue, TError>(
        ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Expected a JSON object for Result.");

        bool? isSuccess = null;
        TValue? value = default;
        TError? error = default;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if (isSuccess is null)
                    throw new JsonException("Result JSON is missing 'isSuccess'.");
                return (isSuccess.Value, value, error);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException("Unexpected token in Result JSON.");

            var name = reader.GetString();
            reader.Read();

            if (string.Equals(name, "isSuccess", StringComparison.OrdinalIgnoreCase))
                isSuccess = reader.GetBoolean();
            else if (string.Equals(name, "value", StringComparison.OrdinalIgnoreCase))
                value = JsonSerializer.Deserialize<TValue>(ref reader, options);
            else if (string.Equals(name, "error", StringComparison.OrdinalIgnoreCase))
                error = JsonSerializer.Deserialize<TError>(ref reader, options);
            else
                reader.Skip();
        }

        throw new JsonException("Unexpected end of Result JSON.");
    }

    private static string PropertyName(string name, JsonSerializerOptions options) =>
        options.PropertyNamingPolicy?.ConvertName(name) ?? name;

    private sealed class ResultJsonConverter<T, TError> : JsonConverter<Result<T, TError>>
    {
        public override Result<T, TError> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var (isSuccess, value, error) = ReadParts<T, TError>(ref reader, options);
            return isSuccess ? Result<T, TError>.Success(value!) : Result<T, TError>.Failure(error!);
        }

        public override void Write(Utf8JsonWriter writer, Result<T, TError> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteBoolean(PropertyName("IsSuccess", options), value.IsSuccess);
            if (value.IsSuccess)
            {
                writer.WritePropertyName(PropertyName("Value", options));
                JsonSerializer.Serialize(writer, value.Value, options);
            }
            else
            {
                writer.WritePropertyName(PropertyName("Error", options));
                JsonSerializer.Serialize(writer, value.Error, options);
            }
            writer.WriteEndObject();
        }
    }

    private sealed class SimpleResultJsonConverter<T> : JsonConverter<Result<T>>
    {
        public override Result<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var (isSuccess, value, error) = ReadParts<T, string>(ref reader, options);
            return isSuccess ? Result<T>.Success(value!) : Result<T>.Failure(error ?? string.Empty);
        }

        public override void Write(Utf8JsonWriter writer, Result<T> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteBoolean(PropertyName("IsSuccess", options), value.IsSuccess);
            if (value.IsSuccess)
            {
                writer.WritePropertyName(PropertyName("Value", options));
                JsonSerializer.Serialize(writer, value.Value, options);
            }
            else
            {
                writer.WriteString(PropertyName("Error", options), value.Error);
            }
            writer.WriteEndObject();
        }
    }
}
