// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Azure.Functions.Sdk.Metadata;

internal sealed class MetadataDictionaryConverter : JsonConverter<IDictionary<string, object>>
{
    public override IDictionary<string, object> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => throw new NotSupportedException();

    public override void Write(Utf8JsonWriter writer, IDictionary<string, object> value, JsonSerializerOptions options)
        => MetadataValueConverter.WriteDictionary(writer, value, options);
}

internal sealed class MetadataValueConverter : JsonConverter<object>
{
    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => throw new NotSupportedException();

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        switch (value)
        {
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
                WriteDictionary(writer, dictionary, options);
                break;
            case IEnumerable enumerable:
                writer.WriteStartArray();
                foreach (object? item in enumerable)
                {
                    if (item is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        JsonSerializer.Serialize(writer, item, typeof(object), options);
                    }
                }

                writer.WriteEndArray();
                break;
            default:
                writer.WriteStringValue(value.ToString());
                break;
        }
    }

    internal static void WriteDictionary(
        Utf8JsonWriter writer,
        IDictionary<string, object> dictionary,
        JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (KeyValuePair<string, object> pair in dictionary)
        {
            if (pair.Value is null)
            {
                continue;
            }

            writer.WritePropertyName(ConvertName(pair.Key));
            JsonSerializer.Serialize(writer, pair.Value, typeof(object), options);
        }

        writer.WriteEndObject();
    }

    private static string ConvertName(string name)
        => string.Equals(name, "IsCodeless", StringComparison.OrdinalIgnoreCase)
            ? "IsCodeless"
            : JsonNamingPolicy.CamelCase.ConvertName(name);
}
