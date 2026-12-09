// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Text.Json;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Utilities.ProjectCreation;

namespace Azure.Functions.Sdk.Tests.Integration;

public partial class SdkEndToEndTests
{
    private const string FunctionMetadataFileName = "functions.metadata";

    private const string FSharpProgram = """
        module Program

        open Microsoft.Azure.Functions.Worker
        open Microsoft.Azure.Functions.Worker.Http
        open Microsoft.Extensions.Hosting

        type HttpFunctions() =
            [<Function("HttpFunction")>]
            member _.Run([<HttpTrigger(AuthorizationLevel.Anonymous, "get")>] req: HttpRequestData) : HttpResponseData =
                req.CreateResponse()

        [<EntryPoint>]
        let main _ =
            HostBuilder().ConfigureFunctionsWorkerDefaults().Build().Run()
            0
        """;

    private const string CSharpFunction = """
        using Microsoft.Azure.Functions.Worker;
        using Microsoft.Azure.Functions.Worker.Http;

        namespace MyFunctionApp;

        public class HttpFunctions
        {
            [Function("HttpFunction")]
            public HttpResponseData Run([HttpTrigger(AuthorizationLevel.Anonymous, "get")] HttpRequestData req)
                => req.CreateResponse();
        }
        """;

    private const string CSharpInvalidFunction = """
        using Microsoft.Azure.Functions.Worker;
        using Microsoft.Azure.Functions.Worker.Http;

        namespace MyFunctionApp;

        public class HttpFunctions
        {
            [Function("HttpFunction")]
            public Outputs Run([HttpTrigger(AuthorizationLevel.Anonymous, "get")] HttpRequestData req)
                => new();
        }

        public class Outputs
        {
            public HttpResponseData? First { get; set; }

            public HttpResponseData? Second { get; set; }
        }
        """;

    [Fact]
    public void FunctionMetadata_FSharp_BuildAndPublish()
    {
        // Arrange
        ProjectCreator project = CreateFSharpProject();

        // Act
        BuildOutput build = project.Build(restore: true);
        BuildOutput publish = project.Publish();

        // Assert
        build.Should().BeSuccessful().And.HaveNoErrors();
        publish.Should().BeSuccessful().And.HaveNoErrors();
        ValidateFunctionMetadata(
            project.GetOutputPath(FunctionMetadataFileName), "MyFunctionApp.dll", "Program+HttpFunctions.Run");
        ValidateFunctionMetadata(
            project.GetPublishPath(FunctionMetadataFileName), "MyFunctionApp.dll", "Program+HttpFunctions.Run");
    }

    [Fact]
    public void FunctionMetadata_FSharp_Clean()
    {
        // Arrange
        ProjectCreator project = CreateFSharpProject();
        project.Build(restore: true).Should().BeSuccessful();
        string intermediate = project.GetIntermediateOutputPath(FunctionMetadataFileName);
        string output = project.GetOutputPath(FunctionMetadataFileName);
        File.Exists(intermediate).Should().BeTrue();
        File.Exists(output).Should().BeTrue();

        // Act
        BuildOutput clean = project.Clean();

        // Assert
        clean.Should().BeSuccessful().And.HaveNoIssues();
        File.Exists(intermediate).Should().BeFalse();
        File.Exists(output).Should().BeFalse();
    }

    [Fact]
    public void FunctionMetadata_CSharp_Default_NotGenerated()
    {
        // Arrange
        ProjectCreator project = CreateCSharpProject(CSharpFunction);

        // Act
        BuildOutput build = project.Build(restore: true);

        // Assert
        build.Should().BeSuccessful().And.HaveNoIssues();
        project.TryGetPropertyValue("FunctionsEnableMetadataSourceGen", out string? sourceGen);
        sourceGen.Should().Be("true");
        File.Exists(project.GetIntermediateOutputPath(FunctionMetadataFileName)).Should().BeFalse();
        File.Exists(project.GetOutputPath(FunctionMetadataFileName)).Should().BeFalse();
    }

    [Fact]
    public void FunctionMetadata_CSharp_OptIn_Generated()
    {
        // Arrange
        ProjectCreator project = CreateCSharpProject(CSharpFunction)
            .Property("FunctionsGenerateMetadataFile", "true");

        // Act
        BuildOutput build = project.Build(restore: true);

        // Assert
        build.Should().BeSuccessful().And.HaveNoIssues();
        project.TryGetPropertyValue("FunctionsEnableMetadataSourceGen", out string? sourceGen);
        sourceGen.Should().Be("false");
        project.TryGetPropertyValue("FunctionsAutoRegisterGeneratedMetadataProvider", out string? autoRegister);
        autoRegister.Should().Be("false");
        ValidateFunctionMetadata(
            project.GetOutputPath(FunctionMetadataFileName), "MyFunctionApp.dll", "MyFunctionApp.HttpFunctions.Run");
    }

    [Fact]
    public void FunctionMetadata_InvalidFunction_Error()
    {
        // Arrange
        ProjectCreator project = CreateCSharpProject(CSharpInvalidFunction)
            .Property("FunctionsGenerateMetadataFile", "true");

        // Act
        BuildOutput build = project.Build(restore: true);

        // Assert
        build.Should().BeFailed().And.HaveSingleError()
            .Which.Code.Should().Be("AZFW0112");
    }

    private ProjectCreator CreateFSharpProject()
    {
        string path = Path.ChangeExtension(GetTempCsproj(), ".fsproj");
        return ProjectCreator.Templates.AzureFunctionsProject(path)
            .Property("AssemblyName", "MyFunctionApp")
            .ItemPackageReference(NugetPackage.Http)
            .ItemInclude("Compile", "Program.fs")
            .WriteSourceFile("Program.fs", FSharpProgram);
    }

    private ProjectCreator CreateCSharpProject(string function)
    {
        return ProjectCreator.Templates.AzureFunctionsProject(GetTempCsproj())
            .Property("AssemblyName", "MyFunctionApp")
            .Property("LangVersion", "latest")
            .ItemPackageReference(NugetPackage.Http)
            .WriteSourceFile("Program.cs", Resources.Program_Minimal_cs)
            .WriteSourceFile("HttpFunctions.cs", function);
    }

    private static void ValidateFunctionMetadata(string path, string scriptFile, string entryPoint)
    {
        File.Exists(path).Should().BeTrue();
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement function = document.RootElement.EnumerateArray().Should().ContainSingle().Subject;
        function.GetProperty("name").GetString().Should().Be("HttpFunction");
        function.GetProperty("scriptFile").GetString().Should().Be(scriptFile);
        function.GetProperty("entryPoint").GetString().Should().Be(entryPoint);
        function.GetProperty("language").GetString().Should().Be("dotnet-isolated");

        JsonElement[] bindings = [.. function.GetProperty("bindings").EnumerateArray()];
        bindings.Should().HaveCount(2);
        bindings[0].GetProperty("name").GetString().Should().Be("req");
        bindings[0].GetProperty("type").GetString().Should().Be("httpTrigger");
        bindings[1].GetProperty("name").GetString().Should().Be("$return");
        bindings[1].GetProperty("type").GetString().Should().Be("http");
    }
}
