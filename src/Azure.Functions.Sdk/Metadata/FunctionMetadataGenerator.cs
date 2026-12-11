// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// Generates function metadata by inspecting compiled assemblies with a <see cref="MetadataLoadContext"/>.
/// </summary>
/// <remarks>
/// This is used for languages which do not support the source generator, such as F#.
/// Assemblies are inspected as metadata only, they are never executed or loaded into the build process.
/// </remarks>
/// <param name="log">The optional logger to use.</param>
internal sealed class FunctionMetadataGenerator(TaskLoggingHelper? log = null)
{
    private const string FrameworkReferenceNameMetadata = "FrameworkReferenceName";

    private enum DataType
    {
        Undefined,
        String,
        Binary,
    }

    /// <summary>
    /// Generates function metadata for the given assembly and its references.
    /// </summary>
    /// <param name="assemblyPath">The path of the assembly to generate metadata for.</param>
    /// <param name="referencePaths">The references of the assembly.</param>
    /// <returns>The generated function metadata.</returns>
    /// <exception cref="FunctionsMetadataGenerationException">
    /// Thrown when a function definition is invalid.
    /// </exception>
    public IReadOnlyList<SdkFunctionMetadata> Generate(string assemblyPath, IEnumerable<ITaskItem> referencePaths)
    {
        Throw.IfNullOrEmpty(assemblyPath);
        Throw.IfNull(referencePaths);

        List<ITaskItem> references = [.. referencePaths];
        List<string> targets = [assemblyPath];
        targets.AddRange(references
            .Where(r => string.IsNullOrEmpty(r.GetMetadata(FrameworkReferenceNameMetadata)))
            .Select(r => r.ItemSpec));

        IEnumerable<string> resolverPaths = references.Select(r => r.ItemSpec)
            .Append(assemblyPath)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        using MetadataLoadContext context = new(new PathAssemblyResolver(resolverPaths));

        List<SdkFunctionMetadata> functions = [];
        foreach (string path in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string fileName = Path.GetFileName(path);
            try
            {
                Assembly assembly = context.LoadFromAssemblyPath(Path.GetFullPath(path));
                if (!ReferencesWorkerAbstractions(assembly))
                {
                    continue;
                }

                log?.LogMessage(MessageImportance.Low, Strings.FunctionMetadata_Collecting, fileName);
                functions.AddRange(GenerateFunctionMetadata(assembly));
            }
            catch (BadImageFormatException)
            {
                log?.LogMessage(MessageImportance.Low, Strings.FunctionMetadata_SkippingBadImage, fileName);
            }
            catch (FunctionsMetadataGenerationException ex)
            {
                throw new FunctionsMetadataGenerationException(
                    string.Format(Strings.FunctionMetadata_AssemblyFailed, fileName, ex.Message));
            }
            catch (Exception ex)
            {
                log?.LogWarning(Strings.FunctionMetadata_CouldNotEvaluate, fileName, ex.ToString());
            }
        }

        return functions;
    }

    /// <summary>
    /// Generates the function metadata for all types in an assembly.
    /// </summary>
    /// <param name="assembly">The assembly to inspect.</param>
    /// <returns>The function metadata.</returns>
    internal IEnumerable<SdkFunctionMetadata> GenerateFunctionMetadata(Assembly assembly)
    {
        List<SdkFunctionMetadata> functions = [];
        foreach (Type type in GetLoadableTypes(assembly))
        {
            SdkFunctionMetadata[] result = [.. GenerateFunctionMetadata(type)];
            if (result.Length > 0)
            {
                log?.LogMessage(
                    MessageImportance.Low,
                    Strings.FunctionMetadata_FoundFunctions,
                    result.Length,
                    type.GetReflectionFullName());
                functions.AddRange(result);
            }
        }

        return functions;
    }

    /// <summary>
    /// Generates the function metadata for all methods declared on a type.
    /// </summary>
    /// <param name="type">The type to inspect.</param>
    /// <returns>The function metadata.</returns>
    internal IEnumerable<SdkFunctionMetadata> GenerateFunctionMetadata(Type type)
    {
        List<SdkFunctionMetadata> functions = [];
        foreach (MethodInfo method in type.GetDeclaredMethods())
        {
            if (TryCreateFunctionMetadata(method, out SdkFunctionMetadata? metadata))
            {
                try
                {
                    foreach (IDictionary<string, object> binding in CreateBindingMetadata(method))
                    {
                        metadata.Bindings.Add(binding);
                    }

                    functions.Add(metadata);
                }
                catch (FunctionsMetadataGenerationException ex)
                {
                    throw new FunctionsMetadataGenerationException(
                        $"Failed to generate metadata for function '{metadata.Name}' (method '{GetMethodFullName(method)}'): {ex.Message}");
                }
            }
        }

        return functions;
    }

    private static bool ReferencesWorkerAbstractions(Assembly assembly)
    {
        return assembly.GetReferencedAssemblies().Any(a => string.Equals(
            a.Name, MetadataConstants.WorkerAbstractionsAssemblyName, StringComparison.Ordinal));
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null)!;
        }
    }

    private static bool TryCreateFunctionMetadata(MethodInfo method, [NotNullWhen(true)] out SdkFunctionMetadata? function)
    {
        function = null;
        SdkRetryOptions? retryOptions = null;

        foreach (CustomAttributeData attribute in method.GetCustomAttributesData())
        {
            if (attribute.IsAttribute(MetadataConstants.FunctionAttributeType))
            {
                string? functionName = attribute.ConstructorArguments.SingleOrDefault().Value?.ToString();
                if (string.IsNullOrEmpty(functionName))
                {
                    continue;
                }

                Type declaringType = method.DeclaringType!;
                function = new SdkFunctionMetadata
                {
                    Name = functionName,
                    ScriptFile = Path.GetFileName(declaringType.Assembly.Location),
                    EntryPoint = $"{declaringType.GetReflectionFullName()}.{method.Name}",
                    Language = MetadataConstants.Language,
                };

                function.Properties["IsCodeless"] = false;
            }
            else if (attribute.IsAttribute(MetadataConstants.FixedDelayRetryAttributeType))
            {
                IDictionary<string, object> properties = attribute.GetAllDefinedProperties();
                retryOptions = new SdkRetryOptions
                {
                    Strategy = "fixedDelay",
                    MaxRetryCount = (int)properties["maxRetryCount"],
                    DelayInterval = (string)properties["delayInterval"],
                };
            }
            else if (attribute.IsAttribute(MetadataConstants.ExponentialBackoffRetryAttributeType))
            {
                IDictionary<string, object> properties = attribute.GetAllDefinedProperties();
                retryOptions = new SdkRetryOptions
                {
                    Strategy = "exponentialBackoff",
                    MaxRetryCount = (int)properties["maxRetryCount"],
                    MinimumInterval = (string)properties["minimumInterval"],
                    MaximumInterval = (string)properties["maximumInterval"],
                };
            }
        }

        if (function is null)
        {
            return false;
        }

        function.Retry = retryOptions;
        return true;
    }

    private static List<IDictionary<string, object>> CreateBindingMetadata(MethodInfo method)
    {
        List<IDictionary<string, object>> bindings = [];

        foreach (ParameterInfo parameter in method.GetParameters())
        {
            foreach (CustomAttributeData attribute in parameter.GetCustomAttributesData())
            {
                if (IsFunctionBindingType(attribute))
                {
                    bindings.Add(BuildBindingMetadata(attribute, parameter.ParameterType, parameter.Name));
                }
            }
        }

        if (!TryAddOutputBindingFromMethod(bindings, method))
        {
            AddOutputBindingsFromReturnType(bindings, method);
        }

        return bindings;
    }

    private static bool TryAddOutputBindingFromMethod(List<IDictionary<string, object>> bindings, MethodInfo method)
    {
        bool found = false;
        foreach (CustomAttributeData attribute in method.GetCustomAttributesData())
        {
            if (IsOutputBindingType(attribute))
            {
                if (found)
                {
                    throw new FunctionsMetadataGenerationException(
                        $"Found multiple output bindings on method '{GetMethodFullName(method)}'. "
                        + "Please use an encapsulation to define the bindings in properties. For more information: https://aka.ms/dotnet-worker-poco-binding.");
                }

                bindings.Add(BuildBindingMetadata(attribute, attribute.AttributeType, MetadataConstants.ReturnBindingName));
                found = true;
            }
        }

        return found;
    }

    private static void AddOutputBindingsFromReturnType(List<IDictionary<string, object>> bindings, MethodInfo method)
    {
        Type? returnType = GetTaskElementType(method.ReturnType);
        if (returnType is null || returnType.IsType(MetadataConstants.VoidType))
        {
            return;
        }

        if (returnType.IsType(MetadataConstants.HttpResponseDataType))
        {
            AddHttpOutputBinding(bindings, MetadataConstants.ReturnBindingName);
            return;
        }

        if (returnType.IsGenericParameter)
        {
            throw new FunctionsMetadataGenerationException(
                $"Couldn't find the type definition '{returnType.GetMetadataName()}' for method '{GetMethodFullName(method)}'");
        }

        bool hasOutputModel = TryAddOutputBindingsFromProperties(bindings, returnType);

        // Special handling for HTTP results using POCOs/Types other than HttpResponseData.
        if (!hasOutputModel && bindings.Any(IsHttpTrigger))
        {
            AddHttpOutputBinding(bindings, MetadataConstants.ReturnBindingName);
        }
    }

    private static bool TryAddOutputBindingsFromProperties(List<IDictionary<string, object>> bindings, Type type)
    {
        bool foundHttpOutput = false;
        int beforeCount = bindings.Count;

        foreach (PropertyInfo property in type.GetDeclaredProperties())
        {
            IList<CustomAttributeData> attributes = property.GetCustomAttributesData();
            if (property.PropertyType.IsType(MetadataConstants.HttpResponseDataType)
                || attributes.Any(a => a.IsAttribute(MetadataConstants.HttpResultAttributeType)))
            {
                if (foundHttpOutput)
                {
                    throw new FunctionsMetadataGenerationException(
                        $"Found multiple public properties with type '{MetadataConstants.HttpResponseDataType}' defined in output type '{type.GetMetadataName()}'. "
                        + "Only one HTTP response binding type is supported in your return type definition.");
                }

                foundHttpOutput = true;
                AddHttpOutputBinding(bindings, property.Name);
                continue;
            }

            bool foundOutputAttribute = false;
            foreach (CustomAttributeData attribute in attributes)
            {
                if (IsOutputBindingType(attribute))
                {
                    if (foundOutputAttribute)
                    {
                        throw new FunctionsMetadataGenerationException(
                            $"Found multiple output attributes on property '{property.Name}' defined in the function return type '{type.GetMetadataName()}'. "
                            + "Only one output binding attribute is is supported on a property.");
                    }

                    foundOutputAttribute = true;
                    bindings.Add(BuildBindingMetadata(attribute, property.PropertyType, property.Name));
                }
            }
        }

        return bindings.Count > beforeCount;
    }

    private static bool IsHttpTrigger(IDictionary<string, object> binding)
    {
        return binding.TryGetValue("Type", out object? type)
            && string.Equals(type?.ToString(), MetadataConstants.HttpTriggerBindingType, StringComparison.Ordinal);
    }

    private static Type? GetTaskElementType(Type type)
    {
        if (type.IsType(MetadataConstants.TaskType))
        {
            return null;
        }

        if (type.IsConstructedGenericType && type.GetGenericTypeDefinition().IsType(MetadataConstants.TaskGenericType))
        {
            return type.GetGenericArguments()[0];
        }

        return type;
    }

    private static void AddHttpOutputBinding(List<IDictionary<string, object>> bindings, string name)
    {
        bindings.Add(new OrderedMap
        {
            ["Name"] = name,
            ["Type"] = "http",
            ["Direction"] = MetadataConstants.OutputBindingDirection,
        });
    }

    private static IDictionary<string, object> BuildBindingMetadata(
        CustomAttributeData attribute, Type parameterType, string? parameterName)
    {
        OrderedMap binding = [];
        Dictionary<string, object> bindingProperties = [];

        if (!string.IsNullOrEmpty(parameterName))
        {
            binding["Name"] = parameterName!;
        }

        string direction = IsOutputBindingType(attribute)
            ? MetadataConstants.OutputBindingDirection
            : MetadataConstants.InputBindingDirection;
        binding["Direction"] = direction;
        binding["Type"] = GetBindingType(attribute);

        // Deferred binding is only supported for input and trigger bindings.
        if (direction != MetadataConstants.OutputBindingDirection && SupportsDeferredBinding(attribute, parameterType))
        {
            bindingProperties[MetadataConstants.SupportsDeferredBindingProperty] = bool.TrueString;
        }
        else
        {
            DataType dataType = GetDataType(parameterType);
            if (dataType != DataType.Undefined)
            {
                binding["DataType"] = dataType.ToString();
            }
        }

        IDictionary<string, string> aliases = GetPropertyNameAliasMapping(attribute);
        foreach (KeyValuePair<string, object> property in attribute.GetAllDefinedProperties())
        {
            string name = aliases.TryGetValue(property.Key, out string? alias) ? alias : property.Key;
            binding.Add(name, property.Value);
        }

        // "IsBatched": true => "Cardinality": "Many", "IsBatched": false => "Cardinality": "One"
        if (binding.TryGetValue(MetadataConstants.IsBatchedKey, out object? isBatchedValue)
            && isBatchedValue is bool isBatched)
        {
            if (isBatched)
            {
                binding["Cardinality"] = "Many";
                if (!IsIterableCollection(parameterType, out DataType dataType))
                {
                    throw new FunctionsMetadataGenerationException(
                        "Function is configured to process events in batches but parameter type is not iterable. "
                        + $"Change parameter named '{parameterName}' to be an IEnumerable type or set 'IsBatched' to false on your '{attribute.AttributeType.Name.Replace("Attribute", string.Empty)}' attribute.");
                }

                if (dataType != DataType.Undefined)
                {
                    binding["DataType"] = dataType.ToString();
                }
            }
            else
            {
                binding["Cardinality"] = "One";
            }

            binding.Remove(MetadataConstants.IsBatchedKey);
        }

        binding["Properties"] = bindingProperties;
        return binding;
    }

    private static Dictionary<string, string> GetPropertyNameAliasMapping(CustomAttributeData attribute)
    {
        Dictionary<string, string> aliases = new(StringComparer.OrdinalIgnoreCase);
        foreach (PropertyInfo property in attribute.AttributeType.GetDeclaredProperties())
        {
            CustomAttributeData? aliasAttribute = property.GetCustomAttributesData()
                .FirstOrDefault(a => a.IsAttribute(MetadataConstants.BindingPropertyNameAttributeType));

            if (aliasAttribute is { ConstructorArguments: [{ Value: string alias }] })
            {
                aliases[property.Name] = alias;
            }
        }

        return aliases;
    }

    private static string GetBindingType(CustomAttributeData attribute)
    {
        string bindingType = attribute.AttributeType.Name
            .Replace("TriggerAttribute", "Trigger")
            .Replace("InputAttribute", string.Empty)
            .Replace("OutputAttribute", string.Empty)
            .Replace("Attribute", string.Empty);

        // The first character must be lower case for the scaling infrastructure to work correctly.
        return bindingType.Length == 0
            ? bindingType
            : char.ToLowerInvariant(bindingType[0]) + bindingType.Substring(1);
    }

    private static bool SupportsDeferredBinding(CustomAttributeData attribute, Type parameterType)
    {
        foreach (CustomAttributeData converterAttribute in attribute.AttributeType.GetCustomAttributesData())
        {
            if (!converterAttribute.IsAttribute(MetadataConstants.InputConverterAttributeType))
            {
                continue;
            }

            foreach (Type converter in GetTypeArguments(converterAttribute.ConstructorArguments))
            {
                if (DoesConverterSupportDeferredBinding(converter, parameterType))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool DoesConverterSupportDeferredBinding(Type converter, Type parameterType)
    {
        IList<CustomAttributeData> attributes = converter.GetCustomAttributesData();
        if (!attributes.Any(a => a.IsAttribute(MetadataConstants.SupportsDeferredBindingAttributeType)))
        {
            return false;
        }

        List<CustomAttributeData> targetTypes = [.. attributes
            .Where(a => a.IsAttribute(MetadataConstants.SupportedTargetTypeAttributeType))];

        // A converter which supports deferred binding but advertises no types supports all types.
        if (targetTypes.Count == 0)
        {
            return true;
        }

        string parameterTypeName = parameterType.GetMetadataName();
        return targetTypes.SelectMany(a => GetTypeArguments(a.ConstructorArguments))
            .Any(t => string.Equals(t.GetMetadataName(), parameterTypeName, StringComparison.Ordinal));
    }

    private static IEnumerable<Type> GetTypeArguments(IEnumerable<CustomAttributeTypedArgument> arguments)
    {
        foreach (CustomAttributeTypedArgument argument in arguments)
        {
            if (argument.Value is Type type)
            {
                yield return type;
            }
            else if (argument.Value is ReadOnlyCollection<CustomAttributeTypedArgument> array)
            {
                foreach (Type element in GetTypeArguments(array))
                {
                    yield return element;
                }
            }
        }
    }

    private static bool IsOutputBindingType(CustomAttributeData attribute)
        => HasBaseType(attribute.AttributeType, MetadataConstants.OutputBindingAttributeType);

    private static bool IsFunctionBindingType(CustomAttributeData attribute)
        => HasBaseType(attribute.AttributeType, MetadataConstants.BindingAttributeType);

    private static bool HasBaseType(Type type, string baseTypeName)
    {
        for (Type? current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsType(baseTypeName))
            {
                return true;
            }
        }

        return false;
    }

    private static DataType GetDataType(Type type)
    {
        if (type.IsType(MetadataConstants.StringType))
        {
            return DataType.String;
        }

        if (type.IsType(MetadataConstants.ByteArrayType) || type.IsType(MetadataConstants.ReadOnlyMemoryOfBytesType))
        {
            return DataType.Binary;
        }

        return DataType.Undefined;
    }

    private static bool IsIterableCollection(Type type, out DataType dataType)
    {
        dataType = DataType.Undefined;
        if (type.IsArray && !type.IsType(MetadataConstants.ByteArrayType))
        {
            dataType = GetDataType(type.GetElementType()!);
            return true;
        }

        if (IsMappingType(type))
        {
            return false;
        }

        if (type.IsType(MetadataConstants.StringType)
            || !(type.IsType(MetadataConstants.IEnumerableType)
                || type.GetInterfaces().Any(i => i.IsType(MetadataConstants.IEnumerableType))))
        {
            return false;
        }

        if (GetEnumerableElementType(type) is { IsGenericParameter: false } elementType)
        {
            dataType = GetDataType(elementType);
        }

        return true;
    }

    private static Type? GetEnumerableElementType(Type type)
    {
        static bool IsEnumerableOfT(Type t)
            => t.IsConstructedGenericType && t.GetGenericTypeDefinition().IsType(MetadataConstants.IEnumerableGenericType);

        if (IsEnumerableOfT(type))
        {
            return type.GetGenericArguments()[0];
        }

        return type.GetInterfaces().FirstOrDefault(IsEnumerableOfT)?.GetGenericArguments()[0];
    }

    private static bool IsMappingType(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            Type definition = current.IsConstructedGenericType ? current.GetGenericTypeDefinition() : current;
            if (definition.IsType(MetadataConstants.LookupGenericType)
                || definition.IsType(MetadataConstants.DictionaryGenericType)
                || definition.GetInterfaces().Any(IsOpenEnumerableOfKeyValuePair))
            {
                return true;
            }
        }

        return false;
    }

    // Matches IEnumerable<KeyValuePair<TKey, TValue>>, where TKey and TValue are generic parameters.
    private static bool IsOpenEnumerableOfKeyValuePair(Type type)
    {
        if (!type.IsConstructedGenericType
            || !type.GetGenericTypeDefinition().IsType(MetadataConstants.IEnumerableGenericType))
        {
            return false;
        }

        Type element = type.GetGenericArguments()[0];
        return element.IsConstructedGenericType
            && element.GetGenericTypeDefinition().IsType(MetadataConstants.KeyValuePairGenericType)
            && element.GetGenericArguments().All(a => a.IsGenericParameter);
    }

    private static string GetMethodFullName(MethodInfo method)
    {
        string parameters = string.Join(",", method.GetParameters().Select(p => p.ParameterType.GetMetadataName()));
        return $"{method.ReturnType.GetMetadataName()} {method.DeclaringType?.GetMetadataName()}::{method.Name}({parameters})";
    }
}
