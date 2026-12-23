// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

namespace Microsoft.Azure.Functions.Worker
{
    /// <summary>Contains the result of refreshing a live SignalR connection.</summary>
    public sealed class SignalRRefreshResult
    {
        /// <summary>Gets or sets the refresh outcome.</summary>
        public SignalRRefreshStatus Status { get; set; }

        /// <summary>Gets or sets the refreshed connection information on success.</summary>
        public SignalRConnectionInfo? ConnectionInfo { get; set; }
    }

    /// <summary>Outcomes reported by the SignalR refresh binding.</summary>
    public enum SignalRRefreshStatus
    {
        /// <summary>The refresh succeeded.</summary>
        Succeeded = 0,
        /// <summary>The connection token was missing.</summary>
        MissingConnectionToken = 1,
        /// <summary>The ID token or its required claims were missing or invalid.</summary>
        Unauthorized = 2,
        /// <summary>The user ID did not match the existing connection.</summary>
        Forbidden = 3,
        /// <summary>The connection was missing, disconnected, or did not support refresh.</summary>
        ConnectionNotFound = 4,
    }
}
