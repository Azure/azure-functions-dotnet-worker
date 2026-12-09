// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// Extensions for reading <see cref="CustomAttributeData"/> without instantiating the attribute.
/// </summary>
internal static class CustomAttributeDataExtensions
{
    private const BindingFlags DeclaredMembers = BindingFlags.DeclaredOnly | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    /// <summary>
    /// Gets all properties defined by an attribute: default values (via DefaultValueAttribute),
    /// constructor arguments (keyed by parameter name), and named property arguments.
    /// </summary>
    /// <param name="attribute">The attribute data.</param>
    /// <returns>A dictionary of property names to values.</returns>
    /// <remarks>
    /// To avoid needing to instantiate any types, this assumes constructor argument names equal property names.
    /// </remarks>
    public static IDictionary<string, object> GetAllDefinedProperties(this CustomAttributeData attribute)
    {
        OrderedMap properties = [];
        LoadDefaultProperties(properties, attribute);
        LoadConstructorArguments(properties, attribute);
        LoadNamedProperties(properties, attribute);
        return properties;
    }

    /// <summary>
    /// Gets the declared properties of a type, regardless of visibility.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The declared properties.</returns>
    public static PropertyInfo[] GetDeclaredProperties(this Type type) => type.GetProperties(DeclaredMembers);

    /// <summary>
    /// Gets the declared methods of a type, regardless of visibility.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The declared methods.</returns>
    public static MethodInfo[] GetDeclaredMethods(this Type type) => type.GetMethods(DeclaredMembers);

    /// <summary>
    /// Checks if the attribute type matches the given metadata name.
    /// </summary>
    /// <param name="attribute">The attribute data.</param>
    /// <param name="metadataName">The metadata name of the attribute type.</param>
    /// <returns><c>true</c> if the attribute is of the given type.</returns>
    public static bool IsAttribute(this CustomAttributeData attribute, string metadataName)
        => attribute.AttributeType.IsType(metadataName);

    private static void LoadDefaultProperties(IDictionary<string, object> properties, CustomAttributeData attribute)
    {
        foreach (PropertyInfo property in attribute.AttributeType.GetDeclaredProperties())
        {
            CustomAttributeData? defaultValue = property.GetCustomAttributesData()
                .SingleOrDefault(a => a.IsAttribute(MetadataConstants.DefaultValueAttributeType));

            if (defaultValue is { ConstructorArguments: [{ Value: { } value }] })
            {
                properties[property.Name] = value;
            }
        }
    }

    private static void LoadConstructorArguments(IDictionary<string, object> properties, CustomAttributeData attribute)
    {
        ParameterInfo[] parameters = attribute.Constructor.GetParameters();
        for (int i = 0; i < attribute.ConstructorArguments.Count && i < parameters.Length; i++)
        {
            CustomAttributeTypedArgument argument = attribute.ConstructorArguments[i];
            if (parameters[i].Name is not { } name || argument.Value is null)
            {
                continue;
            }

            properties[name] = GetEnrichedValue(argument);
        }
    }

    private static void LoadNamedProperties(IDictionary<string, object> properties, CustomAttributeData attribute)
    {
        foreach (CustomAttributeNamedArgument argument in attribute.NamedArguments)
        {
            if (argument.IsField || argument.TypedValue.Value is null)
            {
                continue;
            }

            properties[argument.MemberName] = GetEnrichedValue(argument.TypedValue);
        }
    }

    private static object GetEnrichedValue(CustomAttributeTypedArgument argument)
    {
        object value = argument.Value!;
        if (value is ReadOnlyCollection<CustomAttributeTypedArgument> array)
        {
            return array.Select(element => element.Value).ToArray();
        }

        if (argument.ArgumentType.IsEnum && TryGetEnumName(argument.ArgumentType, value, out string? name))
        {
            return name;
        }

        return value;
    }

    private static bool TryGetEnumName(Type enumType, object value, [NotNullWhen(true)] out string? name)
    {
        foreach (FieldInfo field in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (Equals(field.GetRawConstantValue(), value))
            {
                name = field.Name;
                return true;
            }
        }

        name = null;
        return false;
    }
}
