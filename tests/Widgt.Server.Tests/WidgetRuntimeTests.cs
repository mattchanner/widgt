// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using Widgt.Contracts;

namespace Widgt.Server.Tests;

public class WidgetRuntimeTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    [Fact]
    public async Task Serves_the_widget_runtime()
    {
        using var client = fixture.Factory.CreateClient();
        using var response = await client.GetAsync("/widgt/" + WidgtProtocol.WidgetRuntimeScript);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
        Assert.Contains("\"widgt-widget\"", await response.Content.ReadAsStringAsync());
        Assert.NotNull(response.Headers.ETag);
    }
}
