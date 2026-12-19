// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

// Runs Widgt the way production would, on one machine: two server replicas sharing blob storage (Azurite), Redis and
// PostgreSQL in containers, plus the dashboard sample. For trying things out locally only: it turns on anonymous
// management, so never use it as a deployment template. See README.md.
var builder = DistributedApplication.CreateBuilder(args);

// Tests run without data volumes, so every run starts from empty containers.
var persistent = !string.Equals(builder.Configuration["Widgt:Ephemeral"], "true", StringComparison.OrdinalIgnoreCase);

var storage = builder
    .AddAzureStorage("storage")
    .RunAsEmulator(azurite =>
    {
        // The Azure SDK Widgt uses can be newer than the emulator; the calls Widgt makes are long-standing ones.
        // (WithApiVersionCheck(false) leaves the check on in Aspire 17.0.2, so the flag is passed directly.)
        azurite.WithImageTag("3.38.0").WithArgs("--skipApiVersionCheck");
        if (persistent)
            azurite.WithDataVolume("widgt-azurite");
    });
var blobs = storage.AddBlobs("widgt-blobs");

var redis = builder.AddRedis("redis");
var postgres = builder.AddPostgres("postgres");
if (persistent)
{
    redis.WithDataVolume("widgt-redis");
    postgres.WithDataVolume("widgt-postgres");
}
var database = postgres.AddDatabase("widgt-db", databaseName: "widgt");

// Two servers, each with its own disk as on separate machines, behind a load balancer that spreads requests across
// them. Without sticky sessions, as a plain load balancer would be.
var dataRoot = persistent
    ? Path.Combine(builder.AppHostDirectory, ".data")
    : Path.Combine(Path.GetTempPath(), "widgt-apphost-" + Guid.NewGuid().ToString("n"));
var servers = new[] { "widgt-a", "widgt-b" }
    .Select(name =>
        builder
            .AddDotnetProject(name, "../../src/Widgt.Server/Widgt.Server.csproj")
            // Both servers are the same project, so both would take port 9000 from its launch profile; under `dotnet run`
            // Aspire's container tunnel then can't route to them ("Container tunnel service widgt-a-1 should have valid
            // address at this point") and the load balancer never starts. Let Aspire pick their ports instead.
            .WithEndpoint("http", endpoint => endpoint.Port = null)
            .WithEnvironment("ConnectionStrings__WidgtPostgreSql", database)
            .WithEnvironment("Widgt__AzureBlobs__ConnectionString", blobs)
            .WithEnvironment("Widgt__Redis__Configuration", redis)
            .WithEnvironment("Widgt__DeployDirectory", Path.Combine(dataRoot, name, "widgets"))
            .WithEnvironment("Widgt__Scripting__Smolt", "true")
            .WithEnvironment("Widgt__Security__AllowAnonymousManagement", "true")
            .WithEnvironment("Widgt__SeedDirectory", "")
            .WithHttpHealthCheck("/health")
            .WaitFor(database)
            .WaitFor(redis)
            .WaitFor(blobs)
    )
    .ToArray();

var widgt = builder
    .AddYarp("widgt")
    .WithConfiguration(yarp =>
        yarp.AddRoute(
            "/{**catch-all}",
            yarp.AddCluster("servers", [.. servers.Select(s => (object)s.GetEndpoint("http"))])
        )
    );
foreach (var server in servers)
    widgt.WithReference(server).WaitFor(server);

var dashboard = builder
    .AddDotnetProject("dashboard", "../Widgt.Dashboard/Widgt.Dashboard.csproj")
    .WithEnvironment("WidgtServer", widgt.GetEndpoint("http"))
    .WaitFor(widgt);

foreach (var server in servers)
    server.WithEnvironment("Widgt__Security__CorsOrigins__0", dashboard.GetEndpoint("http"));

// Deploys the sample widgets once the servers are up, through the load balancer as anyone would, and leaves alone any
// already deployed at the same version, so a restart doesn't redeploy them.
builder
    .AddDotnetProject("seed", "../../src/Widgt.Cli/Widgt.Cli.csproj")
    .WithArgs(context =>
    {
        context.Args.Add("deploy");
        context.Args.Add("--skip-existing");
        context.Args.Add("--server");
        context.Args.Add(widgt.GetEndpoint("http"));
        context.Args.Add(Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "widgets", "*.wgt")));
    })
    .WaitFor(widgt);

builder.Build().Run();

/// <summary>The AppHost's entry point, public so tests can start it.</summary>
public partial class Program;
