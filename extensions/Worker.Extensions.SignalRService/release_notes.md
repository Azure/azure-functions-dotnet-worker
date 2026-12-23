## What's Changed

<!-- Please add your release notes in the following format:
- My change description (#PR/#issue)
-->

### Microsoft.Azure.Functions.Worker.Extensions.SignalRService <version>

- Added serverless authentication refresh support. Use `[SignalRRefreshInput]` with `SignalRRefreshResult` to refresh a live connection without reconnecting and map the outcome to an HTTP response. Set `EnableAuthenticationRefresh` on the negotiate binding to return the token lifetime. Set `AuthenticationExpiresOnClaimType` explicitly on negotiate and refresh to derive the application authentication deadline from an already validated ID token. .NET isolated hubs can also call `ServerlessHub.RefreshConnectionAuthenticationAsync`/`GetConnectionClaimsAsync` directly.
- `SignalRConnectionInfo` now includes `TokenLifetimeSeconds` so a refresh-aware client can schedule its refresh before the token expires.
