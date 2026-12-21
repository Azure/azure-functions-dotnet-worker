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
        public string? GetTypeFullName(EntityHandle handle)
        {
            return handle.Kind switch
            {
                HandleKind.TypeReference => reader.GetTypeFullName((TypeReferenceHandle)handle),
                HandleKind.TypeDefinition => reader.GetTypeFullName((TypeDefinitionHandle)handle),
                HandleKind.ExportedType => reader.GetTypeFullName((ExportedTypeHandle)handle),
                _ => null,
            };
        }

        public string GetTypeFullName(TypeDefinitionHandle handle)
        {
            TypeDefinition type = reader.GetTypeDefinition(handle);
            TypeDefinitionHandle declaringType = type.GetDeclaringType();
            return declaringType.IsNil
                ? Combine(reader.GetString(type.Namespace), reader.GetString(type.Name))
                : $"{reader.GetTypeFullName(declaringType)}+{reader.GetString(type.Name)}";
        }

        public string GetTypeFullName(TypeReferenceHandle handle)
        {
            TypeReference type = reader.GetTypeReference(handle);
            return type.ResolutionScope.Kind == HandleKind.TypeReference
                ? $"{reader.GetTypeFullName((TypeReferenceHandle)type.ResolutionScope)}+{reader.GetString(type.Name)}"
                : Combine(reader.GetString(type.Namespace), reader.GetString(type.Name));
        }

        public string GetTypeFullName(ExportedTypeHandle handle)
        {
            ExportedType type = reader.GetExportedType(handle);
            return type.Implementation.Kind == HandleKind.ExportedType
                ? $"{reader.GetTypeFullName((ExportedTypeHandle)type.Implementation)}+{reader.GetString(type.Name)}"
                : Combine(reader.GetString(type.Namespace), reader.GetString(type.Name));
        }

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
            return reader.GetTypeFullName(GetAttributeTypeHandle(reader, attribute.Constructor));
        }

        /// <summary>
        /// Walks the attribute type's inheritance chain by metadata name, inspecting extension dependencies
        /// when a base type is external and has not already matched <paramref name="predicate"/>.
        /// </summary>
        /// <param name="reader">The metadata reader for the scanned assembly.</param>
        /// <param name="attribute">The custom attribute to inspect.</param>
        /// <param name="predicate">The predicate used to match each type's full name.</param>
        /// <param name="assemblyPath">The scanned assembly path, used to locate sibling dependencies.</param>
        /// <param name="searchDirectories">Additional directories containing extension dependencies.</param>
        /// <returns><c>true</c> if a matching type is found; otherwise <c>false</c>.</returns>
        public bool AttributeInheritsFrom(
            CustomAttribute attribute, Func<string, bool> predicate, string assemblyPath,
            IReadOnlyList<string>? searchDirectories = null)
        {
            Throw.IfNull(reader);
            Throw.IfNull(predicate);
            EntityHandle typeHandle = GetAttributeTypeHandle(reader, attribute.Constructor);
            return TypeInheritsFrom(
                reader, typeHandle, predicate, Path.GetDirectoryName(Path.GetFullPath(assemblyPath))!,
                searchDirectories, []);
        }
    }

    private static bool TypeInheritsFrom(
        MetadataReader reader, EntityHandle typeHandle, Func<string, bool> predicate,
        string assemblyDirectory, IReadOnlyList<string>? searchDirectories,
        HashSet<(Guid ModuleId, EntityHandle Handle)> visitedTypes)
    {
        Guid moduleId = reader.GetGuid(reader.GetModuleDefinition().Mvid);
        while (!typeHandle.IsNil && visitedTypes.Add((moduleId, typeHandle)))
        {
            if (typeHandle.Kind == HandleKind.TypeSpecification)
            {
                TypeSpecification type = reader.GetTypeSpecification((TypeSpecificationHandle)typeHandle);
                BlobReader signature = reader.GetBlobReader(type.Signature);
                if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance
                    || signature.ReadSignatureTypeCode() != SignatureTypeCode.TypeHandle)
                {
                    return false;
                }

                // Inheritance only depends on the generic definition, not its type arguments.
                typeHandle = signature.ReadTypeHandle();
                continue;
            }

            string? fullName = reader.GetTypeFullName(typeHandle);
            if (fullName is not null && predicate(fullName))
            {
                return true;
            }

            if (typeHandle.Kind == HandleKind.TypeDefinition)
            {
                typeHandle = reader.GetTypeDefinition((TypeDefinitionHandle)typeHandle).BaseType;
                continue;
            }

            EntityHandle scope;
            if (typeHandle.Kind == HandleKind.TypeReference)
            {
                scope = reader.GetTypeReference((TypeReferenceHandle)typeHandle).ResolutionScope;
                while (scope.Kind == HandleKind.TypeReference)
                {
                    scope = reader.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
                }
            }
            else if (typeHandle.Kind == HandleKind.ExportedType)
            {
                ExportedType forwardedType = reader.GetExportedType((ExportedTypeHandle)typeHandle);
                while (forwardedType.Implementation.Kind == HandleKind.ExportedType)
                {
                    forwardedType = reader.GetExportedType((ExportedTypeHandle)forwardedType.Implementation);
                }

                if (!forwardedType.IsForwarder)
                {
                    return false;
                }

                scope = forwardedType.Implementation;
            }
            else
            {
                return false;
            }

            if (scope.Kind != HandleKind.AssemblyReference)
            {
                return false;
            }

            AssemblyReference assembly = reader.GetAssemblyReference((AssemblyReferenceHandle)scope);
            string? dependencyPath = FindAssemblyPath(reader.GetString(assembly.Name), assemblyDirectory, searchDirectories);
            if (dependencyPath is null)
            {
                return false;
            }

            using FileStream stream = File.OpenRead(dependencyPath);
            using PEReader peReader = new(stream);
            MetadataReader dependencyReader = peReader.GetMetadataReader();
            EntityHandle definition = FindType(dependencyReader, fullName);
            return !definition.IsNil && TypeInheritsFrom(
                dependencyReader, definition, predicate, Path.GetDirectoryName(dependencyPath)!,
                searchDirectories, visitedTypes);
        }

        return false;
    }

    private static string? FindAssemblyPath(
        string assemblyName, string assemblyDirectory, IReadOnlyList<string>? searchDirectories)
    {
        string siblingPath = Path.Combine(assemblyDirectory, assemblyName + ".dll");
        return File.Exists(siblingPath)
            ? siblingPath
            : searchDirectories?
                .Select(directory => Path.Combine(directory, assemblyName + ".dll"))
                .FirstOrDefault(File.Exists);
    }

    private static EntityHandle FindType(MetadataReader reader, string? fullName)
    {
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            if (string.Equals(reader.GetTypeFullName(handle), fullName, StringComparison.Ordinal))
            {
                return handle;
            }
        }

        foreach (ExportedTypeHandle handle in reader.ExportedTypes)
        {
            if (string.Equals(reader.GetTypeFullName(handle), fullName, StringComparison.Ordinal))
            {
                return handle;
            }
        }

        return default;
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

    private static string Combine(string @namespace, string name)
    {
        return string.IsNullOrEmpty(@namespace) ? name : $"{@namespace}.{name}";
    }
}
