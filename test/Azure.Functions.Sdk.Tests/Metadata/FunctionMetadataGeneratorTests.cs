// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Reflection;
using System.Text.Json;
using Azure.Functions.Sdk.Metadata;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;

namespace Azure.Functions.Sdk.Tests.Metadata;

public sealed class FunctionMetadataGeneratorTests : IDisposable
{
    private static readonly string TestAssemblyPath = GetAssemblyLocation();
    private static readonly string ScriptFile = Path.GetFileName(TestAssemblyPath);

    private readonly MetadataLoadContext _context;
    private readonly Assembly _assembly;

    public FunctionMetadataGeneratorTests()
    {
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        IEnumerable<string> paths = Directory.GetFiles(Path.GetDirectoryName(TestAssemblyPath)!, "*.dll")
            .Concat(Directory.GetFiles(runtimeDirectory, "*.dll"))
            .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First());

        _context = new MetadataLoadContext(new PathAssemblyResolver(paths));
        _assembly = _context.LoadFromAssemblyPath(TestAssemblyPath);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void HttpFunction_WritesExpectedJson()
    {
        // Act
        string json = Generate<HttpFunctions>();

        // Assert
        string entryPoint = GetEntryPoint<HttpFunctions>(nameof(HttpFunctions.Run)).Replace("+", "\\u002B");
        string expected = $$"""
            [
              {
                "name": "HttpFunction",
                "scriptFile": "{{ScriptFile}}",
                "entryPoint": "{{entryPoint}}",
                "language": "dotnet-isolated",
                "properties": {
                  "IsCodeless": false
                },
                "bindings": [
                  {
                    "name": "req",
                    "direction": "In",
                    "type": "httpTrigger",
                    "authLevel": "Admin",
                    "methods": [
                      "get",
                      "Post"
                    ],
                    "route": "/api2",
                    "properties": {}
                  },
                  {
                    "name": "$return",
                    "type": "http",
                    "direction": "Out"
                  }
                ]
              }
            ]
            """;

        json.Replace("\r\n", "\n").Should().Be(expected.Replace("\r\n", "\n"));
    }

    [Fact]
    public void QueueFunction_MultipleOutputsOnReturnType()
    {
        // Act
        JsonElement function = GenerateSingle<QueueFunctions>();

        // Assert
        function.GetProperty("name").GetString().Should().Be("QueueFunction");
        JsonElement[] bindings = [.. function.GetProperty("bindings").EnumerateArray()];
        bindings.Should().HaveCount(3);

        bindings[0].GetProperty("name").GetString().Should().Be("message");
        bindings[0].GetProperty("type").GetString().Should().Be("queueTrigger");
        bindings[0].GetProperty("direction").GetString().Should().Be("In");
        bindings[0].GetProperty("queueName").GetString().Should().Be("input-queue");
        bindings[0].GetProperty("connection").GetString().Should().Be("MyConnection");
        bindings[0].GetProperty("dataType").GetString().Should().Be("String");

        bindings[1].GetProperty("name").GetString().Should().Be("QueueMessage");
        bindings[1].GetProperty("type").GetString().Should().Be("queue");
        bindings[1].GetProperty("direction").GetString().Should().Be("Out");
        bindings[1].GetProperty("queueName").GetString().Should().Be("output-queue");

        bindings[2].GetProperty("name").GetString().Should().Be("Blob");
        bindings[2].GetProperty("type").GetString().Should().Be("blob");
        bindings[2].GetProperty("direction").GetString().Should().Be("Out");
        bindings[2].GetProperty("blobPath").GetString().Should().Be("container/{queueTrigger}");
    }

    [Fact]
    public void BlobFunction_SdkTypeBinding_IsDeferred()
    {
        // Act
        JsonElement function = GenerateSingle<BlobFunctions>();

        // Assert
        JsonElement trigger = function.GetProperty("bindings")[0];
        trigger.GetProperty("type").GetString().Should().Be("blobTrigger");
        trigger.GetProperty("properties").GetProperty("supportsDeferredBinding").GetString().Should().Be("True");
        trigger.TryGetProperty("dataType", out _).Should().BeFalse();
    }

    [Fact]
    public void RetryFunction_WritesRetry()
    {
        // Act
        JsonElement function = GenerateSingle<RetryFunctions>();

        // Assert
        JsonElement retry = function.GetProperty("retry");
        retry.GetProperty("strategy").GetString().Should().Be("fixedDelay");
        retry.GetProperty("maxRetryCount").GetInt32().Should().Be(5);
        retry.GetProperty("delayInterval").GetString().Should().Be("00:00:10");
    }

    [Fact]
    public void MultipleOutputBindingsOnMethod_Throws()
    {
        // Arrange
        FunctionMetadataGenerator generator = new();
        Type type = GetType<InvalidFunctions>();

        // Act
        Action act = () => generator.GenerateFunctionMetadata(type).ToList();

        // Assert
        act.Should().Throw<FunctionsMetadataGenerationException>()
            .WithMessage("*Found multiple output bindings on method*");
    }

    [Fact]
    public void NonFunctionType_ReturnsEmpty()
    {
        // Arrange
        FunctionMetadataGenerator generator = new();

        // Act
        IEnumerable<SdkFunctionMetadata> functions = generator.GenerateFunctionMetadata(
            GetType<FunctionMetadataGeneratorTests>());

        // Assert
        functions.Should().BeEmpty();
    }

    private static string GetAssemblyLocation()
    {
#if NET
        return typeof(FunctionMetadataGeneratorTests).Assembly.Location;
#else
        return new Uri(typeof(FunctionMetadataGeneratorTests).Assembly.CodeBase!).LocalPath;
#endif
    }

    private static string GetEntryPoint<T>(string method) => $"{typeof(T).FullName}.{method}";

    private Type GetType<T>() => _assembly.GetType(typeof(T).FullName!, throwOnError: true)!;

    private string Generate<T>()
    {
        FunctionMetadataGenerator generator = new();
        return FunctionMetadataJsonWriter.Serialize(generator.GenerateFunctionMetadata(GetType<T>()));
    }

    private JsonElement GenerateSingle<T>()
    {
        using JsonDocument document = JsonDocument.Parse(Generate<T>());
        return document.RootElement.EnumerateArray().Should().ContainSingle().Subject.Clone();
    }

    public class HttpFunctions
    {
        [Function("HttpFunction")]
        public HttpResponseData Run(
            [HttpTrigger(AuthorizationLevel.Admin, "get", "Post", Route = "/api2")] HttpRequestData req)
            => throw new NotImplementedException();
    }

    public class QueueFunctions
    {
        [Function("QueueFunction")]
        public QueueOutputs Run([QueueTrigger("input-queue", Connection = "MyConnection")] string message)
            => throw new NotImplementedException();
    }

    public class QueueOutputs
    {
        [QueueOutput("output-queue")]
        public string? QueueMessage { get; set; }

        [BlobOutput("container/{queueTrigger}")]
        public string? Blob { get; set; }
    }

    public class BlobFunctions
    {
        [Function("BlobFunction")]
        public void Run([BlobTrigger("container/{name}")] global::Azure.Storage.Blobs.BlobClient client)
        {
        }
    }

    public class RetryFunctions
    {
        [Function("RetryFunction")]
        [FixedDelayRetry(5, "00:00:10")]
        public void Run([QueueTrigger("queue")] string message)
        {
        }
    }

    public class InvalidFunctions
    {
        [Function("InvalidFunction")]
        [QueueOutput("output-queue")]
        [BlobOutput("container/blob")]
        public string Run([QueueTrigger("queue")] string message) => message;
    }
}
