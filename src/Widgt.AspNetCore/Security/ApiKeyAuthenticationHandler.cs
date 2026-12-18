// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Widgt.Contracts;

namespace Widgt.AspNetCore.Security;

/// <summary>Authenticates management requests that carry one of the configured keys in the <c>X-Api-Key</c> header.</summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    IOptionsMonitor<WidgtSecurityOptions> security,
    ILoggerFactory logger,
    UrlEncoder encoder
) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The authentication scheme name.</summary>
    public const string SchemeName = "WidgtApiKey";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (
            !Request.Headers.TryGetValue(WidgtProtocol.ApiKeyHeader, out var supplied)
            || supplied.Count != 1
            || string.IsNullOrEmpty(supplied[0])
        )
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var suppliedBytes = Encoding.UTF8.GetBytes(supplied[0]!);
        var match = security
            .CurrentValue.ApiKeys.Where(k => !string.IsNullOrEmpty(k))
            .Any(k => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(k), suppliedBytes));

        if (!match)
            return Task.FromResult(AuthenticateResult.Fail("Invalid API key."));

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "api-key")], SchemeName);
        return Task.FromResult(
            AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName))
        );
    }
}
