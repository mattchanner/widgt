// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Browser.Tests;

public class LiveServerTests(LiveServer server) : IClassFixture<LiveServer>
{
    [Fact]
    public async Task Serves_the_broker_script_on_a_real_port()
    {
        using var http = new HttpClient { BaseAddress = server.BaseAddress };
        var script = await http.GetStringAsync("/widgt/_host/pubsub.js");
        Assert.Contains("WidgtPubSub", script);
        Assert.NotEqual(0, server.BaseAddress.Port);
    }

    [Fact]
    public async Task Serves_host_pages_written_by_tests()
    {
        server.WriteHostPage("hello.html", "<p>hello</p>");
        using var http = new HttpClient { BaseAddress = server.BaseAddress };
        Assert.Equal("<p>hello</p>", await http.GetStringAsync("/test-host/hello.html"));
    }
}
