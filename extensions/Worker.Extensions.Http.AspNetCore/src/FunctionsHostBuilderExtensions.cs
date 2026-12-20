// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore.AspNetMiddleware;
using Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Extensions.Hosting
{
    /// <summary>
    /// Provides extension methods to work with a <see cref="IHostBuilder"/>.
    /// </summary>
    public static class FunctionsHostBuilderExtensions
    {
        private const string AspNetCoreIntegrationConfiguredKey = "__FunctionsAspNetCoreConfigured";

        /// <summary>
        /// Configures the worker to use the ASP.NET Core integration, enabling advanced HTTP features.
        /// </summary>
        /// <param name="builder">The <see cref="IHostBuilder"/> to configure.</param>
        /// <returns>The same instance of the <see cref="IHostBuilder"/> for chaining.</returns>
        public static IHostBuilder ConfigureFunctionsWebApplication(this IHostBuilder builder)
        {
            return builder.ConfigureFunctionsWebApplication(_ => { });
        }

        /// <summary>
        /// Configures the worker to use the ASP.NET Core integration, enabling advanced HTTP features.
        /// </summary>
        /// <param name="builder">The <see cref="IHostBuilder"/> to configure.</param>
        /// <param name="configureWorker">The worker configure callback.</param>
        /// <returns>The same instance of the <see cref="IHostBuilder"/> for chaining.</returns>
        public static IHostBuilder ConfigureFunctionsWebApplication(this IHostBuilder builder, Action<IFunctionsWorkerApplicationBuilder> configureWorker)
        {
            return builder.ConfigureFunctionsWebApplication((_, workerAppBuilder) =>
            {
                configureWorker?.Invoke(workerAppBuilder);
            });
        }

        /// <summary>
        /// Configures the worker to use the ASP.NET Core integration, enabling advanced HTTP features.
        /// </summary>
        /// <param name="builder">The <see cref="IHostBuilder"/> to configure.</param>
        /// <param name="configureWorker">The worker configure callback.</param>
        /// <returns>The same instance of the <see cref="IHostBuilder"/> for chaining.</returns>
        public static IHostBuilder ConfigureFunctionsWebApplication(this IHostBuilder builder, Action<HostBuilderContext, IFunctionsWorkerApplicationBuilder> configureWorker)
        {
            // Configure the ASP.NET Core integration first: hosted services start in
            // registration order, so Kestrel (GenericWebHostService) and the HTTP URI
            // advertisement must be registered before the gRPC worker hosted service
            // (registered by ConfigureFunctionsWorkerDefaults). That ordering is what
            // guarantees the HttpUri capability is only ever advertised after the
            // listener is accepting connections, covering initialization and
            // environment reload; see HttpUriAdvertisementService.
            builder.ConfigureAspNetCoreIntegration();

            builder.ConfigureFunctionsWorkerDefaults((hostBuilderContext, workerAppBuilder) =>
            {
                workerAppBuilder.UseAspNetCoreIntegration();
                configureWorker?.Invoke(hostBuilderContext, workerAppBuilder);
            });

            return builder;
        }

        internal static IHostBuilder ConfigureAspNetCoreIntegration(this IHostBuilder builder)
        {
            if (builder.Properties.TryGetValue(AspNetCoreIntegrationConfiguredKey, out var alreadyConfiguredObj) &&
                alreadyConfiguredObj is bool alreadyConfigured &&
                alreadyConfigured)
            {
                // Already configured, don't do it twice
                return builder;
            }

            builder.Properties[AspNetCoreIntegrationConfiguredKey] = true;

            // Configure the web host first so its hosted service (Kestrel) is
            // registered before HttpUriAdvertisementService below. Hosted services
            // start in registration order, so the advertisement runs after Kestrel
            // has bound and is listening.
            builder.ConfigureWebHostDefaults(webBuilder =>
            {
                // Bind an ephemeral port on loopback and let Kestrel pick it at bind
                // time. Pre-selecting a port (and releasing it before Kestrel bound)
                // let another process take the port first; the actual bound endpoint
                // is reported by HttpUriAdvertisementService once listening.
                webBuilder.UseUrls("http://127.0.0.1:0");
                webBuilder.Configure(b =>
                {
                    b.UseForwardedHeaders();
                    b.UseRouting();
                    b.UseMiddleware<WorkerRequestServicesMiddleware>();
                    // TODO: provide a way for customers to configure their middleware pipeline here
                    b.UseEndpoints(endpoints =>
                    {
                        var dataSource = endpoints.ServiceProvider.GetRequiredService<FunctionsEndpointDataSource>();
                        endpoints.DataSources.Add(dataSource);
                    });
                });
            });

            builder.ConfigureServices(services =>
            {
                services.AddSingleton<FunctionsEndpointDataSource>();
                services.AddSingleton<ExtensionTrace>();
                services.AddSingleton<IHttpUriProvider, HttpUriProvider>();
                services.AddHostedService<HttpUriAdvertisementService>();
                services.Configure<ForwardedHeadersOptions>(options =>
                {
                    // By default, the X-Forwarded-For, X-Forwarded-Host, and X-Forwarded-Proto headers
                    // are sent by the host and will be processed by the worker.
                    options.ForwardedHeaders = ForwardedHeaders.All;
                });
            });

            return builder;
        }
    }
}
