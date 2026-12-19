// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Widgt.Core.Deployment;
using Widgt.Core.Features;
using Widgt.Core.Storage;
using Widgt.Tests;

namespace Widgt.Core.Tests.Deployment;

/// <summary>Two server instances in one process: separate disks, one database, archive and change bus.</summary>
public sealed class WidgetSynchronizerTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();
    private readonly InMemoryWidgetRepository database = new();
    private readonly InMemoryWidgetArchive archive = new();
    private readonly InMemoryChangeHub hub = new();
    private readonly SteppingClock clock = new();
    private readonly Instance a;
    private readonly Instance b;

    public WidgetSynchronizerTests()
    {
        a = new Instance(this, "a");
        b = new Instance(this, "b");
    }

    public void Dispose()
    {
        a.Dispose();
        b.Dispose();
        TestPackages.DeleteDirectory(root);
    }

    private sealed class Instance : IDisposable
    {
        private readonly IDisposable subscription;

        public Instance(WidgetSynchronizerTests test, string name, IWidgetArchive? archive = null)
        {
            var settings = new WidgtOptions
            {
                DeployDirectory = Path.Combine(test.root, name, "deploy"),
                FeatureDirectory = Path.Combine(test.root, name, "features"),
                MaxRetainedVersions = 3,
            };
            Directory.CreateDirectory(settings.FeatureDirectory);
            var options = Options.Create(settings);
            Store = new WidgetStore(options);
            Registry = new WidgetRegistry(test.database, Store, NullLogger<WidgetRegistry>.Instance);
            var catalog = new FolderFeatureCatalog(options, NullLogger<FolderFeatureCatalog>.Instance);
            var injector = new FeatureInjector(catalog, options, NullLogger<FeatureInjector>.Instance);
            var gate = new DeploymentGate();
            var bus = test.hub.Join();
            archive ??= test.archive;
            Deployer = new WidgetDeployer(
                Store,
                Registry,
                test.database,
                injector,
                [],
                options,
                NullLogger<WidgetDeployer>.Instance,
                test.clock,
                archive,
                bus,
                gate
            );
            Synchronizer = new WidgetSynchronizer(
                Store,
                Registry,
                test.database,
                archive,
                options,
                NullLogger<WidgetSynchronizer>.Instance,
                gate,
                [Heard]
            );
            subscription = bus.Subscribe((slug, ct) => Synchronizer.SyncAsync(slug, ct));
        }

        public RecordingListener Heard { get; } = new();

        public WidgetStore Store { get; }
        public WidgetRegistry Registry { get; }
        public WidgetDeployer Deployer { get; }
        public WidgetSynchronizer Synchronizer { get; }

        public string? Served(string slug, string file = "index.html")
        {
            if (!Registry.TryGet(slug, out var model))
                return null;
            var path = Path.Combine(model.RootDirectory, file);
            return File.Exists(path) ? TestPackages.WithoutRuntime(File.ReadAllText(path)) : null;
        }

        public void Dispose() => subscription.Dispose();
    }

    /// <summary>Records what this instance's listeners were told, and what it served at that moment.</summary>
    private sealed class RecordingListener : IWidgetLifecycleListener
    {
        public Instance? Owner { get; set; }

        public List<string> Events { get; } = [];

        public Task OnDeployedAsync(Model.WidgetModel widget, CancellationToken cancellationToken)
        {
            Events.Add($"deployed {widget.Slug}: {Owner?.Served(widget.Slug)}");
            return Task.CompletedTask;
        }

        public Task OnUndeployedAsync(Model.WidgetModel widget, CancellationToken cancellationToken)
        {
            Events.Add($"removed {widget.Slug}: {Owner?.Served(widget.Slug)}");
            return Task.CompletedTask;
        }
    }

    private sealed class FailingRepository : IWidgetRepository
    {
        public Task<IReadOnlyList<Model.Widget>> GetAllAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The database is down.");

        public Task<Model.Widget?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The database is down.");

        public Task UpsertAsync(Model.Widget widget, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The database is down.");

        public Task<bool> DeleteAsync(string slug, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The database is down.");
    }

    [Fact]
    public async Task Sync_tells_this_instances_listeners_once_the_new_files_are_served()
    {
        b.Heard.Owner = b;
        await DeployAsync(a, "1.0", "one");
        await a.Deployer.UndeployAsync("e-w");

        Assert.Equal(["deployed e-w: one", "removed e-w: "], b.Heard.Events);
    }

    [Fact]
    public async Task A_database_failure_during_sync_all_is_logged_not_thrown()
    {
        var options = Options.Create(
            new WidgtOptions { DeployDirectory = Path.Combine(root, "c"), FeatureDirectory = root }
        );
        var store = new WidgetStore(options);
        var failing = new FailingRepository();
        var synchronizer = new WidgetSynchronizer(
            store,
            new WidgetRegistry(failing, store, NullLogger<WidgetRegistry>.Instance),
            failing,
            archive,
            options,
            NullLogger<WidgetSynchronizer>.Instance
        );

        await synchronizer.SyncAllAsync(default);
    }

    [Fact]
    public async Task Sync_all_keeps_widgets_this_instance_had_before_scaling_out()
    {
        // Deployed before scale-out: live files, but no revision marker, and a new, empty shared database.
        var live = b.Store.LiveDirectory("e-old");
        Directory.CreateDirectory(live);
        File.WriteAllText(Path.Combine(live, "index.html"), "old");

        await b.Synchronizer.SyncAllAsync(default);

        Assert.True(File.Exists(Path.Combine(live, "index.html")));
    }

    [Theory]
    [InlineData("../e-other/{0}")]
    [InlineData("{0}/../../e-other/{0}")]
    [InlineData("not-a-revision")]
    public async Task Rollback_refuses_an_id_that_is_not_a_revision(string pattern)
    {
        await DeployAsync(a, "1.0", "one");
        using (var other = TestPackages.Simple("http://e/other", body: "other"))
            await a.Deployer.DeployAsync(other);
        var otherRevision = a.Store.ReadLocalRevision("e-other")!;
        // Whatever a store makes of such a name, the archive could answer with another widget's files.
        var id = string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, otherRevision);
        await archive.PutAsync("e-w", id, new MemoryStream(await ReadAllAsync("e-other", otherRevision)), default);

        var restored = await a.Deployer.RollbackAsync("e-w", id);

        Assert.Null(restored);
        Assert.Equal("one", a.Served("e-w"));
    }

    private async Task<byte[]> ReadAllAsync(string slug, string revision)
    {
        await using var zip = (await archive.OpenAsync(slug, revision, default))!;
        using var copy = new MemoryStream();
        await zip.CopyToAsync(copy);
        return copy.ToArray();
    }

    private static async Task<DeploymentResult> DeployAsync(Instance on, string version, string body)
    {
        using var package = TestPackages.Simple("http://e/w", version: version, body: body);
        return await on.Deployer.DeployAsync(package);
    }

    [Fact]
    public async Task A_deploy_on_one_instance_is_served_by_the_other()
    {
        await DeployAsync(a, "1.0", "one");

        Assert.Equal("one", b.Served("e-w"));
        Assert.Equal(a.Store.ReadLocalRevision("e-w"), b.Store.ReadLocalRevision("e-w"));
    }

    [Fact]
    public async Task A_redeploy_replaces_the_other_instances_files()
    {
        await DeployAsync(a, "1.0", "one");
        await DeployAsync(a, "2.0", "two");

        Assert.Equal("two", b.Served("e-w"));
        Assert.True(b.Registry.TryGet("e-w", out var model) && model.Widget.Version == "2.0");
    }

    [Fact]
    public async Task A_removal_reaches_the_other_instance()
    {
        await DeployAsync(a, "1.0", "one");

        await a.Deployer.UndeployAsync("e-w");

        Assert.Null(b.Served("e-w"));
        Assert.False(Directory.Exists(b.Store.LiveDirectory("e-w")));
        Assert.Empty(await archive.ListAsync("e-w", default));
    }

    [Fact]
    public async Task Versions_are_the_same_on_every_instance()
    {
        await DeployAsync(a, "1.0", "one");
        await DeployAsync(b, "2.0", "two");
        await DeployAsync(a, "3.0", "three");

        var onA = await a.Deployer.GetVersionsAsync("e-w");
        var onB = await b.Deployer.GetVersionsAsync("e-w");

        Assert.Equal(["2.0", "1.0"], onA.Select(v => v.Version));
        Assert.Equal(onA.Select(v => v.VersionId), onB.Select(v => v.VersionId));
    }

    [Fact]
    public async Task A_rollback_reaches_the_other_instance()
    {
        var first = await DeployAsync(a, "1.0", "one");
        await DeployAsync(a, "2.0", "two");

        // B never had revision one on its own disk: it comes from the archive.
        var restored = await b.Deployer.RollbackAsync("e-w", first.Widget.Widget.Revision);

        Assert.Equal("1.0", restored!.Widget.Version);
        Assert.Equal("one", b.Served("e-w"));
        Assert.Equal("one", a.Served("e-w"));
    }

    [Fact]
    public async Task A_missed_message_is_caught_up_by_reconcile()
    {
        await DeployAsync(a, "1.0", "one");
        hub.Dropping = true;
        await DeployAsync(a, "2.0", "two");
        Assert.Equal("one", b.Served("e-w"));

        await b.Synchronizer.SyncAllAsync(default);

        Assert.Equal("two", b.Served("e-w"));
    }

    [Fact]
    public async Task A_missed_removal_is_caught_up_by_reconcile()
    {
        await DeployAsync(a, "1.0", "one");
        hub.Dropping = true;
        await a.Deployer.UndeployAsync("e-w");

        await b.Synchronizer.SyncAllAsync(default);

        Assert.Null(b.Served("e-w"));
        Assert.False(Directory.Exists(b.Store.LiveDirectory("e-w")));
    }

    [Fact]
    public async Task An_unreachable_archive_keeps_the_old_files_until_it_is_back()
    {
        await DeployAsync(a, "1.0", "one");
        hub.Dropping = true;
        await DeployAsync(a, "2.0", "two");
        archive.Unreachable = true;

        await b.Synchronizer.SyncAllAsync(default);
        Assert.Equal("one", b.Served("e-w"));

        archive.Unreachable = false;
        await b.Synchronizer.SyncAllAsync(default);
        Assert.Equal("two", b.Served("e-w"));
    }

    [Fact]
    public async Task Every_instance_converges_on_the_revision_the_database_holds()
    {
        // Both instances deploy at once; the last database write wins, and both end up serving it.
        hub.Dropping = true;
        await DeployAsync(a, "1.0", "from a");
        var last = await DeployAsync(b, "2.0", "from b");

        await a.Synchronizer.SyncAllAsync(default);
        await b.Synchronizer.SyncAllAsync(default);

        Assert.Equal("from b", a.Served("e-w"));
        Assert.Equal("from b", b.Served("e-w"));
        Assert.Equal(last.Widget.Widget.Revision, a.Store.ReadLocalRevision("e-w"));
    }

    [Fact]
    public async Task Without_a_shared_archive_versions_stay_local()
    {
        var alone = new Instance(this, "alone", new NullWidgetArchive());
        using (alone)
        {
            using (var v1 = TestPackages.Simple("http://e/solo", version: "1.0"))
                await alone.Deployer.DeployAsync(v1);
            using (var v2 = TestPackages.Simple("http://e/solo", version: "2.0"))
                await alone.Deployer.DeployAsync(v2);

            Assert.Equal(["1.0"], (await alone.Deployer.GetVersionsAsync("e-solo")).Select(v => v.Version));
            Assert.Empty(await archive.ListAsync("e-solo", default));
        }
    }
}
