// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Widgt.AspNetCore.Security;
using Widgt.Contracts;
using Widgt.Core.Model;
using Widgt.Tests;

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
    public void International_names_are_sent_as_ascii()
    {
        var policy = AccessPolicy.Build([Access("https://b\u00fccher.de", subdomains: true)])!;
        Assert.Contains("connect-src 'self' https://xn--bcher-kva.de https://*.xn--bcher-kva.de;", policy);
        Assert.All(policy, c => Assert.InRange(c, ' ', '~'));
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

public sealed class AccessPolicyServerTests : IDisposable
{
    private const string Access = """<access origin="https://api.example.com"/>""";
    private readonly WidgtServerFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task Access_requests_are_not_enforced_by_default()
    {
        var policies = await PoliciesFor(factory, "http://e/access-off");
        Assert.DoesNotContain(policies, p => p.Contains("connect-src", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Enforces_access_requests_when_enabled()
    {
        using var server = Enforcing(withOperatorPolicy: false);
        var policies = await PoliciesFor(server, "http://e/access-on");
        Assert.Contains(policies, p =>
            p.Contains("connect-src 'self' https://api.example.com;", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Keeps_the_operator_policy_alongside()
    {
        using var server = Enforcing(withOperatorPolicy: true);
        var policies = await PoliciesFor(server, "http://e/access-both");
        Assert.Equal(2, policies.Count);
        Assert.Contains(WidgtServerFactory.ContentSecurityPolicy, policies);
        Assert.Contains(policies, p => p.StartsWith("default-src 'self';", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Wildcard_access_sends_no_access_policy()
    {
        using var server = Enforcing(withOperatorPolicy: false);
        var policies = await PoliciesFor(server, "http://e/access-all", """<access origin="*"/>""");
        Assert.Empty(policies);
    }

    private WebApplicationFactory<Program> Enforcing(bool withOperatorPolicy) =>
        factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Widgt:Security:EnforceAccessRequests", "true");
            if (!withOperatorPolicy)
                b.UseSetting("Widgt:Security:WidgetContentSecurityPolicy", "");
        });

    private static async Task<List<string>> PoliciesFor(
        WebApplicationFactory<Program> server,
        string id,
        string access = Access
    )
    {
        using var admin = server.CreateClient();
        admin.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, WidgtServerFactory.ApiKey);
        using var deploy = await admin.PostAsync(
            "/api/widgt",
            WidgtServerFactory.Upload(TestPackages.Simple(id, access))
        );
        Expect.Equal(HttpStatusCode.Created, deploy.StatusCode, await deploy.Content.ReadAsStringAsync());

        using var client = server.CreateClient();
        using var response = await client.GetAsync($"/widgt/{id.Replace("http://", "").Replace('/', '-')}/index.html");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.TryGetValues("Content-Security-Policy", out var values) ? [.. values] : [];
    }
}
