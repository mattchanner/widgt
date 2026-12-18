// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Packaging;

namespace Widgt.Core.Tests.Packaging;

public class OriginNormalizerTests
{
    [Theory]
    [InlineData("https://example.com/path?q", "https://example.com")]
    [InlineData("HTTPS://Example.COM:443", "https://example.com")]
    [InlineData("http://localhost:9000", "http://localhost:9000")]
    [InlineData("wss://live.example.com", "wss://live.example.com")]
    [InlineData("https://user:secret@example.com", "https://example.com")]
    [InlineData("https://b\u00fccher.de", "https://xn--bcher-kva.de")]
    public void Normalizes_origins(string value, string expected)
    {
        Assert.True(OriginNormalizer.TryNormalize(value, out var origin));
        Assert.Equal(expected, origin);
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://a.com; script-src *")]
    [InlineData("https://a.com b.com")]
    [InlineData("ftp://x")]
    [InlineData("https://*.example.com")]
    [InlineData("")]
    [InlineData("https://a.com\u200b")]
    public void Rejects_values_that_are_not_origins(string value)
    {
        Assert.False(OriginNormalizer.TryNormalize(value, out _));
    }
}
