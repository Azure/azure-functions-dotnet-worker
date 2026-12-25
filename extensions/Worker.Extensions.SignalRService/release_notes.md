## What's Changed

<!-- Please add your release notes in the following format:
- My change description (#PR/#issue)
-->

### Microsoft.Azure.Functions.Worker.Extensions.SignalRService <version>

- Added serverless authentication refresh support. Use `[SignalRRefreshInput]` to refresh a live connection without reconnecting. Set `ConnectionToken` explicitly for non-HTTP-triggered functions; HTTP-triggered functions can read it from the `X-SignalR-Connection-Token` header. `SignalRRefreshResult` provides a suggested HTTP `StatusCode` and, on success, `ConnectionInfo` with the refreshed token. Set `EnableAuthenticationRefresh` on the negotiate binding to return `TokenLifetimeSeconds` so the client can schedule its refresh. Set `AuthenticationExpiresOnClaimType` explicitly on negotiate and refresh to derive the application authentication deadline from an already validated ID token.
- Class-based isolated hubs, including `ServerlessHub<T>`, can call `NegotiateWithTokenLifetimeAsync`, `RefreshConnectionAuthenticationAsync`, and `GetConnectionClaimsAsync` directly. `NegotiateAsync` continues to return only the URL and access token.
