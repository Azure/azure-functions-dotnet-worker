// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Azure.Functions.Sdk.Tests;

public class StringTypeProviderTests
{
    [Fact]
    public void GetTypeFromDefinition_IncludesDeclaringType()
    {
        using FileStream stream = File.OpenRead(typeof(StringTypeProviderTests).Assembly.Location);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();
        Type type = typeof(NestedType);
        TypeDefinitionHandle handle = (TypeDefinitionHandle)MetadataTokens.EntityHandle(type.MetadataToken);

        string name = StringTypeProvider.Instance.GetTypeFromDefinition(reader, handle, rawTypeKind: 0);

        name.Should().Be(type.FullName);
    }

    [Fact]
    public void GetTypeFromReference_IncludesDeclaringType()
    {
        using FileStream stream = File.OpenRead(typeof(StringTypeProviderTests).Assembly.Location);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();
        Type type = typeof(Environment.SpecialFolder);
        TypeReferenceHandle handle = reader.TypeReferences.Single(
            candidate => reader.GetString(reader.GetTypeReference(candidate).Name) == type.Name);

        string name = StringTypeProvider.Instance.GetTypeFromReference(reader, handle, rawTypeKind: 0);

        name.Should().Be(type.FullName);
    }

    private sealed class NestedType
    {
    }
}
