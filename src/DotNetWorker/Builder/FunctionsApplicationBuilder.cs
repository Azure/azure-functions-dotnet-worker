// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace Microsoft.Azure.Functions.Worker.Builder;

/// <summary>
/// A builder for Azure Functions worker applications.
/// </summary>
public class FunctionsApplicationBuilder : IHostApplicationBuilder, IFunctionsWorkerApplicationBuilder
{
    private readonly HostApplicationBuilder _hostApplicationBuilder;
    private readonly BootstrapHostBuilder _bootstrapHostBuilder;
    private readonly IFunctionsWorkerApplicationBuilder _functionsWorkerApplicationBuilder;

    private bool _hasBuilt = false;

    internal const string SkipDefaultWorkerMiddlewareKey = "__SkipDefaultWorkerMiddleware";

    internal FunctionsApplicationBuilder(string[]? args)
    {
        var configuration = new ConfigurationManager();
        configuration.AddEnvironmentVariables("AZURE_FUNCTIONS_");

        _hostApplicationBuilder = new HostApplicationBuilder(new HostApplicationBuilderSettings
        {
            Configuration = configuration,
            // Pass the command-line args through so they are applied once by the
            // HostApplicationBuilder defaults below (host configuration + app configuration).
            Args = args
        });

        _bootstrapHostBuilder = new BootstrapHostBuilder(_hostApplicationBuilder);

        // We'll set the default middleware up just before we build.
        _bootstrapHostBuilder.Context.Properties[SkipDefaultWorkerMiddlewareKey] = true;

        // NOTE: Do not call ConfigureDefaults(args) here. The HostApplicationBuilder
        // constructor above already applies the same defaults (appsettings.json,
        // appsettings.{Environment}.json, environment variables, command-line args,
        // logging, metrics) via HostingHostBuilderExtensions.ApplyDefaultAppConfiguration
        // and AddDefaultServices. Calling ConfigureDefaults on the bootstrap builder
        // re-applies all of them, duplicating the configuration sources (see #3329).
        _bootstrapHostBuilder
                    .ConfigureServices(services =>
                    {
                        // The console logger can result in duplicate logging.
                        List<ServiceDescriptor> toRemove = services
                            .Where(d => d.ServiceType == typeof(ILoggerProvider)
                                && d.ImplementationType == typeof(ConsoleLoggerProvider))
                            .ToList();

                        foreach (var descriptor in toRemove)
                        {
                            services.Remove(descriptor);
                        }
                    })
                    .ConfigureFunctionsWorkerDefaults();

        _functionsWorkerApplicationBuilder = InitializeHosting(_bootstrapHostBuilder);
    }

    /// <inheritdoc/>
    public IDictionary<object, object> Properties => ((IHostApplicationBuilder)_hostApplicationBuilder).Properties;

    /// <inheritdoc/>
    IConfigurationManager IHostApplicationBuilder.Configuration => Configuration;

    /// <inheritdoc/>
    public ConfigurationManager Configuration => _hostApplicationBuilder.Configuration;

    /// <inheritdoc/>
    public IHostEnvironment Environment => _bootstrapHostBuilder.Context.HostingEnvironment;

    /// <inheritdoc/>
    public ILoggingBuilder Logging => _hostApplicationBuilder.Logging;

    /// <inheritdoc/>
    public IMetricsBuilder Metrics => _hostApplicationBuilder.Metrics;

    /// <inheritdoc />
    public IServiceCollection Services => _hostApplicationBuilder.Services;

    /// <summary>
    /// Only available to AspNetCore extension (and maybe not even there in the future)
    /// </summary>
    internal IHostBuilder HostBuilder => _bootstrapHostBuilder;

    /// <summary>
    /// Run the given actions to initialize the host. This can only be called once.
    /// </summary>
    /// <returns>An initialized <see cref="IHost"/>.</returns>
    public IHost Build()
    {
        if (_hasBuilt)
        {
            throw new InvalidOperationException("The application has already been built.");
        }

        // we skipped this; make sure we add it at the end
        this.UseDefaultWorkerMiddleware();

        _hasBuilt = true;

        return _hostApplicationBuilder.Build();
    }

    /// <inheritdoc/>
    public void ConfigureContainer<TContainerBuilder>(IServiceProviderFactory<TContainerBuilder> factory, Action<TContainerBuilder>? configure = null) where TContainerBuilder : notnull
    {
        _hostApplicationBuilder.ConfigureContainer(factory, configure);
    }

    private IFunctionsWorkerApplicationBuilder InitializeHosting(BootstrapHostBuilder bootstrapHostBuilder)
    {
        bootstrapHostBuilder.ApplyServiceProviderFactory();
        bootstrapHostBuilder.RunDefaultCallbacks();

        IFunctionsWorkerApplicationBuilder functionsWorkerApplicationBuilder = null!;

        foreach (var descriptor in Services)
        {
            if (descriptor.ServiceType == typeof(IFunctionsWorkerApplicationBuilder))
            {
                functionsWorkerApplicationBuilder = (IFunctionsWorkerApplicationBuilder)descriptor.ImplementationInstance!;
                break;
            }
        }

        // Grab the HostBuilderContext from the property bag to use in the ConfigureWebHostBuilder. Then
        // grab the IWebHostEnvironment from the webHostContext. This also matches the instance in the IServiceCollection.
        //var hostContext = (HostBuilderContext)bootstrapHostBuilder.Properties[typeof(HostBuilderContext)];

        //Host = new ConfigureHostBuilder(bootstrapHostBuilder.Context, Configuration, Services);
        //WebHost = new ConfigureWebHostBuilder(webHostContext, Configuration, Services);

        return functionsWorkerApplicationBuilder;
    }

    /// <inheritdoc/>
    public IFunctionsWorkerApplicationBuilder Use(Func<FunctionExecutionDelegate, FunctionExecutionDelegate> middleware)
    {
        if (_hasBuilt)
        {
            throw new InvalidOperationException("The application has already been built.");
        }

        return _functionsWorkerApplicationBuilder.Use(middleware);
    }
}
