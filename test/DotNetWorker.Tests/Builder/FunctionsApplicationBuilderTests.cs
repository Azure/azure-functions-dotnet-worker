// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
using FuncApp = Microsoft.Azure.Functions.Worker.Builder.FunctionsApplication;

namespace Microsoft.Azure.Functions.Worker.Tests.Builder
{
    public class FunctionsApplicationBuilderTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("Development")]
        [InlineData("Staging")]
        [InlineData("Production")]
        [InlineData("Other")]
        public void CreateBuilder_AzureFunctionsEnvironment_IsSet(string value)
        {
            // Explicitly set to null to ensure this is not impacted by any existing value.
            Environment.SetEnvironmentVariable("AZURE_FUNCTIONS_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", null);
            if (!string.IsNullOrEmpty(value))
            {
                Environment.SetEnvironmentVariable("AZURE_FUNCTIONS_ENVIRONMENT", value);
            }

            var builder = FuncApp.CreateBuilder([]);
            Assert.Equal(value, builder.Configuration["ENVIRONMENT"]);
            Assert.Equal(value ?? "Production", builder.Environment.EnvironmentName);

            IHost host = builder.Build();
            IConfiguration config = host.Services.GetService<IConfiguration>();
            IHostEnvironment env = host.Services.GetService<IHostEnvironment>();
            Assert.Equal(value, config["ENVIRONMENT"]);
            Assert.Equal(value ?? "Production", env.EnvironmentName);
        }

        [Fact]
        public void CreateBuilder_ConfigurationSources_AreNotDuplicated()
        {
            // Regression test for #3329: HostApplicationBuilder already applies the
            // default configuration sources, so the bootstrap host builder must not
            // re-apply them via ConfigureDefaults or each appsettings file is loaded twice.
            Environment.SetEnvironmentVariable("AZURE_FUNCTIONS_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", null);

            var builder = FuncApp.CreateBuilder([]);

            // Each JSON configuration file must be registered exactly once as a source.
            // (Environment-variables and command-line sources are intentionally added
            // more than once: once by the HostApplicationBuilder defaults and again by
            // ConfigureFunctionsWorkerDefaults, which adds its own command-line source
            // with the --functions-* switch mappings.)
            var jsonSources = builder.Configuration.Sources
                .OfType<JsonConfigurationSource>()
                .GroupBy(s => s.Path)
                .ToList();

            Assert.Contains(jsonSources, g => g.Key == "appsettings.json");
            Assert.Contains(jsonSources, g => g.Key == $"appsettings.{builder.Environment.EnvironmentName}.json");
            Assert.All(jsonSources, g => Assert.Single(g));

            // The same must hold for the providers built from those sources.
            IHost host = builder.Build();
            IConfigurationRoot config = (IConfigurationRoot)host.Services.GetRequiredService<IConfiguration>();
            var jsonProviders = config.Providers
                .OfType<JsonConfigurationProvider>()
                .GroupBy(p => p.Source.Path)
                .ToList();

            Assert.Contains(jsonProviders, g => g.Key == "appsettings.json");
            Assert.Contains(jsonProviders, g => g.Key == $"appsettings.{builder.Environment.EnvironmentName}.json");
            Assert.All(jsonProviders, g => Assert.Single(g));
        }
    }
}
