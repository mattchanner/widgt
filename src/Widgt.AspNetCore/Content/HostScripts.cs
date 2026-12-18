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

    /// <summary>The pub/sub broker, <c>pubsub-host.js</c>. A plain script, so any origin can load it with a script tag.</summary>
    public static IResult PubSub(HttpContext context)
    {
        var (content, etag) = PubSubScript.Value;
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
