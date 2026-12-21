// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// Writes function metadata to the 'functions.metadata' json format.
/// </summary>
internal static partial class FunctionMetadataJsonWriter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters =
        {
            new MetadataDictionaryConverter(),
            new MetadataValueConverter(),
        },
    };

    private static readonly FunctionMetadataJsonContext Context = new(Options);

    /// <summary>
    /// Serializes the function metadata to a json string.
    /// </summary>
    /// <param name="functions">The functions to serialize.</param>
    /// <returns>The json string.</returns>
    public static string Serialize(IEnumerable<SdkFunctionMetadata> functions)
    {
        Throw.IfNull(functions);
        SdkFunctionMetadata[] functionArray = [.. functions];
        return JsonSerializer.Serialize(functionArray, Context.SdkFunctionMetadataArray);
    }

    [JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
    [JsonSerializable(typeof(SdkFunctionMetadata[]))]
    private sealed partial class FunctionMetadataJsonContext : JsonSerializerContext;
}
