// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Widgt.AspNetCore;
using Widgt.AspNetCore.Content;
using Widgt.AspNetCore.Hosting;
using Widgt.AspNetCore.Hubs;
using Widgt.AspNetCore.Security;
using Widgt.Core;
using Widgt.Core.Deployment;
using Widgt.Core.Features;
using Widgt.Core.Storage;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the Widgt services.</summary>
public static class WidgtServiceCollectionExtensions
{
    /// <summary>
    /// Adds Widgt, bound to the <c>Widgt</c> section of <paramref name="configuration"/>. Widgets are kept in memory
    /// unless a repository such as <c>AddWidgtSqlite</c> is also registered.
    /// </summary>
    public static IServiceCollection AddWidgt(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<WidgtOptions>()
            .Bind(configuration.GetSection(WidgtOptions.SectionName))
            .Validate(
                o => IsPathPrefix(o.WidgetPathPrefix) && IsPathPrefix(o.FeaturePathPrefix),
                "Widgt path prefixes must start with '/' and must not end with '/'."
            )
            .Validate(
                o => !string.Equals(o.WidgetPathPrefix, o.FeaturePathPrefix, StringComparison.OrdinalIgnoreCase),
                "Widgt:WidgetPathPrefix and Widgt:FeaturePathPrefix must differ."
            )
            .Validate(
                o =>
                    o.Limits.MaxPackageBytes > 0
                    && o.Limits.MaxUncompressedBytes > 0
                    && o.Limits.MaxEntries > 0
                    && o.Limits.MaxManifestBytes > 0,
                "Widgt:Limits values must be positive."
            )
            .Validate(o => o.MaxRetainedVersions >= 0, "Widgt:MaxRetainedVersions must not be negative.")
            .Validate(o => o.Sync.ReconcileSeconds >= 0, "Widgt:Sync:ReconcileSeconds must not be negative.")
            .ValidateOnStart();
        services.AddSingleton<IPostConfigureOptions<WidgtOptions>, ResolveWidgtPaths>();

        services.AddOptions<WidgtSecurityOptions>().Bind(configuration.GetSection(WidgtSecurityOptions.SectionName));

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IWidgetRepository, InMemoryWidgetRepository>();
        services.TryAddSingleton<WidgetStore>();
        services.TryAddSingleton<IWidgetRegistry, WidgetRegistry>();
        services.TryAddSingleton<IFeatureCatalog, FolderFeatureCatalog>();
        services.TryAddSingleton<IFeatureInjector, FeatureInjector>();
        services.TryAddSingleton<IWidgetArchive, NullWidgetArchive>();
        services.TryAddSingleton<IWidgetChangeBus, NullWidgetChangeBus>();
        services.TryAddSingleton<DeploymentGate>();
        services.TryAddSingleton<WidgetSynchronizer>();
        services.TryAddSingleton<IWidgetDeployer, WidgetDeployer>();
        services.TryAddSingleton<WidgetContentHandler>();
        services.TryAddSingleton<FeatureFileHandler>();
        services.AddHostedService<WidgtInitializer>();
        services.AddHostedService<WidgetSyncService>();
        services.AddMetrics();
        services.AddHostedService<WidgtMetrics>();

        services.AddSignalR();
        services.TryAddSingleton<WidgtHubInstance>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWidgetLifecycleListener, SignalRWidgetNotifier>());

        services.AddProblemDetails();
        services
            .AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
                ApiKeyAuthenticationHandler.SchemeName,
                null
            );
        services.AddAuthorization();
        services.AddSingleton<
            IConfigureOptions<Microsoft.AspNetCore.Authorization.AuthorizationOptions>,
            ConfigureManagementPolicy
        >();

        services.AddCors();
        services.AddSingleton<
            IConfigureOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>,
            ConfigureWidgtCors
        >();

        return services;
    }

    private static bool IsPathPrefix(string? prefix) =>
        !string.IsNullOrEmpty(prefix) && prefix.StartsWith('/') && (prefix.Length == 1 || !prefix.EndsWith('/'));

    /// <summary>Resolves relative directories against the content root rather than the working directory.</summary>
    private sealed class ResolveWidgtPaths(IHostEnvironment environment) : IPostConfigureOptions<WidgtOptions>
    {
        public void PostConfigure(string? name, WidgtOptions options)
        {
            options.DeployDirectory = Path.GetFullPath(options.DeployDirectory, environment.ContentRootPath);
            options.FeatureDirectory = Path.GetFullPath(options.FeatureDirectory, environment.ContentRootPath);
            if (!string.IsNullOrWhiteSpace(options.SeedDirectory))
            {
                options.SeedDirectory = Path.GetFullPath(options.SeedDirectory, environment.ContentRootPath);
            }
        }
    }

    private sealed class ConfigureManagementPolicy(IOptions<WidgtSecurityOptions> security)
        : IConfigureOptions<Microsoft.AspNetCore.Authorization.AuthorizationOptions>
    {
        public void Configure(Microsoft.AspNetCore.Authorization.AuthorizationOptions options) =>
            options.AddPolicy(WidgtSecurityOptions.ManagementPolicyName, policy =>
            {
                if (security.Value.AllowAnonymousManagement)
                {
                    policy.RequireAssertion(_ => true);
                }
                else
                {
                    policy.AddAuthenticationSchemes(ApiKeyAuthenticationHandler.SchemeName).RequireAuthenticatedUser();
                }
            });
    }

    private sealed class ConfigureWidgtCors(IOptions<WidgtSecurityOptions> security)
        : IConfigureOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>
    {
        public void Configure(Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions options) =>
            options.AddPolicy(WidgtSecurityOptions.CorsPolicyName, policy =>
            {
                var origins = security.Value.CorsOrigins.Where(o => !string.IsNullOrWhiteSpace(o)).ToArray();
                if (origins.Contains("*"))
                    policy.AllowAnyOrigin();
                else
                    policy.WithOrigins(origins);

                policy
                    .WithMethods("GET", "HEAD", "POST", "PUT", "DELETE")
                    .WithHeaders(
                        "Content-Type",
                        "Accept-Language",
                        Widgt.Contracts.WidgtProtocol.ApiKeyHeader,
                        "X-Requested-With",
                        "X-SignalR-User-Agent"
                    );
            });
    }
}
