// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Widgt.Core.Storage;
using Widgt.Tests;

namespace Widgt.Extensions.Tests;

/// <summary>One PostgreSQL container; each test gets its own database in it.</summary>
public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private PostgreSqlContainer? container;

    public string ConnectionString => container!.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        if (!Docker.Available)
            return;
        container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null)
            await container.DisposeAsync();
    }
}

/// <summary>Builds a repository the way a host does: register, then migrate.</summary>
internal static class Repositories
{
    public static async Task<IWidgetRepository> MigratedAsync(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        register(services);
        var provider = services.BuildServiceProvider();
        await provider.MigrateWidgtDatabaseAsync();
        return provider.GetRequiredService<IWidgetRepository>();
    }
}

public sealed class PostgreSqlRepositoryTests(PostgreSqlFixture postgres)
    : WidgetRepositoryContract,
        IClassFixture<PostgreSqlFixture>
{
    protected override Task<IWidgetRepository> CreateAsync()
    {
        Docker.Require();
        var database = "w" + Guid.NewGuid().ToString("n");
        var connectionString = new Npgsql.NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = database,
        }.ConnectionString;
        return Repositories.MigratedAsync(services => services.AddWidgtPostgreSql(connectionString));
    }
}

public sealed class PostgreSqlMigrationTests(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task Instances_starting_together_both_migrate_an_empty_database()
    {
        Docker.Require();
        for (var round = 0; round < 5; round++)
        {
            var database = "m" + Guid.NewGuid().ToString("n");
            var connectionString = new Npgsql.NpgsqlConnectionStringBuilder(postgres.ConnectionString)
            {
                Database = database,
            }.ConnectionString;
            // As in Aspire: the database exists, empty, before the instances start.
            await using (var admin = new Npgsql.NpgsqlConnection(postgres.ConnectionString))
            {
                await admin.OpenAsync();
                await using var create = new Npgsql.NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin);
                await create.ExecuteNonQueryAsync();
            }
            var instances = Enumerable
                .Range(0, 3)
                .Select(_ =>
                {
                    var services = new ServiceCollection();
                    services.AddWidgtPostgreSql(connectionString);
                    return services.BuildServiceProvider();
                })
                .ToArray();

            using var start = new ManualResetEventSlim();
            var migrations = instances
                .Select(i =>
                    Task.Run(() =>
                    {
                        start.Wait();
                        return i.MigrateWidgtDatabaseAsync();
                    })
                )
                .ToArray();
            start.Set();
            await Task.WhenAll(migrations);

            Assert.Empty(await instances[0].GetRequiredService<IWidgetRepository>().GetAllAsync());
        }
    }
}

public sealed class SqliteRepositoryTests : WidgetRepositoryContract, IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("widgt-sqlite-").FullName;

    protected override Task<IWidgetRepository> CreateAsync() =>
        Repositories.MigratedAsync(services =>
            services.AddWidgtSqlite($"Data Source={Path.Combine(directory, "widgt.db")};Pooling=False")
        );

    public void Dispose()
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // A connection may still hold the file on Windows; the temp folder is cleaned eventually.
        }
    }
}
