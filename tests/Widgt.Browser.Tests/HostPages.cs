// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using Widgt.Tests;

namespace Widgt.Browser.Tests;

/// <summary>Host pages for browser tests, written with <see cref="LiveServer.WriteHostPage"/>.</summary>
internal static class HostPages
{
    /// <summary>A page that creates the pub/sub broker, then frames two widgets side by side.</summary>
    public static string TwoFrames(string slugA, string slugB) => $$"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>Two widgets</title></head>
        <body>
          <script src="/widgt/_host/pubsub.js"></script>
          <script>WidgtPubSub.createBroker();</script>
          {{Frame(slugA)}}
          {{Frame(slugB)}}
        </body>
        </html>
        """;

    private static string Frame(string slug)
    {
        var encoded = WebUtility.HtmlEncode(slug);
        return $"""<iframe data-widgt="{encoded}" src="/widgt/{encoded}/index.html" width="400" height="420" sandbox="allow-scripts allow-same-origin allow-forms"></iframe>""";
    }
}

/// <summary>The sample widget packages in samples/widgets.</summary>
internal static class Samples
{
    public static string Path(string name) => Repository.Sample(name);
}
