// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.Immutable;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Tests.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Xunit;
using AnalyzerTest = Microsoft.CodeAnalysis.CSharp.Testing.CSharpAnalyzerTest<Microsoft.Azure.Functions.Worker.Sdk.Analyzers.ServiceBusSessionMessageActionsAnalyzer, Microsoft.CodeAnalysis.Testing.DefaultVerifier>;
using Verify = Microsoft.CodeAnalysis.CSharp.Testing.CSharpAnalyzerVerifier<Microsoft.Azure.Functions.Worker.Sdk.Analyzers.ServiceBusSessionMessageActionsAnalyzer, Microsoft.CodeAnalysis.Testing.DefaultVerifier>;

namespace Sdk.Analyzers.Tests
{
    public class ServiceBusSessionMessageActionsAnalyzerTests
    {
        private static readonly ReferenceAssemblies References = ReferenceAssemblies.Net.Net50.WithRepoNuGetConfig().WithPackages(ImmutableArray.Create(
            new PackageIdentity("Microsoft.Azure.Functions.Worker", "1.22.0"),
            new PackageIdentity("Microsoft.Azure.Functions.Worker.Sdk", "1.13.0"),
            new PackageIdentity("Microsoft.Azure.Functions.Worker.Extensions.Abstractions", "1.3.0"),
            new PackageIdentity("Microsoft.Azure.Functions.Worker.Extensions.ServiceBus", "5.22.0")));

        private const string FunctionTemplate = @"
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Worker;

namespace FunctionApp
{
    public static class SomeFunction
    {
        [Function(nameof(SomeFunction))]
        public static Task Run(
            [ServiceBusTrigger(""myqueue""__TRIGGER_ARGS__)] string message,
            __PARAMETER__)
        {
            return Task.CompletedTask;
        }
    }
}";

        private static string CreateFunction(string triggerArguments, string parameter)
            => FunctionTemplate.Replace("__TRIGGER_ARGS__", triggerArguments).Replace("__PARAMETER__", parameter);

        [Fact]
        public async Task SessionActionsWithoutIsSessionsEnabled_ReportsError()
        {
            var test = new AnalyzerTest
            {
                ReferenceAssemblies = References,
                TestCode = CreateFunction("", "ServiceBusSessionMessageActions {|#0:sessionActions|}")
            };
            test.ExpectedDiagnostics.Add(Verify.Diagnostic().WithSeverity(DiagnosticSeverity.Error)
                .WithLocation(0).WithArguments("sessionActions"));

            await test.RunAsync();
        }

        [Fact]
        public async Task SessionActionsWithSessionsDisabled_ReportsError()
        {
            var test = new AnalyzerTest
            {
                ReferenceAssemblies = References,
                TestCode = CreateFunction(", IsSessionsEnabled = false", "ServiceBusSessionMessageActions {|#0:sessionActions|}")
            };
            test.ExpectedDiagnostics.Add(Verify.Diagnostic().WithSeverity(DiagnosticSeverity.Error)
                .WithLocation(0).WithArguments("sessionActions"));

            await test.RunAsync();
        }

        [Fact]
        public async Task BatchedSessionActionsWithoutIsSessionsEnabled_ReportsError()
        {
            var test = new AnalyzerTest
            {
                ReferenceAssemblies = References,
                TestCode = CreateFunction(", IsBatched = true", "ServiceBusSessionMessageActions {|#0:sessionActions|}").Replace("string message", "string[] messages")
            };
            test.ExpectedDiagnostics.Add(Verify.Diagnostic().WithSeverity(DiagnosticSeverity.Error)
                .WithLocation(0).WithArguments("sessionActions"));

            await test.RunAsync();
        }

        [Fact]
        public async Task SessionActionsWithSessionsEnabled_NoDiagnostic()
        {
            var test = new AnalyzerTest
            {
                ReferenceAssemblies = References,
                TestCode = CreateFunction(", IsSessionsEnabled = true", "ServiceBusSessionMessageActions sessionActions")
            };

            await test.RunAsync();
        }

        [Fact]
        public async Task MessageActionsWithoutSessions_NoDiagnostic()
        {
            var test = new AnalyzerTest
            {
                ReferenceAssemblies = References,
                TestCode = CreateFunction("", "ServiceBusMessageActions messageActions")
            };

            await test.RunAsync();
        }
    }
}
