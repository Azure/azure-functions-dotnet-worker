// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// Constants used when generating function metadata from compiled assemblies.
/// </summary>
/// <remarks>
/// Type names use the metadata naming convention produced by <see cref="TypeNameExtensions.GetMetadataName(Type)"/>.
/// </remarks>
internal static class MetadataConstants
{
    public const string FunctionsMetadataFileName = "functions.metadata";

    // Worker types
    public const string WorkerAbstractionsAssemblyName = "Microsoft.Azure.Functions.Worker.Extensions.Abstractions";
    public const string BindingAttributeType = "Microsoft.Azure.Functions.Worker.Extensions.Abstractions.BindingAttribute";
    public const string OutputBindingAttributeType = "Microsoft.Azure.Functions.Worker.Extensions.Abstractions.OutputBindingAttribute";
    public const string FunctionAttributeType = "Microsoft.Azure.Functions.Worker.FunctionAttribute";
    public const string HttpResponseDataType = "Microsoft.Azure.Functions.Worker.Http.HttpResponseData";
    public const string HttpResultAttributeType = "Microsoft.Azure.Functions.Worker.HttpResultAttribute";
    public const string DefaultValueAttributeType = "Microsoft.Azure.Functions.Worker.Extensions.Abstractions.DefaultValueAttribute";
    public const string FixedDelayRetryAttributeType = "Microsoft.Azure.Functions.Worker.FixedDelayRetryAttribute";
    public const string ExponentialBackoffRetryAttributeType = "Microsoft.Azure.Functions.Worker.ExponentialBackoffRetryAttribute";
    public const string BindingPropertyNameAttributeType = "Microsoft.Azure.Functions.Worker.Extensions.Abstractions.BindingPropertyNameAttribute";
    public const string SupportsDeferredBindingAttributeType = "Microsoft.Azure.Functions.Worker.Extensions.Abstractions.SupportsDeferredBindingAttribute";
    public const string InputConverterAttributeType = "Microsoft.Azure.Functions.Worker.Converters.InputConverterAttribute";
    public const string SupportedTargetTypeAttributeType = "Microsoft.Azure.Functions.Worker.Converters.SupportedTargetTypeAttribute";

    // System types
    public const string IEnumerableType = "System.Collections.IEnumerable";
    public const string IEnumerableGenericType = "System.Collections.Generic.IEnumerable`1";
    public const string KeyValuePairGenericType = "System.Collections.Generic.KeyValuePair`2";
    public const string StringType = "System.String";
    public const string ByteArrayType = "System.Byte[]";
    public const string ReadOnlyMemoryOfBytesType = "System.ReadOnlyMemory`1<System.Byte>";
    public const string LookupGenericType = "System.Linq.Lookup`2";
    public const string DictionaryGenericType = "System.Collections.Generic.Dictionary`2";
    public const string TaskGenericType = "System.Threading.Tasks.Task`1";
    public const string TaskType = "System.Threading.Tasks.Task";
    public const string VoidType = "System.Void";
    public const string TypeType = "System.Type";

    // Metadata values
    public const string ReturnBindingName = "$return";
    public const string HttpTriggerBindingType = "httpTrigger";
    public const string IsBatchedKey = "IsBatched";
    public const string OutputBindingDirection = "Out";
    public const string InputBindingDirection = "In";
    public const string SupportsDeferredBindingProperty = "SupportsDeferredBinding";
    public const string Language = "dotnet-isolated";
}
