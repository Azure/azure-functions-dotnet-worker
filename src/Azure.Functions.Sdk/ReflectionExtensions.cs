// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Azure.Functions.Sdk;

/// <summary>
/// Helpers for reading assembly-level custom attributes directly from metadata via
/// <see cref="MetadataReader"/>. Attribute types are matched by metadata name before dependencies
/// are inspected, so the assembly defining a recognized marker attribute can be absent.
/// </summary>
internal static class ReflectionExtensions
{
    extension(MetadataReader reader)
    {
        /// <summary>
        /// Gets the full name of the type that defines the given custom attribute, without resolving
        /// external assemblies. Returns <c>null</c> when the type name cannot be read from metadata.
        /// </summary>
        /// <param name="reader">The metadata reader for the scanned assembly.</param>
        /// <param name="attribute">The custom attribute to inspect.</param>
        /// <returns>The attribute type's full name, or <c>null</c>.</returns>
        public string? GetAttributeTypeName(CustomAttribute attribute)
        {
            Throw.IfNull(reader);
            return GetTypeFullName(reader, GetAttributeTypeHandle(reader, attribute.Constructor));
        }

        /// <summary>
        /// Walks the attribute type's inheritance chain by metadata name, inspecting extension dependencies
        /// when a base type is external and has not already matched <paramref name="targetFullName"/>.
        /// </summary>
        /// <param name="reader">The metadata reader for the scanned assembly.</param>
        /// <param name="attribute">The custom attribute to inspect.</param>
        /// <param name="targetFullName">The full name to match against.</param>
        /// <param name="comparison">The string comparison to use.</param>
        /// <param name="assemblyPath">The scanned assembly path, used to locate sibling dependencies.</param>
        /// <param name="searchDirectories">Additional directories containing extension dependencies.</param>
        /// <returns><c>true</c> if a matching type is found; otherwise <c>false</c>.</returns>
        public bool AttributeInheritsFrom(
            CustomAttribute attribute, string targetFullName, StringComparison comparison, string assemblyPath,
            IReadOnlyList<string>? searchDirectories = null)
        {
            Throw.IfNull(reader);
            EntityHandle typeHandle = GetAttributeTypeHandle(reader, attribute.Constructor);
            return TypeInheritsFrom(
                reader, typeHandle, targetFullName, comparison, Path.GetDirectoryName(Path.GetFullPath(assemblyPath))!,
                searchDirectories, []);
        }
    }

    private static bool TypeInheritsFrom(
        MetadataReader reader, EntityHandle typeHandle, string targetFullName, StringComparison comparison,
        string assemblyDirectory, IReadOnlyList<string>? searchDirectories,
        HashSet<(Guid ModuleId, EntityHandle Handle)> visitedTypes)
    {
        Guid moduleId = reader.GetGuid(reader.GetModuleDefinition().Mvid);
        while (!typeHandle.IsNil && visitedTypes.Add((moduleId, typeHandle)))
        {
            string? fullName = GetTypeFullName(reader, typeHandle);
            if (string.Equals(fullName, targetFullName, comparison))
            {
                return true;
            }

            if (typeHandle.Kind == HandleKind.TypeDefinition)
            {
                typeHandle = reader.GetTypeDefinition((TypeDefinitionHandle)typeHandle).BaseType;
                continue;
            }

            if (typeHandle.Kind != HandleKind.TypeReference)
            {
                return false;
            }

            EntityHandle scope = reader.GetTypeReference((TypeReferenceHandle)typeHandle).ResolutionScope;
            while (scope.Kind == HandleKind.TypeReference)
            {
                scope = reader.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
            }

            if (scope.Kind != HandleKind.AssemblyReference)
            {
                return false;
            }

            AssemblyReference assembly = reader.GetAssemblyReference((AssemblyReferenceHandle)scope);
            string assemblyName = reader.GetString(assembly.Name);
            string? dependencyPath = Path.Combine(assemblyDirectory, assemblyName + ".dll");
            if (!File.Exists(dependencyPath))
            {
                dependencyPath = searchDirectories?
                    .Select(directory => Path.Combine(directory, assemblyName + ".dll"))
                    .FirstOrDefault(File.Exists);
                if (dependencyPath is null)
                {
                    return false;
                }
            }

            using FileStream stream = File.OpenRead(dependencyPath);
            using PEReader peReader = new(stream);
            MetadataReader dependencyReader = peReader.GetMetadataReader();
            foreach (TypeDefinitionHandle handle in dependencyReader.TypeDefinitions)
            {
                if (string.Equals(GetTypeFullName(dependencyReader, handle), fullName, StringComparison.Ordinal))
                {
                    return TypeInheritsFrom(
                        dependencyReader, handle, targetFullName, comparison, Path.GetDirectoryName(dependencyPath)!,
                        searchDirectories, visitedTypes);
                }
            }

            return false;
        }

        return false;
    }

    extension(CustomAttribute attribute)
    {
        /// <summary>
        /// Decodes the fixed constructor arguments of a custom attribute, representing every type as its
        /// string name so that no external assembly is resolved.
        /// </summary>
        /// <param name="attribute">The custom attribute to decode.</param>
        /// <returns>The decoded attribute value.</returns>
        public CustomAttributeValue<string> DecodeArguments()
        {
            Throw.IfNull(attribute);
            return attribute.DecodeValue(StringTypeProvider.Instance);
        }
    }

    private static EntityHandle GetAttributeTypeHandle(MetadataReader reader, EntityHandle constructor)
    {
        return constructor.Kind switch
        {
            HandleKind.MethodDefinition =>
                reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType(),
            HandleKind.MemberReference =>
                reader.GetMemberReference((MemberReferenceHandle)constructor).Parent,
            _ => default,
        };
    }

    private static string? GetTypeFullName(MetadataReader reader, EntityHandle typeHandle)
    {
        switch (typeHandle.Kind)
        {
            case HandleKind.TypeReference:
                TypeReference typeRef = reader.GetTypeReference((TypeReferenceHandle)typeHandle);
                if (typeRef.ResolutionScope.Kind == HandleKind.TypeReference)
                {
                    return $"{GetTypeFullName(reader, typeRef.ResolutionScope)}+{reader.GetString(typeRef.Name)}";
                }

                return Combine(reader.GetString(typeRef.Namespace), reader.GetString(typeRef.Name));
            case HandleKind.TypeDefinition:
                TypeDefinition typeDef = reader.GetTypeDefinition((TypeDefinitionHandle)typeHandle);
                if (!typeDef.GetDeclaringType().IsNil)
                {
                    return $"{GetTypeFullName(reader, typeDef.GetDeclaringType())}+{reader.GetString(typeDef.Name)}";
                }

                return Combine(reader.GetString(typeDef.Namespace), reader.GetString(typeDef.Name));
            default:
                return null;
        }
    }

    private static string Combine(string @namespace, string name)
    {
        return string.IsNullOrEmpty(@namespace) ? name : $"{@namespace}.{name}";
    }
}
