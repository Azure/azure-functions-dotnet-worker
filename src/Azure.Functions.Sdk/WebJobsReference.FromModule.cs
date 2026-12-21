// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Reflection;
using System.Reflection.Metadata;
using NuGet.Common;
using MetadataTypeName = System.Reflection.Metadata.TypeName;

namespace Azure.Functions.Sdk;

public sealed partial class WebJobsReference
{
    private const string ExtensionsBinaryDirectoryPath = $@"./{Constants.ExtensionsOutputFolder}";
    private const string FunctionsStartupAttributeType = "Microsoft.Azure.Functions.Extensions.DependencyInjection.FunctionsStartupAttribute";
    private const string TypeType = "System.Type";
    private const string WebJobsStartupAttributeType = "Microsoft.Azure.WebJobs.Hosting.WebJobsStartupAttribute";

    /// <summary>
    /// Gets any WebJobs references from the specified assembly metadata.
    /// </summary>
    /// <param name="reader">The metadata reader for the assembly to scan.</param>
    /// <param name="assemblyPath">The disk path of the assembly being scanned.</param>
    /// <param name="logger">The optional logger.</param>
    /// <param name="searchDirectories">Additional directories containing extension dependencies.</param>
    /// <returns>The found WebJobs references, if any.</returns>
    public static IReadOnlyList<WebJobsReference> FromModule(
        MetadataReader reader, string assemblyPath, ILogger? logger = null, IReadOnlyList<string>? searchDirectories = null)
    {
        Throw.IfNull(reader);
        Throw.IfNullOrEmpty(assemblyPath);
        logger ??= NullLogger.Instance;

        List<WebJobsReference> references = [];
        string? assemblyFullName = null;
        string fileName = Path.GetFileName(assemblyPath);

        foreach (CustomAttributeHandle handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            CustomAttribute attribute = reader.GetCustomAttribute(handle);
            if (!IsWebJobsStartupAttribute(reader, attribute, assemblyPath, logger, searchDirectories))
            {
                continue;
            }

            (string startupTypeName, string name) = GetStartupTypeAndName(reader, attribute);

            assemblyFullName ??= reader.GetAssemblyDefinition().GetAssemblyName().FullName;
            string assemblyQualifiedName = BuildAssemblyQualifiedName(startupTypeName, assemblyFullName);
            string hintPath = $@"{ExtensionsBinaryDirectoryPath}/{fileName}";
            references.Add(new WebJobsReference(name, assemblyQualifiedName, hintPath));
        }

        return references;
    }

    private static (string TypeName, string Name) GetStartupTypeAndName(
        MetadataReader reader,
        CustomAttribute attribute)
    {
        int parameterCount = GetStartupParameterCount(reader, attribute);
        BlobReader value = reader.GetBlobReader(attribute.Value);
        if (value.ReadUInt16() != 1)
        {
            throw new BadImageFormatException("Invalid startup attribute prolog.");
        }

        // Only the fixed Type/string arguments contribute to startup metadata. Named arguments
        // may contain enums whose definitions are unavailable and must not be decoded.
        string startupType = value.ReadSerializedString()!;
        return parameterCount == 1
            ? (startupType, GetSimpleTypeName(startupType))
            : (startupType, GetName(value.ReadSerializedString()!, startupType));
    }

    private static int GetStartupParameterCount(MetadataReader reader, CustomAttribute attribute)
    {
        BlobHandle signatureHandle = attribute.Constructor.Kind switch
        {
            HandleKind.MethodDefinition =>
                reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).Signature,
            HandleKind.MemberReference =>
                reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Signature,
            _ => throw new BadImageFormatException("Invalid startup attribute constructor."),
        };
        BlobReader signature = reader.GetBlobReader(signatureHandle);
        SignatureHeader header = signature.ReadSignatureHeader();
        if (header.Kind == SignatureKind.Method && !header.IsGeneric)
        {
            int parameterCount = signature.ReadCompressedInteger();
            if (parameterCount is 1 or 2
                && signature.ReadSignatureTypeCode() == SignatureTypeCode.Void
                && signature.ReadSignatureTypeCode() == SignatureTypeCode.TypeHandle
                && string.Equals(reader.GetTypeFullName(signature.ReadTypeHandle()), TypeType, StringComparison.Ordinal)
                && (parameterCount == 1 || signature.ReadSignatureTypeCode() == SignatureTypeCode.String)
                && signature.RemainingBytes == 0)
            {
                return parameterCount;
            }
        }

        throw new InvalidOperationException(
            $"Unexpected constructor signature for startup attribute '{reader.GetAttributeTypeName(attribute)}'.");
    }

    private static bool IsWebJobsStartupAttribute(
        MetadataReader reader, CustomAttribute attribute, string assemblyPath, ILogger logger,
        IReadOnlyList<string>? searchDirectories)
    {
        try
        {
            // Match known marker names before resolving their definitions, since the assemblies
            // defining WebJobsStartupAttribute and FunctionsStartupAttribute may be absent.
            return reader.AttributeInheritsFrom(
                attribute,
                static typeName => string.Equals(typeName, WebJobsStartupAttributeType, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(typeName, FunctionsStartupAttributeType, StringComparison.OrdinalIgnoreCase),
                assemblyPath,
                searchDirectories);
        }
        catch (Exception ex) when (ex is FileNotFoundException or BadImageFormatException)
        {
            logger.LogDebug(
                "Error checking a custom attribute because its metadata could not be read."
                + $" Exception message: {ex.Message}");
            return false;
        }
    }

    // The startup type argument is serialized by name. When the type lives in the scanned assembly
    // (the normal case) the name is unqualified, so we qualify it with the scanned assembly's full name.
    // When a cross-assembly typeof was used, the serialized name already carries the assembly qualifier.
    private static string BuildAssemblyQualifiedName(string startupTypeName, string assemblyFullName)
    {
        return ParseTypeName(startupTypeName).AssemblyName is not null
            ? startupTypeName
            : Assembly.CreateQualifiedName(assemblyFullName, startupTypeName);
    }

    // Copying the WebJobsStartup constructor logic from:
    // https://github.com/Azure/azure-webjobs-sdk/blob/e5417775bcb8c8d3d53698932ca8e4e265eac66d/src/Microsoft.Azure.WebJobs.Host/Hosting/WebJobsStartupAttribute.cs#L33-L47.
    private static string GetName(string name, string startupTypeName)
    {
        if (string.IsNullOrEmpty(name))
        {
            // for a startup class named 'CustomConfigWebJobsStartup' or 'CustomConfigStartup',
            // default to a name 'CustomConfig'
            name = GetSimpleTypeName(startupTypeName);
            int idx = name.IndexOf("WebJobsStartup");
            if (idx < 0)
            {
                idx = name.IndexOf("Startup");
            }
            if (idx > 0)
            {
                name = name[..idx];
            }
        }

        return name;
    }

    private static string GetSimpleTypeName(string typeName)
    {
        return ParseTypeName(typeName).Name;
    }

    private static MetadataTypeName ParseTypeName(string typeName)
    {
        // Bound parsing by the input length rather than the default limit of 20 type nodes.
        return MetadataTypeName.Parse(typeName.AsSpan(), new() { MaxNodes = typeName.Length });
    }
}
