// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Worker.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Azure.Functions.Worker
{
    internal sealed class DefaultFunctionContext : FunctionContext, IAsyncDisposable
    {
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly FunctionInvocation _invocation;
        private IServiceScope? _instanceServicesScope;
        private IServiceProvider? _instanceServices;
        private BindingContext? _bindingContext;
        private Stack<object>? _disposableInstances;

        public DefaultFunctionContext(IServiceScopeFactory serviceScopeFactory, IInvocationFeatures features, CancellationToken cancellationToken = default)
        {
            _serviceScopeFactory = serviceScopeFactory ?? throw new ArgumentNullException(nameof(serviceScopeFactory));
            Features = features ?? throw new ArgumentNullException(nameof(features));
            CancellationToken = cancellationToken;

            _invocation = features.Get<FunctionInvocation>() ?? throw new InvalidOperationException($"The '{nameof(FunctionInvocation)}' feature is required.");
            FunctionDefinition = features.Get<FunctionDefinition>() ?? throw new InvalidOperationException($"The {nameof(Worker.FunctionDefinition)} feature is required.");
        }

        public override string InvocationId => _invocation.Id;

        public override string FunctionId => _invocation.FunctionId;

        public override FunctionDefinition FunctionDefinition { get; }

        public override IDictionary<object, object> Items { get; set; } = new Dictionary<object, object>();

        public override IInvocationFeatures Features { get; }

        public override CancellationToken CancellationToken { get; }

        public override IServiceProvider InstanceServices
        {
            get
            {
                if (_instanceServicesScope == null)
                {
                    _instanceServicesScope = _serviceScopeFactory.CreateScope();
                    _instanceServices = _instanceServicesScope.ServiceProvider;
                }

                return _instanceServices!;
            }

            set => _instanceServices = value;
        }

        public override TraceContext TraceContext => _invocation.TraceContext;

        public override BindingContext BindingContext => _bindingContext ??= new DefaultBindingContext(this);

        public override RetryContext RetryContext => Features.GetRequired<IExecutionRetryFeature>().Context;

        internal void RegisterForDisposal(object instance)
        {
            if (instance is IDisposable or IAsyncDisposable)
            {
                (_disposableInstances ??= new()).Push(instance);
            }
        }

        public async ValueTask DisposeAsync()
        {
            // Dispose functions after output serialization, while their dependencies are still available.
            ExceptionDispatchInfo? firstFailure = null;
            while (_disposableInstances is { Count: > 0 })
            {
                var instance = _disposableInstances.Pop();
                try
                {
                    if (instance is IAsyncDisposable asyncInstance)
                    {
                        await asyncInstance.DisposeAsync();
                    }
                    else
                    {
                        ((IDisposable)instance).Dispose();
                    }
                }
                catch (Exception ex) when (!ex.IsFatal())
                {
                    firstFailure ??= ExceptionDispatchInfo.Capture(ex);
                }
            }

            try
            {
                if (_instanceServicesScope is IAsyncDisposable asyncServiceScope)
                {
                    await asyncServiceScope.DisposeAsync();
                }

                _instanceServicesScope?.Dispose();
            }
            catch (Exception ex) when (!ex.IsFatal())
            {
                firstFailure ??= ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                _instanceServicesScope = null;
                _instanceServices = null;
            }

            firstFailure?.Throw();
        }
    }
}
