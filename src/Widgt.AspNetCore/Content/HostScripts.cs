// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Widgt.AspNetCore.Content;

/// <summary>Serves scripts that pages hosting widgets load, which ship inside this assembly.</summary>
internal static class HostScripts
{
    private static readonly Lazy<(byte[] Content, EntityTagHeaderValue ETag)> PubSubScript = new(() =>
        Load("Widgt.AspNetCore.pubsub-host.js")
    );

    private static readonly Lazy<(byte[] Content, EntityTagHeaderValue ETag)> RuntimeScript = new(() =>
        Load("Widgt.AspNetCore.widget-runtime.js")
    );

    /// <summary>The pub/sub broker, <c>pubsub-host.js</c>. A plain script, so any origin can load it with a script tag.</summary>
    public static IResult PubSub(HttpContext context) => Script(context, PubSubScript.Value);

    /// <summary>The W3C widget object, <c>widget-runtime.js</c>, which every widget start page loads.</summary>
    public static IResult WidgetRuntime(HttpContext context) => Script(context, RuntimeScript.Value);

    private static IResult Script(HttpContext context, (byte[] Content, EntityTagHeaderValue ETag) script)
    {
        var (content, etag) = script;
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = "no-cache";
        return TypedResults.Bytes(content, "text/javascript; charset=utf-8", entityTag: etag);
    }

    private static (byte[], EntityTagHeaderValue) Load(string name)
    {
        using var stream = typeof(HostScripts).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The embedded resource {name} is missing.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        return (bytes, new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]}\""));
    }
}
