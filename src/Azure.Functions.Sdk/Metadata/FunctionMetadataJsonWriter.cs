// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// Writes function metadata to the 'functions.metadata' json format.
/// </summary>
internal static class FunctionMetadataJsonWriter
{
    private static readonly JsonWriterOptions Options = new() { Indented = true };

    /// <summary>
    /// Serializes the function metadata to a json string.
    /// </summary>
    /// <param name="functions">The functions to serialize.</param>
    /// <returns>The json string.</returns>
    public static string Serialize(IEnumerable<SdkFunctionMetadata> functions)
    {
        Throw.IfNull(functions);

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, Options))
        {
            writer.WriteStartArray();
            foreach (SdkFunctionMetadata function in functions)
            {
                WriteFunction(writer, function);
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteFunction(Utf8JsonWriter writer, SdkFunctionMetadata function)
    {
        writer.WriteStartObject();
        WriteStringIfNotNull(writer, "name", function.Name);
        WriteStringIfNotNull(writer, "scriptFile", function.ScriptFile);
        WriteStringIfNotNull(writer, "functionDirectory", function.FunctionDirectory);
        WriteStringIfNotNull(writer, "entryPoint", function.EntryPoint);
        WriteStringIfNotNull(writer, "language", function.Language);

        writer.WritePropertyName("properties");
        WriteValue(writer, function.Properties);

        writer.WritePropertyName("bindings");
        writer.WriteStartArray();
        foreach (IDictionary<string, object> binding in function.Bindings)
        {
            WriteValue(writer, binding);
        }

        writer.WriteEndArray();

        if (function.Retry is { } retry)
        {
            writer.WriteStartObject("retry");
            WriteStringIfNotNull(writer, "strategy", retry.Strategy);
            writer.WriteNumber("maxRetryCount", retry.MaxRetryCount);
            WriteStringIfNotNull(writer, "delayInterval", retry.DelayInterval);
            WriteStringIfNotNull(writer, "minimumInterval", retry.MinimumInterval);
            WriteStringIfNotNull(writer, "maximumInterval", retry.MaximumInterval);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteStringIfNotNull(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case char c:
                writer.WriteStringValue(c.ToString());
                break;
            case Type t:
                writer.WriteStringValue(t.FullName);
                break;
            case Enum e:
                writer.WriteStringValue(e.ToString());
                break;
            case byte or sbyte or short or ushort or int or uint or long:
                writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case ulong ul:
                writer.WriteNumberValue(ul);
                break;
            case float f:
                writer.WriteNumberValue(f);
                break;
            case double d:
                writer.WriteNumberValue(d);
                break;
            case decimal m:
                writer.WriteNumberValue(m);
                break;
            case IDictionary<string, object> dictionary:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, object> pair in dictionary)
                {
                    // Null values are omitted, matching the legacy serializer settings.
                    if (pair.Value is null)
                    {
                        continue;
                    }

                    writer.WritePropertyName(ConvertName(pair.Key));
                    WriteValue(writer, pair.Value);
                }

                writer.WriteEndObject();
                break;
            case IEnumerable enumerable:
                writer.WriteStartArray();
                foreach (object? item in enumerable)
                {
                    WriteValue(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                writer.WriteStringValue(value.ToString());
                break;
        }
    }

    // Matches the legacy naming policy: camel case, except for "IsCodeless".
    private static string ConvertName(string name)
    {
        if (string.Equals(name, "IsCodeless", StringComparison.OrdinalIgnoreCase))
        {
            return "IsCodeless";
        }

        return JsonNamingPolicy.CamelCase.ConvertName(name);
    }
}
