// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore
{
    /// <summary>
    /// Provides the HTTP URI of the ASP.NET Core integration endpoint.
    /// The URI is only available once Kestrel is listening: it is the actual
    /// bound endpoint reported by the server, not a port picked in advance.
    /// </summary>
    internal interface IHttpUriProvider
    {
        /// <summary>
        /// The advertised HTTP URI, once the listener is ready; otherwise null.
        /// </summary>
        string? CurrentHttpUri { get; }

        /// <summary>
        /// Returns a task that completes with the HTTP URI once the listener is
        /// accepting connections, or faults if listener startup fails.
        /// </summary>
        Task<string> GetHttpUriAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Records the bound endpoint. Returns false if the outcome was already set.
        /// </summary>
        bool TrySetHttpUri(string httpUri);

        /// <summary>
        /// Records a listener startup failure. Returns false if the outcome was already set.
        /// </summary>
        bool TrySetException(Exception exception);
    }

    internal sealed class HttpUriProvider : IHttpUriProvider
    {
        private readonly TaskCompletionSource<string> _httpUriSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? CurrentHttpUri => _httpUriSource.Task.IsCompletedSuccessfully ? _httpUriSource.Task.Result : null;

        public Task<string> GetHttpUriAsync(CancellationToken cancellationToken)
        {
            // WaitAsync cancels only this waiter; the shared source is unaffected
            // so other waiters (and the advertisement) keep working.
            return _httpUriSource.Task.WaitAsync(cancellationToken);
        }

        public bool TrySetHttpUri(string httpUri)
        {
            if (string.IsNullOrEmpty(httpUri))
            {
                throw new ArgumentException("Value cannot be null or empty.", nameof(httpUri));
            }

            return _httpUriSource.TrySetResult(httpUri);
        }

        public bool TrySetException(Exception exception)
        {
            ArgumentNullException.ThrowIfNull(exception, nameof(exception));
            return _httpUriSource.TrySetException(exception);
        }
    }
}
