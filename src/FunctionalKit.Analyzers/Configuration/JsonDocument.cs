using Microsoft.CodeAnalysis.Text;

namespace FunctionalKit.Analyzers.Configuration;

/// <summary>A JSON value, with the positions the analyzer needs to point at a key.</summary>
internal abstract class JsonNode
{
}

internal sealed class JsonObject : JsonNode
{
    public List<JsonProperty> Properties { get; } = new();
}

internal sealed class JsonScalar : JsonNode
{
}

internal sealed class JsonArray : JsonNode
{
}

internal sealed class JsonProperty
{
    public JsonProperty(string name, TextSpan nameSpan, JsonNode value)
    {
        Name = name;
        NameSpan = nameSpan;
        Value = value;
    }

    public string Name { get; }
    public TextSpan NameSpan { get; }
    public JsonNode Value { get; }
}

/// <summary>
/// A small, lenient JSON reader for appsettings files: accepts // and /* */ comments and trailing commas like the
/// .NET configuration JSON provider does. Analyzers cannot carry their own dependencies easily, and
/// System.Text.Json is not available in every compiler host, hence this reader.
/// </summary>
internal sealed class JsonReader
{
    private readonly string _text;
    private int _pos;

    private JsonReader(string text) => _text = text;

    /// <summary>The parsed document, or null when the file is not valid JSON (the build reports that elsewhere).</summary>
    public static JsonNode? Parse(string text)
    {
        try
        {
            var reader = new JsonReader(text);
            var value = reader.ReadValue();
            reader.SkipTrivia();
            return reader._pos == text.Length ? value : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private JsonNode ReadValue()
    {
        SkipTrivia();
        if (_pos >= _text.Length)
            throw new FormatException();
        switch (_text[_pos])
        {
            case '{':
                return ReadObject();
            case '[':
                ReadArray();
                return new JsonArray();
            case '"':
                ReadString();
                return new JsonScalar();
            default:
                ReadLiteral();
                return new JsonScalar();
        }
    }

    private JsonObject ReadObject()
    {
        var result = new JsonObject();
        _pos++; // {
        while (true)
        {
            SkipTrivia();
            if (Peek() == '}')
            {
                _pos++;
                return result;
            }
            if (Peek() != '"')
                throw new FormatException();
            var start = _pos;
            var name = ReadString();
            var span = TextSpan.FromBounds(start, _pos);
            SkipTrivia();
            if (Peek() != ':')
                throw new FormatException();
            _pos++;
            result.Properties.Add(new JsonProperty(name, span, ReadValue()));
            SkipTrivia();
            if (Peek() == ',')
                _pos++;
            else if (Peek() != '}')
                throw new FormatException();
        }
    }

    private void ReadArray()
    {
        _pos++; // [
        while (true)
        {
            SkipTrivia();
            if (Peek() == ']')
            {
                _pos++;
                return;
            }
            ReadValue();
            SkipTrivia();
            if (Peek() == ',')
                _pos++;
            else if (Peek() != ']')
                throw new FormatException();
        }
    }

    private string ReadString()
    {
        _pos++; // opening quote
        var builder = new System.Text.StringBuilder();
        while (_pos < _text.Length)
        {
            var c = _text[_pos++];
            if (c == '"')
                return builder.ToString();
            if (c == '\\')
            {
                if (_pos >= _text.Length)
                    break;
                var escaped = _text[_pos++];
                switch (escaped)
                {
                    case 'n': builder.Append('\n'); break;
                    case 't': builder.Append('\t'); break;
                    case 'r': builder.Append('\r'); break;
                    case 'b': builder.Append('\b'); break;
                    case 'f': builder.Append('\f'); break;
                    case 'u' when _pos + 4 <= _text.Length:
                        builder.Append((char)Convert.ToInt32(_text.Substring(_pos, 4), 16));
                        _pos += 4;
                        break;
                    default: builder.Append(escaped); break;
                }
            }
            else
            {
                builder.Append(c);
            }
        }
        throw new FormatException();
    }

    private void ReadLiteral()
    {
        var start = _pos;
        while (_pos < _text.Length && (char.IsLetterOrDigit(_text[_pos]) || _text[_pos] is '-' or '+' or '.'))
            _pos++;
        if (_pos == start)
            throw new FormatException();
    }

    private char Peek() => _pos < _text.Length ? _text[_pos] : '\0';

    private void SkipTrivia()
    {
        while (_pos < _text.Length)
        {
            var c = _text[_pos];
            if (char.IsWhiteSpace(c) || c == '﻿')
            {
                _pos++;
            }
            else if (c == '/' && _pos + 1 < _text.Length && _text[_pos + 1] == '/')
            {
                while (_pos < _text.Length && _text[_pos] != '\n')
                    _pos++;
            }
            else if (c == '/' && _pos + 1 < _text.Length && _text[_pos + 1] == '*')
            {
                var end = _text.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                _pos = end < 0 ? _text.Length : end + 2;
            }
            else
            {
                return;
            }
        }
    }
}
