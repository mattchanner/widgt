// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.DependencyInjection.Extensions;
using Widgt.AspNetCore.Scripting;
using Widgt.Scripting.Smolt;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers Smolt server side features.</summary>
public static class SmoltServiceCollectionExtensions
{
    /// <summary>
    /// Lets features run sandboxed <c>.smolt</c> middleware scripts. Bind <see cref="SmoltFeatureOptions"/> (or pass
    /// <paramref name="configure"/>) to change the per request limits.
    /// </summary>
    public static IServiceCollection AddWidgtSmolt(
        this IServiceCollection services,
        Action<SmoltFeatureOptions>? configure = null
    )
    {
        var options = services
            .AddOptions<SmoltFeatureOptions>()
            .BindConfiguration(SmoltFeatureOptions.SectionName)
            .Validate(
                o =>
                    o.Timeout > TimeSpan.Zero
                    && o.MaxSteps > 0
                    && o.MaxMemoryBytes > 0
                    && o.MaxRequestBodyBytes >= 0
                    && o.MaxResponseChars >= 0,
                "Smolt limits must be positive."
            )
            .ValidateOnStart();
        if (configure is not null)
            options.Configure(configure);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IServerFeatureHandler, SmoltFeatureHandler>());
        return services;
    }
}
