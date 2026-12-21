// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker.Context.Features;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore.Infrastructure;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Microsoft.Azure.Functions.Worker.Tests.AspNetCore
{    
    public class FunctionsHttpProxyingMiddlewareTests
    {
        [Fact]
        public async Task Middleware_AddsHttpContextToFunctionContext_Success()
        {
            var test = SetupTest("httpTrigger");
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            Assert.NotNull(test.FunctionContext.GetHttpContext());
            Assert.Equal(test.FunctionContext.GetHttpContext(), test.HttpContext);

            mockDelegate.Verify(p => p.Invoke(test.FunctionContext), Times.Once());

            test.MockCoordinator.Verify(p => p.SetFunctionContextAsync(It.IsAny<string>(), It.IsAny<FunctionContext>()), Times.Once());
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task Middleware_NoOpsOnNonHttpTriggers()
        {
            var test = SetupTest("someTrigger");
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            mockDelegate.Verify(p => p.Invoke(test.FunctionContext), Times.Once());

            test.MockCoordinator.Verify(p => p.SetFunctionContextAsync(It.IsAny<string>(), It.IsAny<FunctionContext>()), Times.Never());
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task SimpleHttpTrigger_ActionResultHandled()
        {
            var test = SetupTest("httpTrigger");
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            // In a simple HTTP trigger function, there is only one input (the trigger), and the HTTP response
            // The HTTP response will be in the InvocationResult
            var mockActionResult = GetMockActionResult();
            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.InvocationResult = mockActionResult.Object;

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            mockActionResult.Verify();
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task SimpleHttpTrigger_IResultHandled()
        {
            var test = SetupTest("httpTrigger");
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            // In a simple HTTP trigger function, there is only one input (the trigger), and the HTTP response
            // The HTTP response will be in the InvocationResult
            var mockResult = GetMockIResult();
            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.InvocationResult = mockResult.Object;

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            mockResult.Verify();
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task MultipleOutput_IActionResultIsHandled()
        {
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            // In a multi-output HTTP trigger function, the HTTP response is stored in the output bindings, and InvocationResult is empty
            var mockActionResult = GetMockActionResult();
            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.OutputBindingData.Add("result", mockActionResult.Object);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            mockActionResult.Verify();
        }

        [Fact]
        public async Task MultipleOutput_IResultIsHandled()
        {
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            // In a multi-output HTTP trigger function, the HTTP response is stored in the output bindings, and InvocationResult is empty
            var mockResult = GetMockIResult();
            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.OutputBindingData.Add("result", mockResult.Object);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            mockResult.Verify();
        }

        [Fact]
        public async Task Multiple_OutputAspNetHttpRequestData_Completes()
        {
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            SetUpAspNetCoreHttpResponseDataBindingInfo(test.FunctionContext, false);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task InvocationResultNullInMultiOutput_WhenResultIsTypeAspNetCoreHttpResponseData()
        {
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            SetUpAspNetCoreHttpResponseDataBindingInfo(test.FunctionContext, true);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            Assert.Null(test.FunctionContext.GetInvocationResult().Value);
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task InvocationResultNull_WhenResultIsTypeAspNetCoreHttpResponseData()
        {
            var test = SetupTest("httpTrigger");
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            SetUpAspNetCoreHttpResponseDataBindingInfo(test.FunctionContext, false);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            Assert.Null(test.FunctionContext.GetInvocationResult().Value);
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task HttpResultOutputBindingNull_WhenUsingAspNetCoreHttpResponseDataInMultiOutputBinding()
        {
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            SetUpAspNetCoreHttpResponseDataBindingInfo(test.FunctionContext, false);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

             var httpOutputBinding = test.FunctionContext.GetOutputBindings<object>()
                .FirstOrDefault(a => string.Equals(a.BindingType, "http", StringComparison.OrdinalIgnoreCase));

            Assert.Null(httpOutputBinding.Value);
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        private static (FunctionContext FunctionContext, HttpContext HttpContext, Mock<IHttpCoordinator> MockCoordinator) SetupTest(string triggerType, IDictionary<string, BindingMetadata> outputBindings = null)
        {
            var inputBindings = new Dictionary<string, BindingMetadata>()
            {
                { "test", new TestBindingMetadata("test", triggerType, BindingDirection.In ) }
            };

            var functionDefinition = new TestFunctionDefinition(inputBindings: inputBindings, outputBindings: outputBindings);

            var serviceProvider = new ServiceCollection()
                .AddSingleton<ExtensionTrace>()
                .AddLogging()
                .BuildServiceProvider();

            var functionContext = new TestFunctionContext(functionDefinition, new TestFunctionInvocation(), CancellationToken.None)
            {
                Items = new Dictionary<object, object>(),
                InstanceServices = serviceProvider
            };

            var httpContext = new DefaultHttpContext();
            httpContext.Request.Headers.Append(Constants.CorrelationHeader, functionContext.InvocationId);

            var mockCoordinator = new Mock<IHttpCoordinator>();
            mockCoordinator
                .Setup(p => p.SetHttpContextAsync(functionContext.InvocationId, httpContext))
                .ReturnsAsync(functionContext);
            mockCoordinator
                .Setup(p => p.SetFunctionContextAsync(functionContext.InvocationId, functionContext))
                .ReturnsAsync(httpContext);

            return new(functionContext, httpContext, mockCoordinator);
        }

        /// <summary>
        /// A dictionary of binding metadata representing the output bindings in a Multi-Ouptut HTTP trigger function 
        /// with a POCO that has a queue output and an http result.
        /// </summary>
        /// <returns>Dictionary with entries of (name, bindingMetadata).</returns>
        private Dictionary<string, BindingMetadata> GetMultiOutputTypeOutputBindings()
        {
            var outputBindings = new Dictionary<string, BindingMetadata>()
            {
                { "name", new TestBindingMetadata("name", "queue", BindingDirection.Out) },
                { "result", new TestBindingMetadata("result", "http", BindingDirection.Out)}
            };

            return outputBindings;
        }

        /// <summary>
        /// Sets up an AspNetCoreHttpResponseData object using a mock HTTP response and stores it in the appropriate location in a FunctionContext instance.
        /// </summary>
        /// <param name="functionContext">The function context used for testing.</param>
        /// <param name="isInvocationResult">True if the object is expected to be in the invocation result, false if the object is expected in the output bindings (which is the case for
        /// multi-output scenarios).</param>
        private void SetUpAspNetCoreHttpResponseDataBindingInfo(FunctionContext functionContext, bool isInvocationResult)
        {
            var mockResponse = new Mock<HttpResponse>();

            var bindingFeatures = functionContext.Features.Get<IFunctionBindingsFeature>();
            var aspNetCoreHttpResponseData = new AspNetCoreHttpResponseData(mockResponse.Object, functionContext);

            if (isInvocationResult)
            {
                bindingFeatures.InvocationResult = aspNetCoreHttpResponseData;
            }
            else
            {
                bindingFeatures.OutputBindingData.Add("result", aspNetCoreHttpResponseData);
            }
        }

        private Mock<IActionResult> GetMockActionResult()
        {
            var mockActionResult = new Mock<IActionResult>();
            mockActionResult.Setup(p => p.ExecuteResultAsync(It.IsAny<ActionContext>()))
                .Returns(Task.CompletedTask)
                .Verifiable();

            return mockActionResult;
        }

        private Mock<IResult> GetMockIResult()
        {
            var mockResult = new Mock<IResult>();
            mockResult.Setup(p => p.ExecuteAsync(It.IsAny<HttpContext>()))
                .Returns(Task.CompletedTask)
                .Verifiable();

            return mockResult;
        }

        [Fact]
        public async Task CompleteFunctionInvocation_RunsWhen_FunctionThrowsException()
        {
            var test = SetupTest("httpTrigger");
            var mockDelegate = new Mock<FunctionExecutionDelegate>();
            mockDelegate.Setup(d => d.Invoke(It.IsAny<FunctionContext>()))
                .Throws(new Exception("Custom exception message"));

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);

            await Assert.ThrowsAsync<Exception>(async () => await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object));

            mockDelegate.Verify(p => p.Invoke(test.FunctionContext), Times.Once());
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task MultipleOutput_ContentResult_ResponseNotStartedDuringInvocation()
        {
            // Regression test for #3269: when the queue output binding fails, the host can
            // only surface HTTP 500 if the response has not started yet. A ContentResult
            // used to write its body (and commit status 200) eagerly during result execution,
            // while a NoContentResult did not, so the two returned different status codes.
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            // In a multi-output HTTP trigger function, the HTTP response is stored in the output bindings.
            var contentResult = new ContentResult { Content = "<hello>world</hello>", ContentType = "application/xml" };
            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.OutputBindingData.Add("result", contentResult);

            test.HttpContext.RequestServices = CreateMvcServiceProvider();

            var responseBody = new MemoryStream();
            test.HttpContext.Response.Body = responseBody;
            var responseFeature = new TestHttpResponseFeature();
            test.HttpContext.Features.Set<IHttpResponseFeature>(responseFeature);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            // Nothing has been written to the underlying response stream yet: the response
            // is buffered until it starts, so a failing queue output binding can still
            // surface as HTTP 500. Before the fix the content was written eagerly here.
            Assert.Equal(0, responseBody.Length);
            Assert.False(test.HttpContext.Response.HasStarted);
            Assert.Equal(StatusCodes.Status200OK, test.HttpContext.Response.StatusCode);
            Assert.Equal("application/xml", test.HttpContext.Response.ContentType);

            // Simulate the server starting the response once the invocation has completed.
            await responseFeature.FireOnStartingAsync();

            Assert.Equal("<hello>world</hello>", Encoding.UTF8.GetString(responseBody.ToArray()));
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task MultipleOutput_ContentResult_ReplayDoesNotUseSynchronousIO()
        {
            // Kestrel disables synchronous I/O by default, so replaying the
            // buffered response with a synchronous CopyTo throws
            // InvalidOperationException on the live response stream. The
            // replay must be asynchronous for the buffered body to be
            // delivered at all.
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            var contentResult = new ContentResult { Content = "<hello>world</hello>", ContentType = "application/xml" };
            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.OutputBindingData.Add("result", contentResult);

            test.HttpContext.RequestServices = CreateMvcServiceProvider();

            var responseBody = new SyncIoDisallowedStream();
            test.HttpContext.Response.Body = responseBody;
            var responseFeature = new TestHttpResponseFeature();
            test.HttpContext.Features.Set<IHttpResponseFeature>(responseFeature);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            Assert.Equal(0, responseBody.Length);
            Assert.False(test.HttpContext.Response.HasStarted);

            // Simulate the server starting the response once the invocation has completed.
            await responseFeature.FireOnStartingAsync();

            Assert.Equal("<hello>world</hello>", Encoding.UTF8.GetString(responseBody.ToArray()));
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task MultipleOutput_NoContentResult_ResponseNotStartedDuringInvocation()
        {
            // Control for #3269: a NoContentResult never started the response during execution,
            // which is why the host could return HTTP 500 when the queue output binding failed.
            // It must behave the same after the fix.
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.OutputBindingData.Add("result", new NoContentResult());

            test.HttpContext.RequestServices = CreateMvcServiceProvider();

            var responseBody = new MemoryStream();
            test.HttpContext.Response.Body = responseBody;
            var responseFeature = new TestHttpResponseFeature();
            test.HttpContext.Features.Set<IHttpResponseFeature>(responseFeature);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            Assert.Equal(0, responseBody.Length);
            Assert.False(test.HttpContext.Response.HasStarted);
            Assert.Equal(StatusCodes.Status204NoContent, test.HttpContext.Response.StatusCode);

            await responseFeature.FireOnStartingAsync();

            Assert.Equal(0, responseBody.Length);
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task MultipleOutput_IResult_ResponseNotStartedDuringInvocation()
        {
            // Same as the ContentResult case, but for an IResult (Results.Content).
            var test = SetupTest("httpTrigger", GetMultiOutputTypeOutputBindings());
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.OutputBindingData.Add("result", Results.Content("<hello>world</hello>", "application/xml"));

            test.HttpContext.RequestServices = CreateMvcServiceProvider();

            var responseBody = new MemoryStream();
            test.HttpContext.Response.Body = responseBody;
            var responseFeature = new TestHttpResponseFeature();
            test.HttpContext.Features.Set<IHttpResponseFeature>(responseFeature);

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            Assert.Equal(0, responseBody.Length);
            Assert.False(test.HttpContext.Response.HasStarted);
            Assert.Equal(StatusCodes.Status200OK, test.HttpContext.Response.StatusCode);
            Assert.Equal("application/xml", test.HttpContext.Response.ContentType);

            await responseFeature.FireOnStartingAsync();

            Assert.Equal("<hello>world</hello>", Encoding.UTF8.GetString(responseBody.ToArray()));
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        [Fact]
        public async Task SimpleHttpTrigger_ContentResult_WritesEagerly()
        {
            // With HTTP-only output there are no other bindings left to fail after the function
            // returns, so the response keeps the existing eager behavior (important for large
            // or streaming responses, which must not be fully buffered).
            var test = SetupTest("httpTrigger");
            var mockDelegate = new Mock<FunctionExecutionDelegate>();

            var contentResult = new ContentResult { Content = "<hello>world</hello>", ContentType = "application/xml" };
            var bindingFeatures = test.FunctionContext.Features.Get<IFunctionBindingsFeature>();
            bindingFeatures.InvocationResult = contentResult;

            test.HttpContext.RequestServices = CreateMvcServiceProvider();

            var responseBody = new MemoryStream();
            test.HttpContext.Response.Body = responseBody;

            var funcMiddleware = new FunctionsHttpProxyingMiddleware(test.MockCoordinator.Object);
            await funcMiddleware.Invoke(test.FunctionContext, mockDelegate.Object);

            Assert.Equal("<hello>world</hello>", Encoding.UTF8.GetString(responseBody.ToArray()));
            Assert.Equal(StatusCodes.Status200OK, test.HttpContext.Response.StatusCode);
            test.MockCoordinator.Verify(p => p.CompleteFunctionInvocation(It.IsAny<string>()), Times.Once());
        }

        private static IServiceProvider CreateMvcServiceProvider()
        {
            // The real ContentResult executor the worker's web app provides.
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMvcCore();
            return services.BuildServiceProvider();
        }

        /// <summary>
        /// Minimal <see cref="IHttpResponseFeature"/> that, unlike the one in
        /// <see cref="DefaultHttpContext"/> (whose OnStarting is a no-op), records OnStarting
        /// callbacks so the test can fire them the way a real server (Kestrel) does just before
        /// sending the response headers.
        /// </summary>
        private sealed class TestHttpResponseFeature : IHttpResponseFeature
        {
            private readonly List<(Func<object, Task> Callback, object State)> _onStartingCallbacks = new();

            public int StatusCode { get; set; } = 200;

            public string ReasonPhrase { get; set; }

            public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();

            public Stream Body { get; set; } = Stream.Null;

            public bool HasStarted { get; private set; }

            public void OnStarting(Func<object, Task> callback, object state) => _onStartingCallbacks.Add((callback, state));

            public void OnCompleted(Func<object, Task> callback, object state)
            {
            }

            public async Task FireOnStartingAsync()
            {
                HasStarted = true;

                // Callbacks run in reverse order of registration, as in ASP.NET Core.
                for (int i = _onStartingCallbacks.Count - 1; i >= 0; i--)
                {
                    await _onStartingCallbacks[i].Callback(_onStartingCallbacks[i].State);
                }
            }
        }

        /// <summary>
        /// A <see cref="Stream"/> that rejects synchronous writes, like a
        /// Kestrel response stream with synchronous I/O disabled (the default).
        /// Asynchronous writes still work, as they do on the live stream.
        /// </summary>
        private sealed class SyncIoDisallowedStream : Stream
        {
            private readonly MemoryStream _inner = new();

            public override bool CanRead => true;

            public override bool CanSeek => true;

            public override bool CanWrite => true;

            public override long Length => _inner.Length;

            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public byte[] ToArray() => _inner.ToArray();

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

            public override void SetLength(long value) => _inner.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count)
                => throw new InvalidOperationException("Synchronous operations are disallowed. Call WriteAsync or set AllowSynchronousIO to true.");

            public override void WriteByte(byte value)
                => throw new InvalidOperationException("Synchronous operations are disallowed. Call WriteAsync or set AllowSynchronousIO to true.");

            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => _inner.WriteAsync(buffer, offset, count, cancellationToken);

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
                => _inner.WriteAsync(buffer, cancellationToken);
        }
    }
}
