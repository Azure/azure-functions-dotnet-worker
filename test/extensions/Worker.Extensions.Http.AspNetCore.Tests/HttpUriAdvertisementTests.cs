// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.Immutable;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Core.FunctionMetadata;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Worker.Extensions.Http.AspNetCore.Tests
{
    /// <summary>
    /// Regression tests for issue #3526: the HttpUri capability must only be
    /// advertised once Kestrel is listening, using the actual bound endpoint,
    /// and listener startup failures must surface explicitly.
    /// </summary>
    public class HttpUriAdvertisementTests
    {
        [Fact]
        public async Task GetHttpUriAsync_CompletesWhenListenerReportsReady()
        {
            // Arrange: simulate a delayed listener — the URI becomes available
            // only after the server reports it is listening.
            var provider = new HttpUriProvider();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            Task<string> waitTask = provider.GetHttpUriAsync(timeout.Token);
            Assert.False(waitTask.IsCompleted);

            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100));
                provider.TrySetHttpUri("http://127.0.0.1:12345");
            });

            // Act
            string httpUri = await waitTask;

            // Assert
            Assert.Equal("http://127.0.0.1:12345", httpUri);
            Assert.Equal(httpUri, provider.CurrentHttpUri);
        }

        [Fact]
        public async Task GetHttpUriAsync_FaultsWhenListenerFails()
        {
            // Arrange
            var provider = new HttpUriProvider();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var failure = new InvalidOperationException("Failed to bind to address http://127.0.0.1:12345.");

            Task<string> waitTask = provider.GetHttpUriAsync(timeout.Token);
            Assert.False(waitTask.IsCompleted);

            // Act
            Assert.True(provider.TrySetException(failure));

            // Assert
            InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => waitTask);
            Assert.Same(failure, thrown);
            Assert.Null(provider.CurrentHttpUri);
        }

        [Fact]
        public async Task GetHttpUriAsync_HonorsCancellationWithoutPoisoningProvider()
        {
            // Arrange
            var provider = new HttpUriProvider();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            // Act: the waiter is cancelled while the listener is still starting.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GetHttpUriAsync(cancellation.Token));

            // Assert: cancelling one waiter must not fault the provider — a later
            // waiter still gets the URI once the listener reports ready.
            Assert.True(provider.TrySetHttpUri("http://127.0.0.1:12345"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Assert.Equal("http://127.0.0.1:12345", await provider.GetHttpUriAsync(timeout.Token));
        }

        [Fact]
        public void TrySetHttpUri_OnlyFirstOutcomeWins()
        {
            var provider = new HttpUriProvider();

            Assert.True(provider.TrySetHttpUri("http://127.0.0.1:12345"));
            Assert.False(provider.TrySetHttpUri("http://127.0.0.1:54321"));
            Assert.False(provider.TrySetException(new InvalidOperationException("late failure")));
            Assert.Equal("http://127.0.0.1:12345", provider.CurrentHttpUri);
        }

        [Fact]
        public async Task HttpUri_NotAdvertisedBeforeStart_AdvertisedWithLiveListenerAfterStart()
        {
            // Arrange: a host with only the ASP.NET Core integration configured,
            // so no gRPC worker connection is attempted during startup.
            var builder = new HostBuilder();
            builder.ConfigureServices(services =>
            {
                services.AddOptions();
                services.Configure<WorkerOptions>(_ => { });
                services.AddSingleton<IFunctionMetadataManager>(new StubFunctionMetadataManager());
                services.AddSingleton<IHttpCoordinator, DefaultHttpCoordinator>();
            });
            builder.ConfigureAspNetCoreIntegration();
            using IHost host = builder.Build();

            WorkerOptions workerOptions = host.Services.GetRequiredService<IOptions<WorkerOptions>>().Value;
            IHttpUriProvider httpUriProvider = host.Services.GetRequiredService<IHttpUriProvider>();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Task<string> waitTask = httpUriProvider.GetHttpUriAsync(timeout.Token);

            // Nothing is advertised before the host starts listening.
            Assert.False(workerOptions.Capabilities.ContainsKey(Constants.HttpUriCapability));
            Assert.False(waitTask.IsCompleted);
            Assert.Null(httpUriProvider.CurrentHttpUri);

            // Act
            await host.StartAsync();
            try
            {
                // Assert: the advertised URI is the actual bound endpoint...
                Assert.True(workerOptions.Capabilities.TryGetValue(Constants.HttpUriCapability, out string? httpUri));
                Assert.NotNull(httpUri);
                var uri = new Uri(httpUri!);
                Assert.Equal(Uri.UriSchemeHttp, uri.Scheme);
                Assert.Equal(IPAddress.Loopback.ToString(), uri.Host);
                Assert.NotEqual(0, uri.Port);

                IServerAddressesFeature addressesFeature = host.Services.GetRequiredService<IServer>()
                    .Features.Get<IServerAddressesFeature>()!;
                Assert.Contains(httpUri, addressesFeature.Addresses);

                // ...it matches what the provider reports...
                Assert.Equal(httpUri, await waitTask);
                Assert.Equal(httpUri, httpUriProvider.CurrentHttpUri);

                // ...and the listener is actually accepting connections on it.
                using var tcpClient = new TcpClient();
                await tcpClient.ConnectAsync(IPAddress.Loopback, uri.Port);
                Assert.True(tcpClient.Connected);
            }
            finally
            {
                await host.StopAsync();
            }
        }

        [Fact]
        public void HttpUriAdvertisementService_StartsAfterWebHost_AndBeforeGrpcWorker()
        {
            // Hosted services start in registration order. The web host (Kestrel)
            // and the advertisement must both start before the gRPC worker hosted
            // service connects to the host, so initialization and environment
            // reload responses can only ever carry a listener-ready HttpUri.
            var builder = new HostBuilder();
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                // Dummy values so resolving the gRPC worker hosted service does
                // not fail on missing HostEndpoint configuration. This test only
                // builds the host; it never starts it, so no connection is made.
                ["Functions:Worker:HostEndpoint"] = "http://127.0.0.1:50051",
                ["Functions:Worker:RequestId"] = "test-request-id",
                ["Functions:Worker:WorkerId"] = "test-worker-id"
            }));
            builder.ConfigureFunctionsWebApplication();
            using IHost host = builder.Build();

            List<string> hostedServiceNames = host.Services.GetServices<IHostedService>()
                .Select(service => service.GetType().Name)
                .ToList();

            int webHostIndex = hostedServiceNames.FindIndex(name => name.Contains("WebHost", StringComparison.Ordinal));
            int advertisementIndex = hostedServiceNames.IndexOf(nameof(HttpUriAdvertisementService));
            int workerIndex = hostedServiceNames.IndexOf("WorkerHostedService");

            Assert.True(webHostIndex >= 0, $"No web host service registered. Services: {string.Join(", ", hostedServiceNames)}");
            Assert.True(advertisementIndex > webHostIndex,
                $"HttpUriAdvertisementService must start after the web host. Services: {string.Join(", ", hostedServiceNames)}");
            Assert.True(workerIndex > advertisementIndex,
                $"WorkerHostedService must start after HttpUriAdvertisementService. Services: {string.Join(", ", hostedServiceNames)}");
        }

        [Fact]
        public async Task HttpUriAdvertisementService_HttpsOnlyListener_FailsHostStartupExplicitly()
        {
            // A server that is listening but exposes no HTTP address
            // (HTTPS-only) is a deterministic discovery failure: no retry can
            // fix it, and nothing in production awaits the provider, so
            // StartAsync must fail host startup explicitly instead of letting
            // the worker start without HttpUri.
            var provider = new HttpUriProvider();
            var services = new ServiceCollection();
            services.AddOptions();
            services.Configure<WorkerOptions>(_ => { });
            services.AddSingleton<IServer>(new StubHttpsOnlyServer());
            IServiceProvider serviceProvider = services.BuildServiceProvider();

            using IHost dummyHost = new HostBuilder().Build();
            IHostApplicationLifetime lifetime = dummyHost.Services.GetRequiredService<IHostApplicationLifetime>();
            var service = new HttpUriAdvertisementService(
                serviceProvider, provider, lifetime, new ExtensionTrace(NullLoggerFactory.Instance));

            InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.StartAsync(CancellationToken.None));
            Assert.Contains("https://127.0.0.1:8443", exception.Message, StringComparison.Ordinal);

            // The provider is faulted with the same failure.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            InvalidOperationException providerException = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.GetHttpUriAsync(timeout.Token));
            Assert.Same(exception, providerException);
        }

        [Fact]
        public async Task HttpUri_BindFailure_FailsHostStartupExplicitly()
        {
            // Arrange: occupy a loopback port, then point Kestrel at it.
            using var occupied = new TcpListener(IPAddress.Loopback, 0);
            occupied.Start();
            int occupiedPort = ((IPEndPoint)occupied.LocalEndpoint).Port;

            var builder = new HostBuilder();
            builder.ConfigureServices(services =>
            {
                services.AddOptions();
                services.Configure<WorkerOptions>(_ => { });
                services.AddSingleton<IFunctionMetadataManager>(new StubFunctionMetadataManager());
                services.AddSingleton<IHttpCoordinator, DefaultHttpCoordinator>();
            });
            builder.ConfigureAspNetCoreIntegration();
            builder.ConfigureWebHostDefaults(webBuilder => webBuilder.UseUrls($"http://127.0.0.1:{occupiedPort}"));
            using IHost host = builder.Build();

            WorkerOptions workerOptions = host.Services.GetRequiredService<IOptions<WorkerOptions>>().Value;

            // Act: startup must fail fast with the bind error instead of
            // advertising an endpoint that never becomes ready.
            IOException exception = await Assert.ThrowsAsync<IOException>(() => host.StartAsync());

            // Assert
            Assert.Contains(occupiedPort.ToString(), exception.Message, StringComparison.Ordinal);
            Assert.False(workerOptions.Capabilities.ContainsKey(Constants.HttpUriCapability));
        }

        /// <summary>
        /// No functions are registered in these test hosts, so no metadata is needed.
        /// </summary>
        private sealed class StubFunctionMetadataManager : IFunctionMetadataManager
        {
            public Task<ImmutableArray<IFunctionMetadata>> GetFunctionMetadataAsync(string directory)
                => Task.FromResult(ImmutableArray<IFunctionMetadata>.Empty);
        }

        /// <summary>
        /// A server that is listening, but only on an HTTPS address, so no HTTP
        /// endpoint can be advertised.
        /// </summary>
        private sealed class StubHttpsOnlyServer : IServer
        {
            public StubHttpsOnlyServer()
            {
                Features.Set<IServerAddressesFeature>(new StubServerAddressesFeature());
            }

            public IFeatureCollection Features { get; } = new FeatureCollection();

            public void Dispose()
            {
            }

            public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken) where TContext : notnull
                => Task.CompletedTask;

            public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        }

        private sealed class StubServerAddressesFeature : IServerAddressesFeature
        {
            public ICollection<string> Addresses { get; } = new List<string> { "https://127.0.0.1:8443" };

            public bool PreferHostingUrls { get; set; }
        }
    }
}
