// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Widgt.Core.Storage;
using Widgt.Data;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the Entity Framework Core persistence for Widgt.</summary>
public static class WidgtDataServiceCollectionExtensions
{
    /// <summary>Stores widgets in a SQLite database.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">A SQLite connection string, for example <c>Data Source=data/widgt.db</c>.</param>
    public static IServiceCollection AddWidgtSqlite(this IServiceCollection services, string connectionString) =>
        services.AddWidgtDbContext(options => options.UseSqlite(connectionString));

    /// <summary>Stores widgets using any Entity Framework Core provider.</summary>
    public static IServiceCollection AddWidgtDbContext(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);

        services.AddDbContextFactory<WidgtDbContext>(options =>
        {
            configure(options);
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        });

        services.RemoveAll<IWidgetRepository>();
        services.AddSingleton<IWidgetRepository, EfWidgetRepository>();
        return services;
    }

    /// <summary>Applies any pending migrations, creating the database when it does not exist.</summary>
    public static async Task MigrateWidgtDatabaseAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default
    )
    {
        var factory = services.GetRequiredService<IDbContextFactory<WidgtDbContext>>();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);

        if (
            db.Database.IsSqlite()
            && db.Database.GetDbConnection().DataSource is { Length: > 0 } file
            && Path.GetDirectoryName(Path.GetFullPath(file)) is { } directory
        )
        {
            Directory.CreateDirectory(directory);
        }

        await db.Database.MigrateAsync(cancellationToken);
    }
}
