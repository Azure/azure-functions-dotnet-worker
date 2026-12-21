// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Reflection.PortableExecutable;
using Mono.Cecil;
using Metadata = System.Reflection.Metadata;
using static Azure.Functions.Sdk.Tests.AssemblyScannerTestFixtures;

namespace Azure.Functions.Sdk.Tests;

public class FunctionsAssemblyScannerStartupTests
{
    [Fact]
    public void GetWebJobsReferences_FunctionsStartupAttributeWithoutAttributeAssembly_IsDiscovered()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.FunctionsStartup", directory.Path);

        WebJobsReference reference = FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath).Single();

        reference.Name.Should().Be("ExternalFunctionsStartup");
        reference.TypeName.Should().StartWith("TestExtension.ExternalFunctionsStartup, TestExtension.FunctionsStartup");
        reference.HintPath.Should().Be("./.azurefunctions/TestExtension.FunctionsStartup.dll");
    }

    [Fact]
    public void GetWebJobsReferences_WebJobsStartupAttribute_UsesProvidedName()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.NamedStartup", directory.Path);

        WebJobsReference reference = FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath).Single();

        reference.Name.Should().Be("MyExplicitName");
        reference.TypeName.Should().StartWith("TestExtension.Startup, TestExtension.NamedStartup");
        reference.HintPath.Should().Be("./.azurefunctions/TestExtension.NamedStartup.dll");
    }

    [Fact]
    public void GetWebJobsReferences_ClosedGenericStartupTypes_UseStartupNames()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.GenericStartupNames", directory.Path);

        IReadOnlyList<WebJobsReference> references = FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath);

        references.Select(reference => reference.Name).Should().Equal(
            "GenericWebJobsStartup`1", "Generic", "Explicit", "NestedStartup`1", "Nested", "Complex", "Dictionary`2");
    }

    [Fact]
    public void GetWebJobsReferences_ClosedGenericStartupTypes_QualifyOnlyTheOuterType()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.GenericStartupNames", directory.Path);
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader peReader = new(stream);
        Metadata.MetadataReader reader = Metadata.PEReaderExtensions.GetMetadataReader(peReader);
        string assemblyName = reader.GetAssemblyDefinition().GetAssemblyName().FullName;
        string[] expectedTypeNames = reader.GetAssemblyDefinition().GetCustomAttributes()
            .Select(handle => reader.GetCustomAttribute(handle))
            .Where(attribute => reader.GetAttributeTypeName(attribute) is
                "TestExtension.OneArgumentStartupAttribute" or "Microsoft.Azure.WebJobs.Hosting.WebJobsStartupAttribute")
            .Select(attribute => (string)attribute.DecodeArguments().FixedArguments[0].Value!)
            .Select(typeName => typeName.StartsWith("TestExtension.", StringComparison.Ordinal)
                ? $"{typeName}, {assemblyName}"
                : typeName)
            .ToArray();

        IReadOnlyList<WebJobsReference> references = FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath);

        references.Select(reference => reference.TypeName).Should().Equal(expectedTypeNames);
    }

    [Fact]
    public void GetWebJobsReferences_LocalConstructedGenericBase_IsDiscovered()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.GenericStartup", directory.Path);

        WebJobsReference reference = FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath).Should().ContainSingle().Subject;

        reference.Name.Should().Be("LocalGenericStartup");
        reference.TypeName.Should().StartWith("TestExtension.LocalGenericStartup, TestExtension.GenericStartup");
        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void GetWebJobsReferences_CyclicGenericBase_ReleasesAssembly()
    {
        using TempDirectory directory = new();
        string assemblyPath = Path.Combine(directory.Path, "TestExtension.GenericStartup.dll");
        using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(ExtensionPath("TestExtension.GenericStartup")))
        {
            TypeDefinition baseAttribute = assembly.MainModule.Types.Single(
                type => type.Name == "LocalStartupBaseAttribute`1");
            GenericInstanceType cyclicBase = new(baseAttribute);
            cyclicBase.GenericArguments.Add(assembly.MainModule.TypeSystem.String);
            baseAttribute.BaseType = cyclicBase;
            assembly.Write(assemblyPath);
        }

        FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath).Should().BeEmpty();

        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void GetWebJobsReferences_IgnoresUnusedEnumNamedArguments()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.NamedArguments", directory.Path);

        IReadOnlyList<WebJobsReference> references = FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath);

        references.Select(reference => reference.Name).Should().BeEquivalentTo(
            "PropertyStartup", "FieldStartup", "Explicit", "Default");
        references.Select(reference => reference.TypeName.Split(',')[0]).Should().BeEquivalentTo(
            "TestExtension.PropertyStartup", "TestExtension.FieldStartup",
            "TestExtension.NamedStartup", "TestExtension.DefaultStartup");
        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void GetWebJobsReferences_MissingForwardedDestination_ReleasesAssemblies()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.ForwardedStartup", directory.Path);
        string facadePath = CopyExtension(
            "TestExtension.StartupAttributes.Forwarder", directory.Path, "TestExtension.StartupAttributes");

        FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath).Should().BeEmpty();

        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream facadeFile = File.Open(facadePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void GetWebJobsReferences_CyclicForwarders_ReleasesAssemblies()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.ExternalStartup", directory.Path);
        string firstPath = Path.Combine(directory.Path, "TestExtension.StartupAttributes.dll");
        string secondPath = Path.Combine(directory.Path, "CyclicAttributes.dll");
        CreateCyclicForwarderAssembly(firstPath, "TestExtension.StartupAttributes", "CyclicAttributes");
        CreateCyclicForwarderAssembly(secondPath, "CyclicAttributes", "TestExtension.StartupAttributes");

        FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath).Should().BeEmpty();

        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream firstFile = File.Open(firstPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream secondFile = File.Open(secondPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetWebJobsReferences_InvalidFixedArgumentBlob_ReleasesForwardedAssemblies(bool truncated)
    {
        using TempDirectory directory = new();
        string assemblyPath = Path.Combine(directory.Path, "TestExtension.ExternalStartup.dll");
        using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(ExtensionPath("TestExtension.ExternalStartup")))
        {
            CustomAttribute attribute = assembly.CustomAttributes.Single(
                candidate => candidate.AttributeType.FullName == "TestExtension.ExternalStartupAttribute");
            int index = assembly.CustomAttributes.IndexOf(attribute);
            assembly.CustomAttributes[index] = new CustomAttribute(
                attribute.Constructor, truncated ? [1, 0] : [0, 0]);
            assembly.Write(assemblyPath);
        }

        string facadePath = CopyExtension(
            "TestExtension.StartupAttributes.Forwarder", directory.Path, "TestExtension.StartupAttributes");
        string destinationPath = CopyExtension("TestExtension.MovedStartupAttributes", directory.Path);

        Action scan = () => FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath);
        scan.Should().Throw<BadImageFormatException>();

        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream facadeFile = File.Open(facadePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream destinationFile = File.Open(destinationPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void GetWebJobsReferences_ReleasesAssemblyAndResolvedDependencies()
    {
        using TempDirectory directory = new();
        string assemblyPath = CopyExtension("TestExtension.ExternalStartup", directory.Path);
        string dependencyPath = CopyExtension("TestExtension.StartupAttributes", directory.Path);

        IEnumerable<WebJobsReference> references = FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath);
        using (File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (File.Open(dependencyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            references.Single().Name.Should().Be("ExternalFunctionsStartup");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetWebJobsReferences_ReleasesAssemblyAndResolvedDependencies_WhenConstructorIsInvalid(
        bool hasUnsupportedParameter)
    {
        using TempDirectory directory = new();
        string assemblyPath = Path.Combine(directory.Path, "Consumer.dll");
        string dependencyPath = Path.Combine(directory.Path, "CustomAttributes.dll");
        CreateInvalidStartupConsumerAssembly(assemblyPath, dependencyPath, hasUnsupportedParameter);

        Action scan = () => FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath);
        scan.Should().Throw<InvalidOperationException>();

        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream dependencyFile = File.Open(dependencyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private static void CreateCyclicForwarderAssembly(string assemblyPath, string assemblyName, string destinationName)
    {
        using AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition(assemblyName, new Version(1, 0)), assemblyName, ModuleKind.Dll);
        ModuleDefinition module = assembly.MainModule;
        AssemblyNameReference destination = new(destinationName, new Version(1, 0));
        module.AssemblyReferences.Add(destination);
        module.ExportedTypes.Add(new ExportedType("TestExtension", "ExternalStartupAttribute", module, destination)
        {
            IsPublic = true,
            IsForwarder = true,
        });
        assembly.Write(assemblyPath);
    }

    private static void CreateInvalidStartupConsumerAssembly(
        string assemblyPath, string dependencyPath, bool hasUnsupportedParameter)
    {
        using AssemblyDefinition dependency = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("CustomAttributes", new Version(1, 0)),
            "CustomAttributes",
            ModuleKind.Dll);
        ModuleDefinition dependencyModule = dependency.MainModule;
        AssemblyNameReference functionsExtensions = new("Microsoft.Azure.Functions.Extensions", new Version(1, 0));
        dependencyModule.AssemblyReferences.Add(functionsExtensions);
        TypeReference baseAttribute = new(
            "Microsoft.Azure.Functions.Extensions.DependencyInjection", "FunctionsStartupAttribute",
            dependencyModule, functionsExtensions);
        TypeDefinition derivedAttribute = new(
            "Custom", "DerivedStartupAttribute",
            Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class, baseAttribute);
        dependencyModule.Types.Add(derivedAttribute);
        dependency.Write(dependencyPath);

        using AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("Consumer", new Version(1, 0)), "Consumer", ModuleKind.Dll);
        ModuleDefinition module = assembly.MainModule;
        // These nonexistent constructors cannot be expressed by a valid C# fixture.
        MethodReference constructor = new(".ctor", module.TypeSystem.Void, module.ImportReference(derivedAttribute))
        {
            HasThis = true,
        };
        CustomAttribute attribute = new(constructor);
        if (hasUnsupportedParameter)
        {
            constructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
            attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "NotAType"));
        }

        assembly.CustomAttributes.Add(attribute);
        assembly.Write(assemblyPath);
    }
}
