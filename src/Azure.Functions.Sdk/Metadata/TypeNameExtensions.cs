// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Text;

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// Type naming helpers for function metadata generation.
/// </summary>
internal static class TypeNameExtensions
{
    /// <summary>
    /// Gets the metadata name of a type. This is a stable, assembly-qualifier-free name in the format:
    /// <c>Namespace.Outer/Inner`1&lt;System.String&gt;</c>. It is used for type comparisons and error messages.
    /// </summary>
    /// <param name="type">The type to get the name for.</param>
    /// <returns>The metadata name.</returns>
    public static string GetMetadataName(this Type type)
    {
        StringBuilder builder = new();
        AppendMetadataName(builder, type);
        return builder.ToString();
    }

    /// <summary>
    /// Gets the reflection full name of a type (nested types separated by '+') without generic arguments.
    /// </summary>
    /// <param name="type">The type to get the name for.</param>
    /// <returns>The reflection full name.</returns>
    public static string GetReflectionFullName(this Type type)
    {
        if (type.IsNested && type.DeclaringType is { } declaring)
        {
            return $"{declaring.GetReflectionFullName()}+{type.Name}";
        }

        return string.IsNullOrEmpty(type.Namespace) ? type.Name : $"{type.Namespace}.{type.Name}";
    }

    /// <summary>
    /// Checks if the metadata name of a type matches the given name.
    /// </summary>
    /// <param name="type">The type to check.</param>
    /// <param name="metadataName">The metadata name to compare against.</param>
    /// <returns><c>true</c> if the names match, <c>false</c> otherwise.</returns>
    public static bool IsType(this Type? type, string metadataName)
        => type is not null && string.Equals(type.GetMetadataName(), metadataName, StringComparison.Ordinal);

    private static void AppendMetadataName(StringBuilder builder, Type type)
    {
        if (type.IsGenericParameter)
        {
            builder.Append(type.Name);
            return;
        }

        if (type.HasElementType && type.GetElementType() is { } elementType)
        {
            AppendMetadataName(builder, elementType);
            if (type.IsArray)
            {
                int rank = type.GetArrayRank();
                builder.Append('[').Append(',', rank - 1).Append(']');
            }
            else if (type.IsByRef)
            {
                builder.Append('&');
            }
            else if (type.IsPointer)
            {
                builder.Append('*');
            }

            return;
        }

        if (type.IsConstructedGenericType)
        {
            AppendDefinitionName(builder, type.GetGenericTypeDefinition());
            builder.Append('<');
            Type[] args = type.GetGenericArguments();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                AppendMetadataName(builder, args[i]);
            }

            builder.Append('>');
            return;
        }

        AppendDefinitionName(builder, type);
    }

    private static void AppendDefinitionName(StringBuilder builder, Type type)
    {
        if (type.IsNested && type.DeclaringType is { } declaring)
        {
            AppendDefinitionName(builder, declaring);
            builder.Append('/').Append(type.Name);
            return;
        }

        if (!string.IsNullOrEmpty(type.Namespace))
        {
            builder.Append(type.Namespace).Append('.');
        }

        builder.Append(type.Name);
    }
}
