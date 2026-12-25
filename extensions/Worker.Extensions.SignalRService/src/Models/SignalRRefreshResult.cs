// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Text.Json.Serialization;

namespace Microsoft.Azure.Functions.Worker
{
    /// <summary>Contains the result of refreshing a live SignalR connection.</summary>
    public sealed class SignalRRefreshResult
    {
        /// <summary>Gets or sets the suggested HTTP status code for the refresh outcome.</summary>
        [JsonPropertyName("statusCode")]
        public int StatusCode { get; set; }

        /// <summary>Gets or sets the refreshed connection information on success, or <see langword="null"/> on failure.</summary>
        [JsonPropertyName("connectionInfo")]
        public SignalRConnectionInfo? ConnectionInfo { get; set; }
    }
}
