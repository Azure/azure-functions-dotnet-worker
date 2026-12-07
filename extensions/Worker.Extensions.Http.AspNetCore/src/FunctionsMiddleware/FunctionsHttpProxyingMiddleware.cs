// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore.Infrastructure;
using Microsoft.Azure.Functions.Worker.Extensions.Http.Converters;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore
{
    internal class FunctionsHttpProxyingMiddleware : IFunctionsWorkerMiddleware
    {
        private const string HttpTrigger = "httpTrigger";
        private const string HttpBindingType = "http";

        private readonly IHttpCoordinator _coordinator;
        private readonly ConcurrentDictionary<string, bool> _isHttpTrigger = new();

        public FunctionsHttpProxyingMiddleware(IHttpCoordinator httpCoordinator)
        {
            _coordinator = httpCoordinator;
        }

        public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
        {
            // Only use the coordinator for HttpTriggers
            if (!_isHttpTrigger.GetOrAdd(context.FunctionId, static (_, c) => IsHttpTriggerFunction(c), context))
            {
                await next(context);
                return;
            }

            var invocationId = context.InvocationId;

            try
            {
                // this call will block until the ASP.NET middleware pipeline has signaled that it's ready to run the function
                var httpContext = await _coordinator.SetFunctionContextAsync(invocationId, context);

                AddHttpContextToFunctionContext(context, httpContext);

                // Register additional context features
                context.Features.Set<IFromBodyConversionFeature>(FromBodyConversionFeature.Instance);

                await next(context);

                // When the function has output bindings other than HTTP (for example a
                // queue output), the host still has to apply those bindings after this
                // invocation returns, and a failure there (e.g. an unresolvable queue
                // connection string) must surface as HTTP 500. Executing a body-writing
                // result (ContentResult, OkObjectResult, ...) against the live response
                // starts the response immediately, committing its status code before the
                // host has processed the other bindings, so the failure can no longer
                // change the status. A body-less result (NoContentResult) does not start
                // the response, so the host can still return 500 -- hence the status
                // differs by result type (issue #3269). Buffer the response until it
                // starts so both cases behave the same.
                TryBufferHttpResponse(context, httpContext);

                var responseHandled = await TryHandleHttpResult(context.GetInvocationResult().Value, context, httpContext, true)
                    || await TryHandleOutputBindingsHttpResult(context, httpContext);

                if (!responseHandled)
                {
                    var logger = context.InstanceServices.GetRequiredService<ExtensionTrace>();
                    logger.NoHttpResponseReturned(context.FunctionDefinition.Name, context.InvocationId);
                }
            }
            finally
            {
                // Allow ASP.NET Core middleware to continue
                _coordinator.CompleteFunctionInvocation(invocationId);
            }
        }

        private static async Task<bool> TryHandleHttpResult(object? result, FunctionContext context, HttpContext httpContext, bool isInvocationResult = false)
        {
            switch (result)
            {
                case IActionResult actionResult:
                    ActionContext actionContext = new ActionContext(httpContext, httpContext.GetRouteData(), new ActionDescriptor());
                    await actionResult.ExecuteResultAsync(actionContext);
                    break;
                case AspNetCoreHttpResponseData when isInvocationResult:
                    // The AspNetCoreHttpResponseData implementation is
                    // simply a wrapper over the underlying HttpResponse and
                    // all APIs manipulate the request.
                    // There's no need to return this result as no additional
                    // processing is required.
                    context.GetInvocationResult().Value = null;
                    break;
                case AspNetCoreHttpResponseData when !isInvocationResult:
                    ClearHttpOutputBinding(context);
                    break;
                case IResult iResult:
                    await iResult.ExecuteAsync(httpContext);
                    break;
                default:
                    return false;
            }

            return true;
        }

        private static Task<bool> TryHandleOutputBindingsHttpResult(FunctionContext context, HttpContext httpContext)
        {
            var httpOutputBinding = context.GetOutputBindings<object>()
                .FirstOrDefault(a => string.Equals(a.BindingType, HttpBindingType, StringComparison.OrdinalIgnoreCase));

            return httpOutputBinding is null
                ? Task.FromResult(false)
                : TryHandleHttpResult(httpOutputBinding.Value, context, httpContext);
        }

        /// <summary>
        /// Buffers the HTTP response body until the response starts, so that executing an
        /// <see cref="IActionResult"/> or <see cref="IResult"/> does not commit the response
        /// (and its status code) before the host has applied the function's other output
        /// bindings. The buffered body is replayed onto the real response stream from a
        /// <see cref="HttpResponse.OnStarting(Func{Task})"/> callback, which runs just before
        /// the headers are sent -- i.e. once the invocation has completed and the ASP.NET
        /// Core pipeline is finishing -- matching the behavior of a body-less result such
        /// as <see cref="NoContentResult"/>, which never starts the response during execution.
        /// </summary>
        /// <remarks>
        /// Buffering is only applied when the function has output bindings other than HTTP:
        /// those are applied by the host after the invocation returns, and a failure there
        /// must still be able to surface as HTTP 500. With HTTP-only output there is nothing
        /// left to fail after the function returns, so the existing eager behavior is kept
        /// (important for large or streaming responses, which must not be fully buffered).
        /// If the response has already started (e.g. the function wrote to it directly via
        /// <see cref="AspNetCoreHttpResponseData"/>), buffering is not possible and the
        /// behavior is unchanged.
        /// </remarks>
        private static void TryBufferHttpResponse(FunctionContext context, HttpContext httpContext)
        {
            if (httpContext.Response.HasStarted)
            {
                return;
            }

            bool hasNonHttpOutputBinding = context.GetOutputBindings<object>()
                .Any(b => !string.Equals(b.BindingType, HttpBindingType, StringComparison.OrdinalIgnoreCase));

            if (!hasNonHttpOutputBinding)
            {
                return;
            }

            Stream originalBody = httpContext.Response.Body;
            var buffer = new MemoryStream();
            httpContext.Response.Body = buffer;

            // The replay must be asynchronous: Kestrel disables synchronous I/O
            // by default, so a synchronous CopyTo here would throw
            // InvalidOperationException when the buffer is replayed onto the
            // live response stream.
            httpContext.Response.OnStarting(async () =>
            {
                httpContext.Response.Body = originalBody;
                buffer.Position = 0;
                await buffer.CopyToAsync(originalBody);
                buffer.Dispose();
            });
        }

        private static void ClearHttpOutputBinding(FunctionContext context) 
        {
            var httpOutputBinding = context.GetOutputBindings<object>()
                .FirstOrDefault(a => string.Equals(a.BindingType, HttpBindingType, StringComparison.OrdinalIgnoreCase));

            if (httpOutputBinding != null)
            {
                httpOutputBinding.Value = null;
            }
        }

        private static void AddHttpContextToFunctionContext(FunctionContext funcContext, HttpContext httpContext)
        {
            funcContext.Items.Add(Constants.HttpContextKey, httpContext);

            // Add ASP.NET Core integration version of IHttpRequestDataFeature
            funcContext.Features.Set<IHttpRequestDataFeature>(AspNetCoreHttpRequestDataFeature.Instance);
        }

        private static bool IsHttpTriggerFunction(FunctionContext funcContext)
        {
            return funcContext.FunctionDefinition.InputBindings
                .Any(p => p.Value.Type.Equals(HttpTrigger, StringComparison.OrdinalIgnoreCase));
        }
    }
}
