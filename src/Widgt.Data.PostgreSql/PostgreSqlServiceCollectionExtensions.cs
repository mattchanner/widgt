// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.EntityFrameworkCore;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers PostgreSQL as Widgt's database.</summary>
public static class PostgreSqlServiceCollectionExtensions
{
    /// <summary>The assembly that holds the PostgreSQL migrations.</summary>
    internal const string MigrationsAssembly = "Widgt.Data.PostgreSql";

    /// <summary>Stores widgets in PostgreSQL, so several server instances can share them.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">An Npgsql connection string, for example <c>Host=localhost;Database=widgt;Username=widgt;Password=…</c>.</param>
    public static IServiceCollection AddWidgtPostgreSql(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return services.AddWidgtDbContext(options =>
            options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(MigrationsAssembly))
        );
    }
}
