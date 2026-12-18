// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.AspNetCore.Security;
using Widgt.Core.Model;

namespace Widgt.Server.Tests;

public class AccessPolicyTests
{
    private static AccessRequest Access(string origin, bool subdomains = false) =>
        new() { Origin = origin, Subdomains = subdomains };

    [Fact]
    public void No_requests_allows_only_self()
    {
        Assert.Equal(
            "default-src 'self'; script-src 'self' 'unsafe-inline' 'unsafe-eval'; style-src 'self' 'unsafe-inline'; "
                + "img-src 'self' data: blob:; font-src 'self' data:; media-src 'self' data: blob:; connect-src 'self'; "
                + "frame-src 'self'; worker-src 'self' blob:; object-src 'none'; base-uri 'self'; form-action 'self'",
            AccessPolicy.Build([])
        );
    }

    [Fact]
    public void Adds_declared_origins()
    {
        var policy = AccessPolicy.Build([Access("https://api.example.com")])!;
        Assert.Contains("connect-src 'self' https://api.example.com;", policy);
        Assert.Contains("img-src 'self' data: blob: https://api.example.com;", policy);
        Assert.Contains("script-src 'self' 'unsafe-inline' 'unsafe-eval' https://api.example.com;", policy);
        Assert.Contains("form-action 'self' https://api.example.com", policy);
        Assert.Contains("worker-src 'self' blob:;", policy);
        Assert.Contains("object-src 'none';", policy);
    }

    [Fact]
    public void Subdomains_add_a_wildcard()
    {
        var policy = AccessPolicy.Build([Access("https://example.com", subdomains: true)])!;
        Assert.Contains("connect-src 'self' https://example.com https://*.example.com;", policy);
    }

    [Fact]
    public void Subdomains_are_ignored_for_ip_addresses()
    {
        var policy = AccessPolicy.Build([Access("http://10.0.0.5:8080", subdomains: true)])!;
        Assert.Contains("connect-src 'self' http://10.0.0.5:8080;", policy);
    }

    [Fact]
    public void Wildcard_access_means_no_policy()
    {
        Assert.Null(AccessPolicy.Build([Access("https://ok.com"), Access("*")]));
    }

    [Fact]
    public void Drops_unusable_origins()
    {
        var policy = AccessPolicy.Build([
            Access("https://ok.com"),
            Access("not an origin"),
            Access("https://a.com; script-src *"),
        ])!;
        Assert.Contains("connect-src 'self' https://ok.com;", policy);
        Assert.DoesNotContain("not", policy);
        Assert.DoesNotContain("a.com", policy);
    }

    [Fact]
    public void Lists_each_origin_once()
    {
        var policy = AccessPolicy.Build([Access("https://ok.com"), Access("https://OK.com/x")])!;
        Assert.Contains("connect-src 'self' https://ok.com;", policy);
    }
}
