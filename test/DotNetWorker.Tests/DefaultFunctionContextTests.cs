// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Worker.Core.Invocation;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Microsoft.Azure.Functions.Worker.Tests
{
    public class DefaultFunctionContextTests
    {
        DefaultFunctionContext _defaultFunctionContext;
        IServiceScopeFactory _serviceScopeFactory;
        IServiceProvider _serviceProvider;

        public DefaultFunctionContextTests()
        {
            IServiceCollection serviceCollection = new ServiceCollection();
            serviceCollection.AddSingleton<SingletonService>();
            serviceCollection.AddTransient<TransientService>();
            serviceCollection.AddTransient<AsyncTransientService>();
            serviceCollection.AddScoped<ScopedService>();
            _serviceProvider = serviceCollection.BuildServiceProvider();
            _serviceScopeFactory = _serviceProvider.GetService<IServiceScopeFactory>();

            var invocation = new Mock<FunctionInvocation>(MockBehavior.Strict).Object;
            var definition = new Mock<FunctionDefinition>(MockBehavior.Strict).Object;
            var features = new InvocationFeatures(Enumerable.Empty<IInvocationFeatureProvider>());

            features.Set<FunctionDefinition>(definition);
            features.Set<FunctionInvocation>(invocation);

            _defaultFunctionContext = new DefaultFunctionContext(_serviceScopeFactory, features, CancellationToken.None);
        }

        [Fact]
        public async Task CreateAndDisposeInstanceServicesTestAsync()
        {
            var services = _defaultFunctionContext.InstanceServices;
            Assert.NotNull(services);
            var singletonService = services.GetService<SingletonService>();
            var asyncTransientService = services.GetService<AsyncTransientService>();
            var transientService = services.GetService<TransientService>();
            var scopedService = services.GetService<ScopedService>();
            Assert.NotNull(scopedService);
            Assert.NotNull(transientService);
            Assert.NotNull(singletonService);
            Assert.NotNull(asyncTransientService);

            await _defaultFunctionContext.DisposeAsync();

            Assert.Throws<ObjectDisposedException>(services.GetService<SingletonService>);
            Assert.Throws<ObjectDisposedException>(services.GetService<AsyncTransientService>);
            Assert.Throws<ObjectDisposedException>(services.GetService<TransientService>);
            Assert.Throws<ObjectDisposedException>(services.GetService<ScopedService>);
            Assert.True(scopedService.IsDisposed);
            Assert.True(transientService.IsDisposed);
            Assert.True(asyncTransientService.IsAsyncDisposed);
            Assert.False(singletonService.IsDisposed);
        }

        [Fact]
        public async Task DisposeAsync_DisposesActivatedInstanceButNotRegisteredSingleton()
        {
            var singleton = _defaultFunctionContext.InstanceServices.GetRequiredService<SingletonService>();
            var instance = new DefaultFunctionActivator().CreateInstance<SingletonService>(_defaultFunctionContext);

            Assert.NotSame(singleton, instance);
            Assert.False(instance.IsDisposed);
            await _defaultFunctionContext.DisposeAsync();

            Assert.True(instance.IsDisposed);
            Assert.False(singleton.IsDisposed);
        }

        [Fact]
        public async Task DisposeAsync_PrefersAsyncFunctionDisposalBeforeScope()
        {
            var function = new DefaultFunctionActivator().CreateInstance<AsyncFunction>(_defaultFunctionContext);

            await _defaultFunctionContext.DisposeAsync();
            await _defaultFunctionContext.DisposeAsync();

            Assert.Equal(1, function.AsyncDisposeCount);
            Assert.False(function.SyncDisposeCalled);
            Assert.False(function.DependencyDisposedEarly);
            Assert.True(function.Dependency.IsDisposed);
        }

        [Theory]
        [InlineData(true, false, "function")]
        [InlineData(false, true, "dependency")]
        [InlineData(true, true, "function")]
        public async Task DisposeAsync_FinishesCleanupAndReportsFirstFailure(bool failFunction, bool failDependency, string expected)
        {
            var services = _defaultFunctionContext.InstanceServices;
            var activator = new DefaultFunctionActivator();
            var first = activator.CreateInstance<TransientService>(_defaultFunctionContext);
            var function = activator.CreateInstance<AsyncFunction>(_defaultFunctionContext);
            function.ThrowOnDispose = failFunction;
            function.Dependency.ThrowOnDispose = failDependency;

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _defaultFunctionContext.DisposeAsync().AsTask());

            Assert.Equal(expected, error.Message);
            Assert.True(first.IsDisposed);
            Assert.True(function.Dependency.IsDisposed);
            Assert.NotSame(services, _defaultFunctionContext.InstanceServices);
            await _defaultFunctionContext.DisposeAsync();
        }

        private sealed class AsyncFunction : IDisposable, IAsyncDisposable
        {
            public AsyncFunction(ScopedService dependency) => Dependency = dependency;

            public ScopedService Dependency { get; }
            public bool ThrowOnDispose { get; set; }
            public int AsyncDisposeCount { get; private set; }
            public bool SyncDisposeCalled { get; private set; }
            public bool DependencyDisposedEarly { get; private set; }

            public void Dispose() => SyncDisposeCalled = true;

            public async ValueTask DisposeAsync()
            {
                await Task.Yield();
                AsyncDisposeCount++;
                DependencyDisposedEarly = Dependency.IsDisposed;
                if (ThrowOnDispose)
                {
                    throw new InvalidOperationException("function");
                }
            }
        }

        // service classes for testing
        private class SingletonService : IDisposable
        {
            public SingletonService() { }
            public bool IsDisposed { get; private set; }
            public void Dispose()
            {
                IsDisposed = true;
            }
        }

        private class TransientService : SingletonService { }

        private sealed class ScopedService : IDisposable
        {
            public bool IsDisposed { get; private set; }
            public bool ThrowOnDispose { get; set; }

            public void Dispose()
            {
                IsDisposed = true;
                if (ThrowOnDispose)
                {
                    throw new InvalidOperationException("dependency");
                }
            }
        }

        private class AsyncTransientService : TransientService, IAsyncDisposable
        {
            public bool IsAsyncDisposed { get; private set; }

            public ValueTask DisposeAsync()
            {
                IsAsyncDisposed = true;
                return default;
            }
        }
    }
}
