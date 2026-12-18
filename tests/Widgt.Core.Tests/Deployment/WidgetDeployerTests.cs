// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Widgt.Core.Deployment;
using Widgt.Core.Features;
using Widgt.Core.Model;
using Widgt.Core.Packaging;
using Widgt.Core.Storage;
using Widgt.Tests;

namespace Widgt.Core.Tests.Deployment;

/// <summary>A clock that moves forward one second every time it is read, so version ids never collide.</summary>
internal sealed class SteppingClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => now = now.AddSeconds(1);
}

internal sealed class RecordingListener : IWidgetLifecycleListener
{
    public List<string> Events { get; } = [];

    public bool Throw { get; set; }

    public Task OnDeployedAsync(WidgetModel widget, CancellationToken cancellationToken) => Record("deployed:" + widget.Slug);

    public Task OnUndeployedAsync(WidgetModel widget, CancellationToken cancellationToken) => Record("undeployed:" + widget.Slug);

    private Task Record(string evt)
    {
        Events.Add(evt);
        return Throw ? throw new InvalidOperationException("listener failed") : Task.CompletedTask;
    }
}

[TestFixture]
public class WidgetDeployerTests
{
    private string root = null!;
    private WidgtOptions settings = null!;
    private WidgetStore store = null!;
    private InMemoryWidgetRepository repository = null!;
    private WidgetRegistry registry = null!;
    private RecordingListener listener = null!;
    private WidgetDeployer deployer = null!;

    private string DeployRoot => settings.DeployDirectory;

    [SetUp]
    public void SetUp()
    {
        root = TestPackages.TempDirectory();
        settings = new WidgtOptions
        {
            DeployDirectory = Path.Combine(root, "deploy"),
            FeatureDirectory = Path.Combine(root, "features"),
            MaxRetainedVersions = 2,
        };
        Directory.CreateDirectory(settings.FeatureDirectory);

        var options = Options.Create(settings);
        store = new WidgetStore(options);
        repository = new InMemoryWidgetRepository();
        registry = new WidgetRegistry(repository, store, NullLogger<WidgetRegistry>.Instance);
        listener = new RecordingListener();

        var catalog = new FolderFeatureCatalog(options, NullLogger<FolderFeatureCatalog>.Instance);
        var injector = new FeatureInjector(catalog, options, NullLogger<FeatureInjector>.Instance);
        deployer = new WidgetDeployer(store, registry, repository, injector, [listener], options, NullLogger<WidgetDeployer>.Instance, new SteppingClock());
    }

    [TearDown]
    public void TearDown() => TestPackages.DeleteDirectory(root);

    private static FileStream Sample(string name) =>
        File.OpenRead(Path.Combine(TestContext.CurrentContext.TestDirectory, "Widgets", name + ".wgt"));

    private string StagingContents() =>
        Directory.Exists(Path.Combine(DeployRoot, ".staging"))
            ? string.Join(",", Directory.EnumerateFileSystemEntries(Path.Combine(DeployRoot, ".staging")))
            : string.Empty;

    [Test]
    public async Task Deploys_a_valid_widget()
    {
        await using var package = Sample("helloworld");
        var result = await deployer.DeployAsync(package);

        Assert.Multiple(async () =>
        {
            Assert.That(result.Widget.Slug, Is.EqualTo("ewb-idbs-com-widgets-helloworld"));
            Assert.That(result.Widget.RootDirectory, Is.EqualTo(Path.Combine(DeployRoot, result.Widget.Slug)));
            Assert.That(File.Exists(Path.Combine(result.Widget.RootDirectory, "index.html")), Is.True);
            Assert.That(registry.TryGet(result.Widget.Slug, out _), Is.True);
            Assert.That(await repository.FindBySlugAsync(result.Widget.Slug), Is.Not.Null);
            Assert.That(listener.Events, Is.EqualTo(new[] { "deployed:ewb-idbs-com-widgets-helloworld" }));
            Assert.That(result.ReplacedVersionId, Is.Null);
            Assert.That(StagingContents(), Is.Empty);
        });
    }

    [Test]
    public async Task Unpacks_sub_directories()
    {
        await using var package = Sample("subdirs");
        var result = await deployer.DeployAsync(package);
        Assert.That(File.Exists(Path.Combine(result.Widget.RootDirectory, "scripts", "script.js")), Is.True);
    }

    [Test]
    public async Task Infers_the_start_file_when_the_manifest_names_none()
    {
        // todo.wgt requires this feature; per the specification it cannot be deployed without it.
        WriteFeature("http://wave.google.com", string.Empty);
        await using var package = Sample("todo");
        var result = await deployer.DeployAsync(package);
        Assert.That(result.Widget.Widget.Contents.Single().Src, Is.EqualTo("index.html"));
    }

    [Test]
    public void Rejects_a_widget_without_any_start_file()
    {
        using var package = TestPackages.Create(new Dictionary<string, string> { ["config.xml"] = TestPackages.Manifest("http://e/w") });

        Assert.That(async () => await deployer.DeployAsync(package), Throws.InstanceOf<WidgetPackageException>());
        Assert.That(Directory.Exists(Path.Combine(DeployRoot, "e-w")), Is.False);
        Assert.That(StagingContents(), Is.Empty);
    }

    [Test]
    public async Task Rejects_a_named_start_file_that_is_missing()
    {
        using var package = TestPackages.Simple("http://e/w", "<content src=\"missing.html\"/>");

        var ex = await Assert.ThrowsAsync<WidgetPackageException>(async () => await deployer.DeployAsync(package));
        Assert.That(ex!.Errors, Has.Some.Contains("missing.html"));
    }

    [TestCase("C:/Users")]
    [TestCase("/")]
    [TestCase("not an iri")]
    [TestCase("")]
    public void Rejects_ids_that_are_not_iris(string id)
    {
        using var package = TestPackages.Simple(id);
        Assert.That(async () => await deployer.DeployAsync(package), Throws.InstanceOf<WidgetPackageException>());
    }

    [Test]
    public async Task An_id_naming_a_real_directory_never_touches_that_directory()
    {
        // The old code turned ids into paths, so an id naming an existing directory got it deleted on redeploy.
        var sentinel = Path.Combine(root, "sentinel");
        Directory.CreateDirectory(sentinel);
        await File.WriteAllTextAsync(Path.Combine(sentinel, "keep.txt"), "keep");
        var id = new Uri(sentinel).AbsoluteUri; // file:///...

        for (var i = 0; i < 2; i++)
        {
            using var package = TestPackages.Simple(id);
            var result = await deployer.DeployAsync(package);
            Assert.That(result.Widget.RootDirectory, Does.StartWith(DeployRoot));
        }

        await deployer.UndeployAsync(WidgetIdentifier.CreateSlug(id));

        Assert.That(File.ReadAllText(Path.Combine(sentinel, "keep.txt")), Is.EqualTo("keep"));
    }

    [Test]
    public async Task A_rejected_redeploy_leaves_the_previous_version_untouched()
    {
        using (var v1 = TestPackages.Simple("http://e/w", body: "one"))
        {
            await deployer.DeployAsync(v1);
        }

        using var broken = TestPackages.Simple("http://e/w", "<content src=\"missing.html\"/>", version: "2.0");
        Assert.That(async () => await deployer.DeployAsync(broken), Throws.InstanceOf<WidgetPackageException>());

        Assert.Multiple(async () =>
        {
            Assert.That(registry.TryGet("e-w", out var live), Is.True);
            Assert.That(live.Widget.Version, Is.EqualTo("1.0"));
            Assert.That(File.ReadAllText(Path.Combine(live.RootDirectory, "index.html")), Is.EqualTo("one"));
            Assert.That((await repository.FindBySlugAsync("e-w"))!.Version, Is.EqualTo("1.0"));
            Assert.That(deployer.GetVersions("e-w"), Is.Empty);
        });
    }

    [Test]
    public async Task Redeploying_archives_the_previous_version_and_rollback_restores_it()
    {
        using (var v1 = TestPackages.Simple("http://e/w", version: "1.0", body: "one"))
        {
            await deployer.DeployAsync(v1);
        }

        DeploymentResult second;
        using (var v2 = TestPackages.Simple("http://e/w", version: "2.0", body: "two"))
        {
            second = await deployer.DeployAsync(v2);
        }

        Assert.That(second.ReplacedVersionId, Is.Not.Null);
        Assert.That(deployer.GetVersions("e-w").Select(v => v.Version), Is.EqualTo(new[] { "1.0" }));

        var restored = await deployer.RollbackAsync("e-w");

        Assert.Multiple(() =>
        {
            Assert.That(restored!.Widget.Version, Is.EqualTo("1.0"));
            Assert.That(File.ReadAllText(Path.Combine(restored.RootDirectory, "index.html")), Is.EqualTo("one"));
            Assert.That(registry.TryGet("e-w", out var live) && live.Widget.Version == "1.0", Is.True);

            // The version that was rolled back is itself archived, so the rollback can be undone.
            Assert.That(deployer.GetVersions("e-w").Select(v => v.Version), Is.EquivalentTo(new[] { "1.0", "2.0" }));
            Assert.That(listener.Events, Is.EqualTo(new[] { "deployed:e-w", "deployed:e-w", "deployed:e-w" }));
        });
    }

    [Test]
    public async Task Keeps_only_the_configured_number_of_versions()
    {
        foreach (var version in new[] { "1", "2", "3", "4" })
        {
            using var package = TestPackages.Simple("http://e/w", version: version);
            await deployer.DeployAsync(package);
        }

        Assert.That(deployer.GetVersions("e-w").Select(v => v.Version), Is.EqualTo(new[] { "3", "2" }));
    }

    [Test]
    public async Task Rollback_returns_null_when_there_is_nothing_to_restore()
    {
        using var package = TestPackages.Simple("http://e/w");
        await deployer.DeployAsync(package);

        Assert.Multiple(async () =>
        {
            Assert.That(await deployer.RollbackAsync("e-w"), Is.Null);
            Assert.That(await deployer.RollbackAsync("e-w", "20990101T000000000Z"), Is.Null);
            Assert.That(await deployer.RollbackAsync("e-w", "../../x"), Is.Null);
            Assert.That(await deployer.RollbackAsync("unknown"), Is.Null);
        });
    }

    [Test]
    public async Task Undeploy_removes_files_versions_and_record()
    {
        for (var i = 0; i < 2; i++)
        {
            using var package = TestPackages.Simple("http://e/w");
            await deployer.DeployAsync(package);
        }

        Assert.That(await deployer.UndeployAsync("e-w"), Is.True);

        Assert.Multiple(async () =>
        {
            Assert.That(Directory.Exists(Path.Combine(DeployRoot, "e-w")), Is.False);
            Assert.That(Directory.Exists(Path.Combine(DeployRoot, ".versions", "e-w")), Is.False);
            Assert.That(registry.GetAll(), Is.Empty);
            Assert.That(await repository.GetAllAsync(), Is.Empty);
            Assert.That(listener.Events.Last(), Is.EqualTo("undeployed:e-w"));
        });
    }

    [TestCase("unknown")]
    [TestCase("../deploy")]
    [TestCase("")]
    public async Task Undeploy_returns_false_for_unknown_or_invalid_slugs(string slug) =>
        Assert.That(await deployer.UndeployAsync(slug), Is.False);

    [Test]
    public async Task Rejects_a_different_widget_that_maps_to_the_same_slug()
    {
        using (var first = TestPackages.Simple("http://example.com/a.b", body: "first"))
        {
            await deployer.DeployAsync(first);
        }

        using var second = TestPackages.Simple("http://example.com/a-b");
        Assert.That(async () => await deployer.DeployAsync(second), Throws.InstanceOf<WidgetConflictException>());
        Assert.That(registry.TryGet("example-com-a-b", out var live) && live.Widget.WidgetId == "http://example.com/a.b", Is.True);
    }

    [Test]
    public async Task Rejects_a_widget_requiring_a_missing_feature()
    {
        using var package = TestPackages.Simple("http://e/w", "<feature name=\"http://example.com/camera\"/>");

        var ex = await Assert.ThrowsAsync<WidgetPackageException>(async () => await deployer.DeployAsync(package));
        Assert.That(ex!.Errors, Has.Some.Contains("http://example.com/camera"));
    }

    [Test]
    public async Task Warns_about_a_missing_optional_feature()
    {
        using var package = TestPackages.Simple("http://e/w", "<feature name=\"http://example.com/camera\" required=\"false\"/>");
        var result = await deployer.DeployAsync(package);
        Assert.That(result.Warnings, Has.Some.Contains("http://example.com/camera"));
    }

    [Test]
    public async Task Injects_features_in_request_order_into_every_start_file()
    {
        WriteFeature("first", "<script src=\"a.js\"/>");
        WriteFeature("http://example.com/second", "<script src=\"b.js\"/><stylesheet src=\"c.css\"/>");

        using var package = TestPackages.Create(new Dictionary<string, string>
        {
            ["config.xml"] = TestPackages.Manifest("http://e/w", "<feature name=\"first\"/><feature name=\"http://example.com/second\"/>"),
            ["index.html"] = TestPackages.Html,
            ["locales/fr/index.html"] = TestPackages.Html,
        });

        var result = await deployer.DeployAsync(package);

        foreach (var file in new[] { "index.html", Path.Combine("locales", "fr", "index.html") })
        {
            var html = File.ReadAllText(Path.Combine(result.Widget.RootDirectory, file));
            var a = html.IndexOf("file=a.js", StringComparison.Ordinal);
            var b = html.IndexOf("file=b.js", StringComparison.Ordinal);
            var c = html.IndexOf("file=c.css", StringComparison.Ordinal);

            Assert.Multiple(() =>
            {
                Assert.That(a, Is.GreaterThan(0), file);
                Assert.That(b, Is.GreaterThan(a), file);
                Assert.That(c, Is.GreaterThan(b), file);
                Assert.That(html, Does.Contain("featureId=http%3A%2F%2Fexample.com%2Fsecond"), file);
                Assert.That(html, Does.Contain("<body>hello</body>"), file);
            });
        }
    }

    [Test]
    public async Task A_failing_listener_does_not_fail_the_deployment()
    {
        listener.Throw = true;
        using var package = TestPackages.Simple("http://e/w");

        var result = await deployer.DeployAsync(package);

        Assert.That(registry.TryGet(result.Widget.Slug, out _), Is.True);
    }

    [Test]
    public async Task Registry_initialisation_skips_widgets_whose_files_are_missing()
    {
        await repository.UpsertAsync(new Widget { WidgetId = "http://e/gone", Slug = "e-gone" });
        using (var package = TestPackages.Simple("http://e/w"))
        {
            await deployer.DeployAsync(package);
        }

        await registry.InitializeAsync();

        Assert.That(registry.GetAll().Select(w => w.Slug), Is.EqualTo(new[] { "e-w" }));
    }

    private void WriteFeature(string id, string includes)
    {
        var directory = Path.Combine(settings.FeatureDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, FolderFeatureCatalog.ManifestFileName), $"<feature><name>{id}</name>{includes}</feature>");
    }
}
