// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Widgt.AspNetCore.Content;

/// <summary>Serves scripts that pages hosting widgets load, which ship inside this assembly.</summary>
internal static class HostScripts
{
    private static readonly ConcurrentDictionary<string, Lazy<(byte[] Content, EntityTagHeaderValue ETag)>> Cache = new(
        StringComparer.Ordinal
    );

    /// <summary>The pub/sub broker, <c>pubsub-host.js</c>. A plain script, so any origin can load it with a script tag.</summary>
    public static IResult PubSub(HttpContext context) => Script(context, "pubsub-host.js");

    /// <summary>The W3C widget object, <c>widget-runtime.js</c>, which every widget start page loads.</summary>
    public static IResult WidgetRuntime(HttpContext context) => Script(context, "widget-runtime.js");

    /// <summary>The <c>&lt;widgt-widget&gt;</c> custom element, <c>widgt-widget.js</c>.</summary>
    /// <remarks>The pub/sub broker comes first in the same file, so the component can create one before any frame loads.</remarks>
    public static IResult HostComponent(HttpContext context) =>
        Script(
            context,
            Cache
                .GetOrAdd("widgt-widget.js", _ =>
                    new(() => Load("Widgt.AspNetCore.pubsub-host.js", "Widgt.AspNetCore.widgt-widget.js"))
                )
                .Value
        );

    /// <summary>The SignalR browser client, which the host component loads when the page has none.</summary>
    public static IResult SignalR(HttpContext context) => Script(context, "signalr.min.js");

    /// <summary>Serves one of this assembly's embedded scripts, cached in memory with an ETag.</summary>
    public static IResult Script(HttpContext context, string resourceName) =>
        Script(context, Cache.GetOrAdd(resourceName, name => new(() => Load("Widgt.AspNetCore." + name))).Value);

    private static IResult Script(HttpContext context, (byte[] Content, EntityTagHeaderValue ETag) script)
    {
        var (content, etag) = script;
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = "no-cache";
        return TypedResults.Bytes(content, "text/javascript; charset=utf-8", entityTag: etag);
    }

    private static (byte[], EntityTagHeaderValue) Load(params string[] names)
    {
        using var copy = new MemoryStream();
        foreach (var name in names)
        {
            using var stream = typeof(HostScripts).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The embedded resource {name} is missing.");
            stream.CopyTo(copy);
            copy.WriteByte((byte)'\n');
        }
        var bytes = copy.ToArray();
        return (bytes, new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]}\""));
    }
}
