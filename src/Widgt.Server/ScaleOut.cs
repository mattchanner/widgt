// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Redis;
using Widgt.Storage.AzureBlobs;

namespace Widgt.Server;

/// <summary>
/// Switches on each scale-out extension whose setting is present. Several instances need all three: a shared
/// database, a shared archive of widget revisions, and a change bus.
/// </summary>
internal static class ScaleOut
{
    internal const string PostgreSql = "ConnectionStrings:WidgtPostgreSql";
    internal const string AzureBlobs = "Widgt:AzureBlobs:ConnectionString";
    internal const string Redis = "Widgt:Redis:Configuration";

    /// <summary>
    /// Registers the database (PostgreSQL when configured, else SQLite) and whichever of blob storage and Redis are
    /// configured. Returns a warning when only some of the three are, else null.
    /// </summary>
    public static string? AddWidgtStorage(this IServiceCollection services, IConfiguration configuration)
    {
        var postgres = configuration[PostgreSql];
        if (!string.IsNullOrWhiteSpace(postgres))
            services.AddWidgtPostgreSql(postgres);
        else
            services.AddWidgtSqlite(configuration.GetConnectionString("Widgt") ?? "Data Source=data/widgt.db");

        var blobs = !string.IsNullOrWhiteSpace(configuration[AzureBlobs]);
        if (blobs)
            services.AddWidgtAzureBlobs(configuration);

        var redis = !string.IsNullOrWhiteSpace(configuration[Redis]);
        if (redis)
            services.AddWidgtRedis(configuration);

        var present = new[] { (PostgreSql, !string.IsNullOrWhiteSpace(postgres)), (AzureBlobs, blobs), (Redis, redis) };
        var missing = present.Where(p => !p.Item2).Select(p => p.Item1).ToArray();
        return missing.Length is 0 or 3
            ? null
            : "Running more than one instance needs a shared database, blob storage and Redis; "
                + $"{string.Join(" and ", missing)} {(missing.Length == 1 ? "is" : "are")} not set, "
                + "so instances will not see each other's widgets. One instance works as before.";
    }
}
