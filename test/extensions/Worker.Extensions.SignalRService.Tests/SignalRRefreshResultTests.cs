// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Text.Json;
using Microsoft.Azure.Functions.Worker;

namespace Worker.Extensions.SignalRService.Tests;

public class SignalRRefreshResultTests
{
    [Fact]
    public void ReadsSuccessfulWebJobsRefreshResult()
    {
        var result = JsonSerializer.Deserialize<SignalRRefreshResult>(
            """{"statusCode":200,"connectionInfo":{"url":null,"accessToken":"refreshed-token","tokenLifetimeSeconds":120}}""",
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(result);
        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(result.ConnectionInfo);
        Assert.Null(result.ConnectionInfo.Url);
        Assert.Equal("refreshed-token", result.ConnectionInfo.AccessToken);
        Assert.Equal(120, result.ConnectionInfo.TokenLifetimeSeconds);
    }

    [Fact]
    public void ReadsFailedWebJobsRefreshResultWithoutConnectionInfo()
    {
        var result = JsonSerializer.Deserialize<SignalRRefreshResult>("""{"statusCode":403,"connectionInfo":null}""");

        Assert.NotNull(result);
        Assert.Equal(403, result.StatusCode);
        Assert.Null(result.ConnectionInfo);
    }
}
