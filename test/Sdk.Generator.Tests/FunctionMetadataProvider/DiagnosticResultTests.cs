// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Sdk.Generator.Tests;
using Microsoft.Azure.Functions.Worker.Sdk.Generators;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Microsoft.Azure.Functions.Sdk.Generator.FunctionMetadataProvider.Tests
{
    public partial class FunctionMetadataProviderGeneratorTests
    {
        public class DiagnosticResultTests
        {
            private Assembly[] referencedExtensionAssemblies;

            public DiagnosticResultTests()
            {
                var abstractionsExtension = Assembly.LoadFrom("Microsoft.Azure.Functions.Worker.Extensions.Abstractions.dll");
                var httpExtension = Assembly.LoadFrom("Microsoft.Azure.Functions.Worker.Extensions.Http.dll");
                var blobExtension = Assembly.LoadFrom("Microsoft.Azure.Functions.Worker.Extensions.Storage.Blobs.dll");
                var queueExtension = Assembly.LoadFrom("Microsoft.Azure.Functions.Worker.Extensions.Storage.Queues.dll");
                var loggerExtension = typeof(NullLogger).Assembly;
                var hostingExtension = typeof(HostBuilder).Assembly;
                var diExtension = typeof(DefaultServiceProviderFactory).Assembly;
                var hostingAbExtension = typeof(IHost).Assembly;
                var diAbExtension = typeof(IServiceCollection).Assembly;

                referencedExtensionAssemblies = new[]
                {
                    abstractionsExtension,
                    httpExtension,
                    blobExtension,
                    queueExtension,
                    loggerExtension,
                    hostingExtension,
                    hostingAbExtension,
                    diExtension,
                    diAbExtension
                };
            }

            [Theory]
            [InlineData(LanguageVersion.CSharp7_3)]
            [InlineData(LanguageVersion.CSharp8)]
            [InlineData(LanguageVersion.CSharp9)]
            [InlineData(LanguageVersion.CSharp10)]
            [InlineData(LanguageVersion.CSharp11)]
            [InlineData(LanguageVersion.Latest)]
            public async Task MultipleOutputBindingsOnMethodFails(LanguageVersion languageVersion)
            {
                var inputCode = @"using System;
                using System.Net;
                using System.Collections;
                using System.Collections.Generic;
                using System.Linq;
                using System.Threading.Tasks;
                using Microsoft.Azure.Functions.Worker;
                using Microsoft.Azure.Functions.Worker.Http;

                namespace FunctionApp
                {
                    public class StorageInputs
                    {
                        [Function(""QueueToBlobFunction"")]
                        [BlobOutput(""container1/hello.txt"", Connection = ""MyOtherConnection"")]
                        [QueueOutput(""queue2"")]
                        public string QueueToBlob(
                            [QueueTrigger(""queueName"", Connection = ""MyConnection"")] string queuePayload)
                        {
                            throw new NotImplementedException();
                        }
                    }
                }";

                string expectedGeneratedFileName = $"GeneratedFunctionMetadataProvider.g.cs";
                string? expectedOutput = EmptyMetadataProviderOutput;

                var expectedDiagnosticResults = new List<DiagnosticResult>
            {
                new DiagnosticResult(DiagnosticDescriptors.MultipleBindingsGroupedTogether)
                // these arguments are the values we pass as the message format parameters when creating the DiagnosticDescriptor instance.
                .WithArguments("Method", "QueueToBlob")
            };

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput,
                    expectedDiagnosticResults,
                    languageVersion: languageVersion);
            }

            [Theory]
            [InlineData(LanguageVersion.CSharp7_3)]
            [InlineData(LanguageVersion.CSharp8)]
            [InlineData(LanguageVersion.CSharp9)]
            [InlineData(LanguageVersion.CSharp10)]
            [InlineData(LanguageVersion.CSharp11)]
            [InlineData(LanguageVersion.Latest)]
            public async Task MultipleOutputBindingsOnPropertyFails(LanguageVersion languageVersion)
            {
                var inputCode = @"using System.Net;
                using Microsoft.Azure.Functions.Worker;
                using Microsoft.Azure.Functions.Worker.Http;

                namespace FunctionApp
                {
                    public static class HttpTriggerWithMultipleOutputBindings
                    {
                        [Function(nameof(HttpTriggerWithMultipleOutputBindings))]
                        public static MyOutputType Run([HttpTrigger(AuthorizationLevel.Anonymous, ""get"", ""post"", Route = null)] HttpRequestData req,
                            FunctionContext context)
                        {
                            var response = req.CreateResponse(HttpStatusCode.OK);
                            response.WriteString(""Success!"");

                            return new MyOutputType()
                            {
                                Name = ""some name"",
                                HttpResponse = response
                            };
                        }
                    }

                    public class MyOutputType
                    {
                        [BlobOutput(""container1/hello.txt"", Connection = ""MyOtherConnection"")]
                        [QueueOutput(""functionstesting2"", Connection = ""AzureWebJobsStorage"")]
                        public string Name { get; set; }

                        public HttpResponseData HttpResponse { get; set; }
                    }
                }";

                string expectedGeneratedFileName = $"GeneratedFunctionMetadataProvider.g.cs";
                string? expectedOutput = EmptyMetadataProviderOutput;

                var expectedDiagnosticResults = new List<DiagnosticResult>
            {
                new DiagnosticResult(DiagnosticDescriptors.MultipleBindingsGroupedTogether)
                // these arguments are the values we pass as the message format parameters when creating the DiagnosticDescriptor instance.
                .WithArguments("Property", "Name")
            };

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput,
                    expectedDiagnosticResults,
                    languageVersion: languageVersion);
            }

            [Theory]
            [InlineData(LanguageVersion.CSharp7_3)]
            [InlineData(LanguageVersion.CSharp8)]
            [InlineData(LanguageVersion.CSharp9)]
            [InlineData(LanguageVersion.CSharp10)]
            [InlineData(LanguageVersion.CSharp11)]
            [InlineData(LanguageVersion.Latest)]
            public async Task MultipleHttpResponseBindingsFails(LanguageVersion languageVersion)
            {
                var inputCode = @"using System;
                using System.Threading.Tasks;
                using Microsoft.Azure.Functions.Worker;
                using Microsoft.Azure.Functions.Worker.Http;

                namespace FunctionApp
                {
                    public class MultiOutputReturnTypeHttp
                    {
                        [Function(""HttpAndBlob"")]
                        public MultiReturnHttp HttpAndBlobFunction(
                            [HttpTrigger(""get"")] string req)
                        {
                            throw new NotImplementedException();
                        }
                    }

                    public class MultiReturnHttp
                    {
                        [BlobOutput(""container1/hello.txt"", Connection = ""MyOtherConnection"")]
                        public string Name { get; set; }

                        public HttpResponseData HttpResponse { get; set; }

                        public HttpResponseData HttpResult { get; set; }
                    }
                }";

                string expectedGeneratedFileName = $"GeneratedFunctionMetadataProvider.g.cs";
                string? expectedOutput = EmptyMetadataProviderOutput;

                var expectedDiagnosticResults = new List<DiagnosticResult>
                {
                    new DiagnosticResult(DiagnosticDescriptors.MultipleHttpResponseTypes)
                    // these arguments are the values we pass as the message format parameters when creating the DiagnosticDescriptor instance.
                    .WithArguments("MultiReturnHttp")
                };

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput,
                    expectedDiagnosticResults,
                    languageVersion: languageVersion);
            }

            [Theory]
            [InlineData(LanguageVersion.CSharp7_3)]
            [InlineData(LanguageVersion.CSharp8)]
            [InlineData(LanguageVersion.CSharp9)]
            [InlineData(LanguageVersion.CSharp10)]
            [InlineData(LanguageVersion.CSharp11)]
            [InlineData(LanguageVersion.Latest)]
            public async Task InvalidRetryOptionsFailure(LanguageVersion languageVersion)
            {
                var inputCode = @"using System;
                using System.Threading.Tasks;
                using Microsoft.Azure.Functions.Worker;
                using Microsoft.Azure.Functions.Worker.Http;

                namespace FunctionApp
                {
                    public class HttpFunction
                    {
                        [Function(""HttpFunction"")]
                        [FixedDelayRetry(5, ""00:00:10"")]
                        public string Run([HttpTrigger(""get"")] string req)
                        {
                            throw new NotImplementedException();
                        }
                    }
                }";

                string expectedGeneratedFileName = $"GeneratedFunctionMetadataProvider.g.cs";
                string? expectedOutput = EmptyMetadataProviderOutput;

                var expectedDiagnosticResults = new List<DiagnosticResult>
                {
                    new DiagnosticResult(DiagnosticDescriptors.InvalidRetryOptions)
                };

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput,
                    expectedDiagnosticResults,
                    languageVersion: languageVersion);
            }

            [Theory]
            [InlineData(LanguageVersion.CSharp7_3)]
            [InlineData(LanguageVersion.CSharp8)]
            [InlineData(LanguageVersion.CSharp9)]
            [InlineData(LanguageVersion.CSharp10)]
            [InlineData(LanguageVersion.CSharp11)]
            [InlineData(LanguageVersion.Latest)]
            public async Task FunctionWithoutBindingsFails(LanguageVersion languageVersion)
            {
                var inputCode = @"using System;
                    using System.Threading.Tasks;
                    using Microsoft.Azure.Functions.Worker;
                    using Microsoft.Azure.Functions.Worker.Http;

                    namespace FunctionApp
                    {
                        public class FunctionClass
                        {
                            [Function(""MyFunc"")]
                            public void Run(string req)
                            {
                                throw new NotImplementedException();
                            }

                            [Function(""MyRetryFunc"")]
                            [FixedDelayRetry(5, ""00:00:10"")]
                            public void RunWithRetry(string req)
                            {
                                throw new NotImplementedException();
                            }
                        }
                    }";

                string expectedGeneratedFileName = "GeneratedFunctionMetadataProvider.g.cs";
                string expectedOutput = EmptyMetadataProviderOutput;

                var expectedDiagnosticResults = new List<DiagnosticResult>
                {
                    new DiagnosticResult(DiagnosticDescriptors.FunctionMissingBindings)
                        .WithArguments("MyFunc", "FunctionApp.FunctionClass.Run"),
                    new DiagnosticResult(DiagnosticDescriptors.FunctionMissingBindings)
                        .WithArguments("MyRetryFunc", "FunctionApp.FunctionClass.RunWithRetry")
                };

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput,
                    expectedDiagnosticResults,
                    languageVersion: languageVersion);
            }

            [Fact]
            public async Task FunctionWithInheritedTriggerAttributeIsNotMissingBindings()
            {
                var inputCode = @"using System;
                    using Microsoft.Azure.Functions.Worker;
                    using Microsoft.Azure.Functions.Worker.Extensions.Abstractions;

                    namespace FunctionApp
                    {
                        public class BaseCustomTriggerAttribute : TriggerBindingAttribute
                        {
                        }

                        public sealed class MyCustomTriggerAttribute : BaseCustomTriggerAttribute
                        {
                        }

                        public class FunctionClass
                        {
                            [Function(""MyFunc"")]
                            public void Run([MyCustomTrigger] string req)
                            {
                                throw new NotImplementedException();
                            }
                        }
                    }";

                string expectedGeneratedFileName = "GeneratedFunctionMetadataProvider.g.cs";
                string expectedOutput = MetadataProviderOutputWithSingleFunction(
                    "MyFunc",
                    "FunctionApp.FunctionClass.Run",
                    """{""name"":""req"",""type"":""myCustomTrigger"",""direction"":""In"",""dataType"":""String""}""");

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput);
            }

            [Fact]
            public async Task FunctionWithoutBindingsInReferencedAssemblyFails()
            {
                var inputCode = @"using System;
                    using Microsoft.Azure.Functions.Worker;

                    namespace FunctionApp
                    {
                        public class FunctionClass
                        {
                            [Function(""OutputOnlyFunc"")]
                            [QueueOutput(""queue"")]
                            public string Run(string req)
                            {
                                throw new NotImplementedException();
                            }
                        }
                    }";

                var libraryCode = @"using System;
                    using Microsoft.Azure.Functions.Worker;

                    namespace Library
                    {
                        public class LibraryFunctionClass
                        {
                            [Function(""LibraryFunc"")]
                            public void Run(string req)
                            {
                                throw new NotImplementedException();
                            }
                        }
                    }";

                string expectedGeneratedFileName = "GeneratedFunctionMetadataProvider.g.cs";
                string expectedOutput = MetadataProviderOutputWithSingleFunction(
                    "OutputOnlyFunc",
                    "FunctionApp.FunctionClass.Run",
                    """{""name"":""$return"",""type"":""queue"",""direction"":""Out"",""queueName"":""queue""}""");

                var expectedDiagnosticResults = new List<DiagnosticResult>
                {
                    new DiagnosticResult(DiagnosticDescriptors.FunctionMissingBindings)
                        .WithArguments("LibraryFunc", "Library.LibraryFunctionClass.Run")
                };

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput,
                    expectedDiagnosticResults,
                    configureTestState: testState =>
                    {
                        testState.AdditionalProjects["Library"].Sources.Add(libraryCode);
                        testState.AdditionalProjects["Library"].AdditionalReferences.Add(referencedExtensionAssemblies[0]);
                        testState.AdditionalProjectReferences.Add("Library");
                    });
            }

            private static string MetadataProviderOutputWithSingleFunction(string name, string entryPoint, string rawBinding)
            {
                const string metadataList = "var metadataList = new List<IFunctionMetadata>();";

                return EmptyMetadataProviderOutput.Replace(metadataList, $$"""
                    {{metadataList}}
                                var Function0RawBindings = new List<string>();
                                Function0RawBindings.Add(@"{{rawBinding}}");

                                var Function0 = new DefaultFunctionMetadata
                                {
                                    Language = "dotnet-isolated",
                                    Name = "{{name}}",
                                    EntryPoint = "{{entryPoint}}",
                                    RawBindings = Function0RawBindings,
                                    ScriptFile = "TestProject.dll"
                                };
                                metadataList.Add(Function0);
                    """);
            }

            [Theory]
            [InlineData(LanguageVersion.CSharp7_3)]
            [InlineData(LanguageVersion.CSharp8)]
            [InlineData(LanguageVersion.CSharp9)]
            [InlineData(LanguageVersion.CSharp10)]
            [InlineData(LanguageVersion.CSharp11)]
            [InlineData(LanguageVersion.Latest)]
            public async Task DuplicateFunctionNamesFails(LanguageVersion languageVersion)
            {
                var inputCode = @"using System;
                    using System.Threading.Tasks;
                    using Microsoft.Azure.Functions.Worker;
                    using Microsoft.Azure.Functions.Worker.Http;

                    namespace FunctionApp
                    {
                        public class FunctionClassA
                        {
                            [Function(""MyFunc"")]
                            public string RunA([HttpTrigger(""get"")] string req)
                            {
                                throw new NotImplementedException();
                            }
                        }

                        public class FunctionClassB
                        {
                            [Function(""MyFunc"")]
                            public string RunB([HttpTrigger(""get"")] string req)
                            {
                                throw new NotImplementedException();
                            }
                        }
                    }";

                string? expectedGeneratedFileName = "GeneratedFunctionMetadataProvider.g.cs";
                string? expectedOutput = DuplicateFunctionMetadataProviderOutput("MyFunc");

                var expectedDiagnosticResults = new List<DiagnosticResult>
                {
                    new DiagnosticResult(DiagnosticDescriptors.DuplicateFunctionName)
                        .WithArguments("MyFunc", "FunctionApp.FunctionClassA.RunA, FunctionApp.FunctionClassB.RunB")
                };

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput,
                    expectedDiagnosticResults,
                    languageVersion: languageVersion);
            }

            [Theory]
            [InlineData(LanguageVersion.CSharp7_3)]
            [InlineData(LanguageVersion.CSharp8)]
            [InlineData(LanguageVersion.CSharp9)]
            [InlineData(LanguageVersion.CSharp10)]
            [InlineData(LanguageVersion.CSharp11)]
            [InlineData(LanguageVersion.Latest)]
            public async Task DuplicateFunctionNamesCaseInsensitiveFails(LanguageVersion languageVersion)
            {
                var inputCode = @"using System;
                    using System.Threading.Tasks;
                    using Microsoft.Azure.Functions.Worker;
                    using Microsoft.Azure.Functions.Worker.Http;

                    namespace FunctionApp
                    {
                        public class FunctionClassA
                        {
                            [Function(""MyFunc"")]
                            public string RunA([HttpTrigger(""get"")] string req)
                            {
                                throw new NotImplementedException();
                            }
                        }

                        public class FunctionClassB
                        {
                            [Function(""myfunc"")]
                            public string RunB([HttpTrigger(""get"")] string req)
                            {
                                throw new NotImplementedException();
                            }
                        }
                    }";

                string? expectedGeneratedFileName = "GeneratedFunctionMetadataProvider.g.cs";
                string? expectedOutput = DuplicateFunctionMetadataProviderOutput("myfunc");

                var expectedDiagnosticResults = new List<DiagnosticResult>
                {
                    new DiagnosticResult(DiagnosticDescriptors.DuplicateFunctionName)
                        .WithArguments("MyFunc", "FunctionApp.FunctionClassA.RunA, FunctionApp.FunctionClassB.RunB")
                };

                await TestHelpers.RunTestAsync<FunctionMetadataProviderGenerator>(
                    referencedExtensionAssemblies,
                    inputCode,
                    expectedGeneratedFileName,
                    expectedOutput,
                    expectedDiagnosticResults,
                    languageVersion: languageVersion);
            }
        }
    }
}
