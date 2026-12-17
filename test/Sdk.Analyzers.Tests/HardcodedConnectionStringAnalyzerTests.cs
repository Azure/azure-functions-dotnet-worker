// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.Immutable;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Tests.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Xunit;
using AnalyzerTest = Microsoft.CodeAnalysis.CSharp.Testing.CSharpAnalyzerTest<Microsoft.Azure.Functions.Worker.Sdk.Analyzers.HardcodedConnectionStringAnalyzer, Microsoft.CodeAnalysis.Testing.DefaultVerifier>;
using Verify = Microsoft.CodeAnalysis.CSharp.Testing.CSharpAnalyzerVerifier<Microsoft.Azure.Functions.Worker.Sdk.Analyzers.HardcodedConnectionStringAnalyzer, Microsoft.CodeAnalysis.Testing.DefaultVerifier>;

namespace Sdk.Analyzers.Tests
{
    public class HardcodedConnectionStringAnalyzerTests
    {
        private static readonly ReferenceAssemblies References = ReferenceAssemblies.Net.Net50.WithRepoNuGetConfig().WithPackages(ImmutableArray.Create(
            new PackageIdentity("Microsoft.Azure.Functions.Worker", "1.18.0"),
            new PackageIdentity("Microsoft.Azure.Functions.Worker.Sdk", "1.13.0"),
            new PackageIdentity("Microsoft.Azure.Functions.Worker.Extensions.Abstractions", "1.3.0"),
            new PackageIdentity("Microsoft.Azure.Functions.Worker.Extensions.Storage.Queues", "5.2.0")));

        private static ReferenceAssemblies WithExtension(string packageId, string version) => ReferenceAssemblies.Net.Net50.WithRepoNuGetConfig().WithPackages(ImmutableArray.Create(
            new PackageIdentity("Microsoft.Azure.Functions.Worker", "1.18.0"),
            new PackageIdentity("Microsoft.Azure.Functions.Worker.Sdk", "1.13.0"),
            new PackageIdentity("Microsoft.Azure.Functions.Worker.Extensions.Abstractions", "1.3.0"),
            new PackageIdentity(packageId, version)));

        [Fact]
        public async Task TriggerWithConnectionString_ReportsWarning()
        {
            string testCode = @"
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        public static void Run([QueueTrigger(""myq"", {|#0:Connection = ""DefaultEndpointsProtocol=https;AccountName=t;AccountKey=yadayada""|})] string message)
        {
        }
    }
}";
            var test = new AnalyzerTest { ReferenceAssemblies = References, TestCode = testCode };
            test.ExpectedDiagnostics.Add(Verify.Diagnostic().WithSeverity(DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("Connection", "QueueTriggerAttribute"));

            await test.RunAsync();
        }

        [Fact]
        public async Task OutputBindingOnMethodWithConnectionString_ReportsWarning()
        {
            string testCode = @"
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        [QueueOutput(""out-q"", {|#0:Connection = ""UseDevelopmentStorage=true""|})]
        public static string Run([QueueTrigger(""myq"", Connection = ""StorageConnection"")] string message)
        {
            return message;
        }
    }
}";
            var test = new AnalyzerTest { ReferenceAssemblies = References, TestCode = testCode };
            test.ExpectedDiagnostics.Add(Verify.Diagnostic().WithSeverity(DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("Connection", "QueueOutputAttribute"));

            await test.RunAsync();
        }

        [Fact]
        public async Task OutputBindingOnPropertyWithConnectionString_ReportsWarning()
        {
            string testCode = @"
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        public static MyOutput Run([QueueTrigger(""myq"")] string message)
        {
            return new MyOutput { Message = message };
        }
    }

    public class MyOutput
    {
        [QueueOutput(""out-q"", {|#0:Connection = ""AccountName=t;AccountKey=yadayada""|})]
        public string Message { get; set; }
    }
}";
            var test = new AnalyzerTest { ReferenceAssemblies = References, TestCode = testCode };
            test.ExpectedDiagnostics.Add(Verify.Diagnostic().WithSeverity(DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("Connection", "QueueOutputAttribute"));

            await test.RunAsync();
        }

        [Fact]
        public async Task CosmosDBLeaseConnectionWithConnectionString_ReportsWarning()
        {
            string testCode = @"
using System.Collections.Generic;
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        public static void Run([CosmosDBTrigger(""db"", ""items"", Connection = ""CosmosConnection"", {|#0:LeaseConnection = ""AccountEndpoint=https://t.documents.azure.com:443/;AccountKey=yadayada""|})] IReadOnlyList<object> items)
        {
        }
    }
}";
            var test = new AnalyzerTest { ReferenceAssemblies = WithExtension("Microsoft.Azure.Functions.Worker.Extensions.CosmosDB", "4.16.1"), TestCode = testCode };
            test.ExpectedDiagnostics.Add(Verify.Diagnostic().WithSeverity(DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("LeaseConnection", "CosmosDBTriggerAttribute"));

            await test.RunAsync();
        }

        [Fact]
        public async Task RabbitMQConnectionStringSettingWithConnectionString_ReportsWarning()
        {
            string testCode = @"
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        public static void Run([RabbitMQTrigger(""myq"", {|#0:ConnectionStringSetting = ""amqp://user:pass@host:5672/?heartbeat=30""|})] string message)
        {
        }
    }
}";
            var test = new AnalyzerTest { ReferenceAssemblies = WithExtension("Microsoft.Azure.Functions.Worker.Extensions.RabbitMQ", "2.1.0"), TestCode = testCode };
            test.ExpectedDiagnostics.Add(Verify.Diagnostic().WithSeverity(DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("ConnectionStringSetting", "RabbitMQTriggerAttribute"));

            await test.RunAsync();
        }

        [Fact]
        public async Task RabbitMQConnectionStringSettingName_NoDiagnostic()
        {
            string testCode = @"
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        public static void Run([RabbitMQTrigger(""myq"", ConnectionStringSetting = ""RabbitMQConnection"")] string message)
        {
        }
    }
}";
            var test = new AnalyzerTest { ReferenceAssemblies = WithExtension("Microsoft.Azure.Functions.Worker.Extensions.RabbitMQ", "2.1.0"), TestCode = testCode };

            await test.RunAsync();
        }

        [Theory]
        [InlineData("StorageConnection")]
        [InlineData("MyStorage__queueServiceUri")]
        [InlineData("")]
        public async Task ConnectionSettingName_NoDiagnostic(string connection)
        {
            string testCode = @"
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        public static void Run([QueueTrigger(""myq"", Connection = """ + connection + @""")] string message)
        {
        }
    }
}";
            var test = new AnalyzerTest { ReferenceAssemblies = References, TestCode = testCode };

            await test.RunAsync();
        }

        [Fact]
        public async Task NoConnectionProperty_NoDiagnostic()
        {
            string testCode = @"
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        public static void Run([QueueTrigger(""myq"")] string message)
        {
        }
    }
}";
            var test = new AnalyzerTest { ReferenceAssemblies = References, TestCode = testCode };

            await test.RunAsync();
        }
    }
}
