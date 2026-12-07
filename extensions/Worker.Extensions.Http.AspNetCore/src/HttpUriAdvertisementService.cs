// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore
{
    /// <summary>
    /// Advertises the ASP.NET Core integration HTTP endpoint only once Kestrel is
    /// listening, using the actual bound endpoint reported by the server.
    ///
    /// This service is registered after the web host service and before the gRPC
    /// worker hosted service (see <see cref="FunctionsHostBuilderExtensions"/>), so
    /// hosted-service startup order guarantees the <c>HttpUri</c> capability is set
    /// before the worker connects to the host and answers initialization or
    /// environment-reload requests. As a backstop for hosts wired up in a different
    /// order, advertisement is retried when the application starts.
    /// </summary>
    internal sealed class HttpUriAdvertisementService : IHostedService
    {
        private readonly IServiceProvider _services;
        private readonly IHttpUriProvider _httpUriProvider;
        private readonly IHostApplicationLifetime _lifetime;
        private readonly ExtensionTrace _logger;
        private int _advertised;

        // A deterministic endpoint-discovery failure (see TryAdvertise). It is
        // rethrown from StartAsync so host startup fails explicitly; nothing
        // awaits the provider, so faulting it alone would fail silently.
        private Exception? _advertisementFailure;

        public HttpUriAdvertisementService(
            IServiceProvider services,
            IHttpUriProvider httpUriProvider,
            IHostApplicationLifetime lifetime,
            ExtensionTrace logger)
        {
            _services = services ?? throw new ArgumentNullException(nameof(services));
            _httpUriProvider = httpUriProvider ?? throw new ArgumentNullException(nameof(httpUriProvider));
            _lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (!TryAdvertise())
            {
                // The server is not listening yet (for example, this host was wired
                // up in a different order). Retry once the application has started,
                // by which time every hosted service — including Kestrel — has started.
                _lifetime.ApplicationStarted.Register(static state => { ((HttpUriAdvertisementService)state!).TryAdvertise(); }, this);
                _logger.HttpUriAdvertisementDeferred();
                return Task.CompletedTask;
            }

            // A deterministic endpoint-discovery failure (for example, Kestrel
            // listening with only HTTPS addresses) cannot be fixed by retrying,
            // and nothing in production awaits the provider, so faulting it
            // alone would let startup succeed without HttpUri and fail silently
            // later. Fail host startup explicitly instead, preserving the
            // original stack trace. A Kestrel bind failure itself already fails
            // host startup before this point.
            if (_advertisementFailure is not null)
            {
                ExceptionDispatchInfo.Capture(_advertisementFailure).Throw();
            }

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <summary>
        /// Reads the bound endpoint from the server and, on success, records it in
        /// <see cref="WorkerOptions.Capabilities"/> and completes the provider.
        /// Returns false when the server is not listening yet.
        /// </summary>
        internal bool TryAdvertise()
        {
            if (Interlocked.Exchange(ref _advertised, 1) == 1)
            {
                return _httpUriProvider.CurrentHttpUri is not null;
            }

            try
            {
                string? httpUri = GetBoundHttpUri();
                if (httpUri is null)
                {
                    // Not listening yet; allow the ApplicationStarted retry to run.
                    Interlocked.Exchange(ref _advertised, 0);
                    return false;
                }

                IOptions<WorkerOptions>? workerOptions = _services.GetService<IOptions<WorkerOptions>>();
                workerOptions?.Value.Capabilities[Constants.HttpUriCapability] = httpUri;

                _httpUriProvider.TrySetHttpUri(httpUri);
                _logger.HttpUriAdvertised(httpUri);
                return true;
            }
            catch (Exception ex)
            {
                // Surface listener failures explicitly instead of letting the host
                // proxy against an endpoint that never becomes ready. The failure
                // is recorded so StartAsync can fail host startup with it; see
                // StartAsync.
                _logger.HttpUriAdvertisementFailed(ex);
                _httpUriProvider.TrySetException(ex);
                _advertisementFailure = ex;
                return true;
            }
        }

        /// <summary>
        /// Returns the loopback HTTP address Kestrel is bound to, or null when the
        /// server has not started listening yet.
        /// </summary>
        private string? GetBoundHttpUri()
        {
            IServer? server = _services.GetService<IServer>();
            if (server is null)
            {
                throw new InvalidOperationException("The ASP.NET Core server (IServer) is not registered, so the HTTP endpoint cannot be determined.");
            }

            IServerAddressesFeature? addressesFeature = server.Features.Get<IServerAddressesFeature>();
            if (addressesFeature is null || !addressesFeature.Addresses.Any())
            {
                // The server has not bound its endpoints yet.
                return null;
            }

            // Prefer an explicit loopback address; Kestrel is configured to bind
            // 127.0.0.1, but fall back to any HTTP address rather than advertising nothing.
            string? httpUri = addressesFeature.Addresses.FirstOrDefault(address =>
                    address.StartsWith("http://127.0.0.1:", StringComparison.OrdinalIgnoreCase)
                    || address.StartsWith("http://localhost:", StringComparison.OrdinalIgnoreCase)
                    || address.StartsWith("http://[::1]:", StringComparison.OrdinalIgnoreCase))
                ?? addressesFeature.Addresses.FirstOrDefault(address =>
                    address.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

            if (httpUri is null)
            {
                throw new InvalidOperationException(
                    $"The ASP.NET Core server is listening, but none of its addresses is an HTTP endpoint. Addresses: {string.Join(", ", addressesFeature.Addresses)}.");
            }

            return httpUri;
        }
    }
}
