// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using Mono.Cecil;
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

    [Fact]
    public void GetWebJobsReferences_ReleasesAssemblyAndResolvedDependencies_WhenConstructorIsInvalid()
    {
        using TempDirectory directory = new();
        string assemblyPath = Path.Combine(directory.Path, "Consumer.dll");
        string dependencyPath = Path.Combine(directory.Path, "CustomAttributes.dll");
        CreateInvalidStartupConsumerAssembly(assemblyPath, dependencyPath);

        Action scan = () => FunctionsAssemblyScanner.GetWebJobsReferences(assemblyPath);
        scan.Should().Throw<InvalidOperationException>();

        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream dependencyFile = File.Open(dependencyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private static void CreateInvalidStartupConsumerAssembly(string assemblyPath, string dependencyPath)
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
        // The nonexistent parameterless constructor cannot be expressed by a valid C# fixture.
        MethodReference constructor = new(".ctor", module.TypeSystem.Void, module.ImportReference(derivedAttribute))
        {
            HasThis = true,
        };
        CustomAttribute attribute = new(constructor);

        assembly.CustomAttributes.Add(attribute);
        assembly.Write(assemblyPath);
    }
}
