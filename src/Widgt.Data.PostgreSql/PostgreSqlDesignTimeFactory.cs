// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Widgt.Data.PostgreSql;

/// <summary>Lets the <c>dotnet ef</c> tools create PostgreSQL migrations without a database or a host.</summary>
public sealed class PostgreSqlDesignTimeFactory : IDesignTimeDbContextFactory<WidgtDbContext>
{
    /// <inheritdoc />
    public WidgtDbContext CreateDbContext(string[] args) =>
        new(
            new DbContextOptionsBuilder<WidgtDbContext>()
                .UseNpgsql("Host=localhost;Database=widgt_design", npgsql =>
                    npgsql.MigrationsAssembly(PostgreSqlServiceCollectionExtensions.MigrationsAssembly)
                )
                .Options
        );
}
