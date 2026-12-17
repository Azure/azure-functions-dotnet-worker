// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Channels;
using System.Threading.Tasks;
using Azure.Core.Serialization;
using Microsoft.Azure.Functions.Worker.Diagnostics;
using Microsoft.Azure.Functions.Worker.Grpc.Messages;
using Microsoft.Azure.Functions.Worker.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Microsoft.Azure.Functions.Worker.Tests.Diagnostics
{
    /// <summary>
    /// Regression tests for https://github.com/Azure/azure-functions-dotnet-worker/issues/3489:
    /// with the OpenTelemetry schema v1.37.0, worker logs were not routed to the host because
    /// the v1.37.0 telemetry provider did not emit the internal AzureFunctions_InvocationId
    /// scope attribute that GrpcFunctionsHostLogWriter needs to set RpcLog.InvocationId.
    /// </summary>
    public class TelemetryProviderScopeAttributesTests
    {
        [Fact]
        public void GetScopeAttributes_V1_17_0_ContainsInternalInvocationId()
        {
            GetScopeAttributes_ContainsInternalInvocationId("1.17.0");
        }

        [Fact]
        public void GetScopeAttributes_V1_37_0_ContainsInternalInvocationId()
        {
            GetScopeAttributes_ContainsInternalInvocationId("1.37.0");
        }

        private static void GetScopeAttributes_ContainsInternalInvocationId(string schemaVersion)
        {
            var provider = TelemetryProvider.Create(schemaVersion);
            var context = new TestFunctionContext();

            var scopeAttributes = provider.GetScopeAttributes(context).ToList();

            var invocationIdAttributes = scopeAttributes
                .Where(kv => kv.Key == TraceConstants.InternalKeys.FunctionInvocationId)
                .ToList();
            var invocationIdAttribute = Assert.Single(invocationIdAttributes);
            Assert.Equal(context.InvocationId, invocationIdAttribute.Value);
        }

        [Fact]
        public void GetTagAttributes_V1_37_0_UsesOtelInvocationId_AndExcludesInternalKey()
        {
            var provider = TelemetryProvider.Create("1.37.0");
            var context = new TestFunctionContext();

            var tagAttributes = provider.GetTagAttributes(context).ToList();

            var otelInvocationId = Assert.Single(tagAttributes,
                kv => kv.Key == TraceConstants.OTelAttributes_1_37_0.InvocationId);
            Assert.Equal(context.InvocationId, otelInvocationId.Value);
            Assert.DoesNotContain(tagAttributes,
                kv => kv.Key == TraceConstants.InternalKeys.FunctionInvocationId);
        }

        [Fact]
        public async Task V1_37_0_ScopeAttributes_RouteLogToHostInvocation()
        {
            var provider = TelemetryProvider.Create("1.37.0");
            var context = new TestFunctionContext();
            var scopeAttributes = provider.GetScopeAttributes(context).ToList();

            var channel = Channel.CreateUnbounded<StreamingMessage>();
            var outputChannel = new GrpcHostChannel(channel);
            var workerOptions = Options.Create(new WorkerOptions { Serializer = new JsonObjectSerializer() });
            var logWriter = new GrpcFunctionsHostLogWriter(outputChannel, workerOptions);
            var scopeProvider = new LoggerExternalScopeProvider();

            using (scopeProvider.Push(scopeAttributes))
            {
                logWriter.WriteUserLog(scopeProvider, "TestLogger", LogLevel.Information,
                    default(EventId), "user", null, (s, e) => s);
            }

            channel.Writer.Complete();

            int count = 0;
            await foreach (var msg in channel.Reader.ReadAllAsync())
            {
                count++;
                Assert.Equal(StreamingMessage.ContentOneofCase.RpcLog, msg.ContentCase);
                Assert.Equal(context.InvocationId, msg.RpcLog.InvocationId);
            }

            Assert.Equal(1, count);
        }
    }
}
