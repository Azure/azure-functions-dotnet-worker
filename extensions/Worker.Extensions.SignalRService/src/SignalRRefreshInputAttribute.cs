// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using Microsoft.Azure.Functions.Worker.Extensions.Abstractions;

namespace Microsoft.Azure.Functions.Worker
{
    /// <summary>
    /// Refreshes the authentication of a live SignalR client connection without reconnecting.
    /// Provides a <see cref="SignalRRefreshResult"/> containing the outcome and, on success, the refreshed token and its lifetime.
    /// </summary>
    public sealed class SignalRRefreshInputAttribute : InputBindingAttribute
    {
        /// <summary>
        /// Gets or sets the app setting name that contains the Azure SignalR connection string.
        /// </summary>
        public string? ConnectionStringSetting { get; set; }

        /// <summary>
        /// Gets or sets the name of the hub to which the SignalR client is connected.
        /// </summary>
        public string? HubName { get; set; }

        /// <summary>
        /// Gets or sets the connection token of the live client connection to refresh.
        /// When omitted, the binding reads the X-SignalR-Connection-Token header if an HTTP request is available.
        /// Set this property for non-HTTP-triggered functions.
        /// </summary>
        public string? ConnectionToken { get; set; }

        /// <summary>
        /// Gets or sets the maximum refreshed service access token lifetime in seconds.
        /// </summary>
        public int TokenLifetimeSeconds { get; set; }

        /// <summary>
        /// Gets or sets the user ID to match against the existing connection identity.
        /// </summary>
        public string? UserId { get; set; }

        /// <summary>
        /// Gets or sets the JWT token whose claims will be added to the user claims.
        /// </summary>
        public string? IdToken { get; set; }

        /// <summary>
        /// Gets or sets the claim type list used to filter the claims in the <see cref="IdToken"/>.
        /// </summary>
        public string[]? ClaimTypeList { get; set; }

        /// <summary>
        /// Gets or sets the Unix-seconds claim in a validated ID token used to update the application authentication deadline.
        /// When omitted, the existing deadline is preserved.
        /// </summary>
        public string? AuthenticationExpiresOnClaimType { get; set; }
    }
}
