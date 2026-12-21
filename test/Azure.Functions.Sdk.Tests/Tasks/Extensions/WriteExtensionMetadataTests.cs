// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.Functions.Sdk.Tests;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using static Azure.Functions.Sdk.Tests.AssemblyScannerTestFixtures;

namespace Azure.Functions.Sdk.Tasks.Extensions.Tests;

public class WriteExtensionMetadataTests
{
    private const string ExtensionJsonPath = "extensions.json";
    private readonly MockFileSystem _fileSystem = new();

    private WriteExtensionMetadata CreateTask(ITaskItem[]? extensionReferences = null)
    {
        return new(_fileSystem)
        {
            OutputPath = ExtensionJsonPath,
            ExtensionReferences = extensionReferences ?? [],
            BuildEngine = Mock.Of<IBuildEngine>(),
        };
    }

    [Fact]
    public void Canceled_ReturnsFalse()
    {
        using WriteExtensionMetadata task = CreateTask();
        task.Cancel(); // Cancel before execution
        bool result = task.Execute();
        result.Should().BeFalse();
    }

    [Fact]
    public void NoExtensions_EmptyJson()
    {
        using WriteExtensionMetadata task = CreateTask();
        bool result = task.Execute();

        result.Should().BeTrue();
        ValidateExtensionJson();
    }

    [Fact]
    public void HashMatch_SkipsRun()
    {
        using WriteExtensionMetadata task = CreateTask();
        task.Execute().Should().BeTrue(); // generate hash

        DateTime time = _fileSystem.File.GetLastWriteTimeUtc(ExtensionJsonPath);

        bool result = task.Execute(); // run again, should skip
        result.Should().BeTrue();
        _fileSystem.File.GetLastWriteTimeUtc(ExtensionJsonPath).Should().Be(time);
    }

    [Fact]
    public void HashMismatch_WritesJson()
    {
        using WriteExtensionMetadata task = CreateTask();
        _fileSystem.File.WriteAllText(ExtensionJsonPath, "invalid hash");
        DateTime time = _fileSystem.File.GetLastWriteTimeUtc(ExtensionJsonPath);

        Thread.Sleep(50); // ensure file system timestamp changes
        bool result = task.Execute(); // run again, should regenerate
        result.Should().BeTrue();
        _fileSystem.File.GetLastWriteTimeUtc(ExtensionJsonPath).Should().BeAfter(time);
    }

    [Fact]
    public void ExcludedReferenceChange_InvalidatesHash()
    {
        string dependencyPath = _fileSystem.Path.GetFullPath("CustomAttributes.dll");
        _fileSystem.AddFile(dependencyPath, new MockFileData(string.Empty));
        TaskItem dependency = new(dependencyPath);
        dependency.SetMetadata("NuGetPackageId", "Microsoft.Extensions.CustomAttributes");
        using WriteExtensionMetadata task = CreateTask([dependency]);
        task.Execute().Should().BeTrue();
        string originalHash = _fileSystem.File.ReadAllText(ExtensionJsonPath + ".hash");

        _fileSystem.File.SetLastWriteTimeUtc(
            dependencyPath, _fileSystem.File.GetLastWriteTimeUtc(dependencyPath).AddMinutes(1));

        task.Execute().Should().BeTrue();
        _fileSystem.File.ReadAllText(ExtensionJsonPath + ".hash").Should().NotBe(originalHash);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolvesStartupAttributeFromOtherExtensionReference(bool excludeDependencyFromScan)
    {
        using TempDirectory directory = new();
        string consumerDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "consumer")).FullName;
        string dependencyDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "dependency")).FullName;
        string assemblyPath = CopyExtension("TestExtension.ExternalStartup", consumerDirectory);
        string dependencyPath = CopyExtension("TestExtension.StartupAttributes", dependencyDirectory);

        TaskItem dependency = new(dependencyPath);
        if (excludeDependencyFromScan)
        {
            dependency.SetMetadata("NuGetPackageId", "Microsoft.Extensions.CustomAttributes");
        }

        string outputPath = Path.Combine(directory.Path, "extensions.json");
        using WriteExtensionMetadata task = new()
        {
            OutputPath = outputPath,
            ExtensionReferences = [new TaskItem(assemblyPath), dependency],
            BuildEngine = Mock.Of<IBuildEngine>(),
        };

        task.Execute().Should().BeTrue();

        using JsonDocument metadata = JsonDocument.Parse(File.ReadAllText(outputPath));
        JsonElement startup = metadata.RootElement.GetProperty("extensions").EnumerateArray().Should().ContainSingle().Subject;
        startup.GetProperty("name").GetString().Should().Be("ExternalFunctionsStartup");
        startup.GetProperty("typeName").GetString().Should().StartWith(
            "TestExtension.ExternalFunctionsStartup, TestExtension.ExternalStartup");

        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream dependencyFile = File.Open(dependencyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void ResolvesForwardedStartupAttributesFromOtherExtensionReferences()
    {
        using TempDirectory directory = new();
        string consumerDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "consumer")).FullName;
        string facadeDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "facade")).FullName;
        string destinationDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "destination")).FullName;
        string assemblyPath = CopyExtension("TestExtension.ForwardedStartup", consumerDirectory);
        string facadePath = CopyExtension(
            "TestExtension.StartupAttributes.Forwarder", facadeDirectory, "TestExtension.StartupAttributes");
        string destinationPath = CopyExtension("TestExtension.MovedStartupAttributes", destinationDirectory);
        TaskItem facade = new(facadePath);
        TaskItem destination = new(destinationPath);
        facade.SetMetadata("NuGetPackageId", "Microsoft.Extensions.StartupFacade");
        destination.SetMetadata("NuGetPackageId", "Microsoft.Extensions.StartupDestination");
        string outputPath = Path.Combine(directory.Path, "extensions.json");
        using WriteExtensionMetadata task = new()
        {
            OutputPath = outputPath,
            ExtensionReferences = [new TaskItem(assemblyPath), facade, destination],
            BuildEngine = Mock.Of<IBuildEngine>(),
        };

        task.Execute().Should().BeTrue();

        using JsonDocument metadata = JsonDocument.Parse(File.ReadAllText(outputPath));
        JsonElement[] startups = metadata.RootElement.GetProperty("extensions").EnumerateArray().ToArray();
        startups.Select(startup => startup.GetProperty("name").GetString()).Should().BeEquivalentTo(
            "ForwardedStartup", "NestedForwardedStartup");
        startups.Select(startup => startup.GetProperty("typeName").GetString()!.Split(',')[0]).Should().BeEquivalentTo(
            "TestExtension.ForwardedStartup", "TestExtension.NestedForwardedStartup");
        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream facadeFile = File.Open(facadePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream destinationFile = File.Open(destinationPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolvesConstructedGenericBaseFromOtherExtensionReference(bool forwarded)
    {
        using TempDirectory directory = new();
        string consumerDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "consumer")).FullName;
        string dependencyDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "dependency")).FullName;
        string assemblyPath = CopyExtension("TestExtension.GenericStartup", consumerDirectory);
        string dependencyPath = forwarded
            ? CopyExtension("TestExtension.StartupAttributes.Forwarder", dependencyDirectory, "TestExtension.StartupAttributes")
            : CopyExtension("TestExtension.StartupAttributes", dependencyDirectory);
        TaskItem dependency = new(dependencyPath);
        dependency.SetMetadata("NuGetPackageId", "Microsoft.Extensions.StartupAttributes");
        List<ITaskItem> references = [new TaskItem(assemblyPath), dependency];
        string? destinationPath = null;
        if (forwarded)
        {
            string destinationDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "destination")).FullName;
            destinationPath = CopyExtension("TestExtension.MovedStartupAttributes", destinationDirectory);
            TaskItem destination = new(destinationPath);
            destination.SetMetadata("NuGetPackageId", "Microsoft.Extensions.StartupDestination");
            references.Add(destination);
        }

        string outputPath = Path.Combine(directory.Path, "extensions.json");
        using WriteExtensionMetadata task = new()
        {
            OutputPath = outputPath,
            ExtensionReferences = [.. references],
            BuildEngine = Mock.Of<IBuildEngine>(),
        };

        task.Execute().Should().BeTrue();

        using JsonDocument metadata = JsonDocument.Parse(File.ReadAllText(outputPath));
        JsonElement[] startups = metadata.RootElement.GetProperty("extensions").EnumerateArray().ToArray();
        startups.Select(startup => startup.GetProperty("name").GetString()).Should().BeEquivalentTo(
            "LocalGenericStartup", "ExternalGenericStartup");
        startups.Select(startup => startup.GetProperty("typeName").GetString()!.Split(',')[0]).Should().BeEquivalentTo(
            "TestExtension.LocalGenericStartup", "TestExtension.ExternalGenericStartup");
        using FileStream assemblyFile = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream dependencyFile = File.Open(dependencyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using FileStream? destinationFile = destinationPath is not null
            ? File.Open(destinationPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            : null;
    }

    private void ValidateExtensionJson(params WebJobsPackage[] expectedPackages)
    {
        _fileSystem.FileExists(ExtensionJsonPath).Should().BeTrue("extensions.json should exist.");
        string extensionsJson = _fileSystem.File.ReadAllText(ExtensionJsonPath);

        WebJobsExtensions? metadata = JsonSerializer.Deserialize<WebJobsExtensions>(extensionsJson);
        metadata.Should().NotBeNull("extensions.json should deserialize correctly.");

        metadata!.Extensions.Should().HaveCount(expectedPackages.Length);
        foreach (WebJobsPackage pkg in expectedPackages)
        {
            metadata.Extensions.Should().ContainSingle(e =>
                string.Equals(e.Name, pkg.ExtensionName, StringComparison.OrdinalIgnoreCase));
        }
    }

    private class WebJobsExtensions
    {
        [JsonPropertyName("extensions")]
        public List<Extension> Extensions { get; set; } = [];

        public class Extension
        {
            [JsonPropertyName("name")]
            public string Name { get; set; } = string.Empty;
        }
    }
}
