// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Widgt.Core.Deployment;
using Widgt.Core.Features;
using Widgt.Core.Packaging;
using Widgt.Core.Storage;
using Widgt.Core.Tests.Deployment;
using Widgt.Tests;

namespace Widgt.Core.Tests;

[CollectionDefinition("telemetry", DisableParallelization = true)]
public sealed class TelemetryCollection;

[Collection("telemetry")]
public sealed class TelemetryTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();
    private readonly TelemetryRecorder recorder = new();
    private readonly WidgetDeployer deployer;

    public TelemetryTests()
    {
        var settings = new WidgtOptions
        {
            DeployDirectory = Path.Combine(root, "deploy"),
            FeatureDirectory = Path.Combine(root, "features"),
            Limits = { MaxPackageBytes = 64 * 1024 },
        };
        Directory.CreateDirectory(settings.FeatureDirectory);
        var options = Options.Create(settings);
        var store = new WidgetStore(options);
        var repository = new InMemoryWidgetRepository();
        var registry = new WidgetRegistry(repository, store, NullLogger<WidgetRegistry>.Instance);
        var catalog = new FolderFeatureCatalog(options, NullLogger<FolderFeatureCatalog>.Instance);
        deployer = new WidgetDeployer(
            store,
            registry,
            repository,
            new FeatureInjector(catalog, options, NullLogger<FeatureInjector>.Instance),
            [],
            options,
            NullLogger<WidgetDeployer>.Instance,
            new SteppingClock()
        );
    }

    public void Dispose()
    {
        recorder.Dispose();
        TestPackages.DeleteDirectory(root);
    }

    [Fact]
    public async Task A_deploy_records_a_success_and_an_activity()
    {
        await deployer.DeployAsync(TestPackages.Simple("http://e/telemetry"));

        var deployment = Assert.Single(recorder.Of("widgt.deployments"));
        Assert.Equal(1, deployment.Value);
        Assert.Equal("deploy", deployment["widgt.operation"]);
        Assert.Equal("success", deployment["widgt.outcome"]);
        Assert.Equal("deploy", Assert.Single(recorder.Of("widgt.deployment.duration"))["widgt.operation"]);

        var activity = Assert.Single(recorder.Activities, a => a.OperationName == "widgt.deploy");
        Assert.Equal("e-telemetry", activity.GetTagItem("widgt.slug"));
        Assert.Equal("http://e/telemetry", activity.GetTagItem("widgt.widget_id"));
        Assert.Equal(ActivityStatusCode.Unset, activity.Status);
    }

    [Fact]
    public async Task A_rejected_package_records_invalid()
    {
        await Assert.ThrowsAsync<WidgetPackageException>(() =>
            deployer.DeployAsync(new MemoryStream("not a zip"u8.ToArray()))
        );

        Assert.Equal("invalid", Assert.Single(recorder.Of("widgt.deployments"))["widgt.outcome"]);
        var activity = Assert.Single(recorder.Activities, a => a.OperationName == "widgt.deploy");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    [Fact]
    public async Task A_package_over_the_limit_records_too_large()
    {
        var big = TestPackages.CreateBinary([
            new("config.xml", System.Text.Encoding.UTF8.GetBytes(TestPackages.Manifest("http://e/big"))),
            new("index.html", System.Security.Cryptography.RandomNumberGenerator.GetBytes(200 * 1024)),
        ]);
        await Assert.ThrowsAsync<PackageTooLargeException>(() => deployer.DeployAsync(big));

        Assert.Equal("too_large", Assert.Single(recorder.Of("widgt.deployments"))["widgt.outcome"]);
    }

    [Fact]
    public async Task A_conflict_records_conflict()
    {
        await deployer.DeployAsync(TestPackages.Simple("http://e/same"));
        await Assert.ThrowsAsync<WidgetConflictException>(() =>
            deployer.DeployAsync(TestPackages.Simple("https://e/same"))
        );

        Assert.Equal(
            ["success", "conflict"],
            recorder.Of("widgt.deployments").Select(m => (string?)m["widgt.outcome"])
        );
    }

    [Fact]
    public async Task Rollback_and_undeploy_are_recorded()
    {
        await deployer.DeployAsync(TestPackages.Simple("http://e/ops", version: "1"));
        await deployer.DeployAsync(TestPackages.Simple("http://e/ops", version: "2"));
        await deployer.RollbackAsync("e-ops");
        await deployer.UndeployAsync("e-ops");
        await deployer.UndeployAsync("e-ops");

        Assert.Equal(
            ["deploy:success", "deploy:success", "rollback:success", "undeploy:success", "undeploy:not_found"],
            recorder.Of("widgt.deployments").Select(m => $"{m["widgt.operation"]}:{m["widgt.outcome"]}")
        );
        Assert.Contains(recorder.Activities, a =>
            a.OperationName == "widgt.rollback" && (string?)a.GetTagItem("widgt.slug") == "e-ops"
        );
        Assert.Contains(recorder.Activities, a => a.OperationName == "widgt.undeploy");
    }
}
