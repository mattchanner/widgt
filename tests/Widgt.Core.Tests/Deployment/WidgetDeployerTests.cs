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

    public Task OnDeployedAsync(WidgetModel widget, CancellationToken cancellationToken) =>
        Record("deployed:" + widget.Slug);

    public Task OnUndeployedAsync(WidgetModel widget, CancellationToken cancellationToken) =>
        Record("undeployed:" + widget.Slug);

    private Task Record(string evt)
    {
        Events.Add(evt);
        return Throw ? throw new InvalidOperationException("listener failed") : Task.CompletedTask;
    }
}

public class WidgetDeployerTests : IDisposable
{
    private string root = null!;
    private WidgtOptions settings = null!;
    private WidgetStore store = null!;
    private InMemoryWidgetRepository repository = null!;
    private WidgetRegistry registry = null!;
    private RecordingListener listener = null!;
    private WidgetDeployer deployer = null!;

    private string DeployRoot => settings.DeployDirectory;

    public WidgetDeployerTests()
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
        deployer = new WidgetDeployer(
            store,
            registry,
            repository,
            injector,
            [listener],
            options,
            NullLogger<WidgetDeployer>.Instance,
            new SteppingClock()
        );
    }

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private static FileStream Sample(string name) =>
        File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Widgets", name + ".wgt"));

    private string StagingContents() =>
        Directory.Exists(Path.Combine(DeployRoot, ".staging"))
            ? string.Join(",", Directory.EnumerateFileSystemEntries(Path.Combine(DeployRoot, ".staging")))
            : string.Empty;

    [Fact]
    public async Task Deploys_a_valid_widget()
    {
        await using var package = Sample("helloworld");
        var result = await deployer.DeployAsync(package);

        Assert.Equal("ewb-idbs-com-widgets-helloworld", result.Widget.Slug);
        Assert.Equal(Path.Combine(DeployRoot, result.Widget.Slug), result.Widget.RootDirectory);
        Assert.True(File.Exists(Path.Combine(result.Widget.RootDirectory, "index.html")));
        Assert.True(registry.TryGet(result.Widget.Slug, out _));
        Assert.NotNull(await repository.FindBySlugAsync(result.Widget.Slug));
        Assert.Equal(new[] { "deployed:ewb-idbs-com-widgets-helloworld" }, listener.Events);
        Assert.Null(result.ReplacedVersionId);
        Assert.Empty(StagingContents());
    }

    [Fact]
    public async Task Unpacks_sub_directories()
    {
        await using var package = Sample("subdirs");
        var result = await deployer.DeployAsync(package);
        Assert.True(File.Exists(Path.Combine(result.Widget.RootDirectory, "scripts", "script.js")));
    }

    [Fact]
    public async Task Infers_the_start_file_when_the_manifest_names_none()
    {
        // todo.wgt requires this feature; per the specification it cannot be deployed without it.
        WriteFeature("http://wave.google.com", string.Empty);
        await using var package = Sample("todo");
        var result = await deployer.DeployAsync(package);
        Assert.Equal("index.html", result.Widget.Widget.Contents.Single().Src);
    }

    [Fact]
    public async Task Rejects_a_widget_without_any_start_file()
    {
        using var package = TestPackages.Create(
            new Dictionary<string, string> { ["config.xml"] = TestPackages.Manifest("http://e/w") }
        );

        await Assert.ThrowsAnyAsync<WidgetPackageException>(() => deployer.DeployAsync(package));
        Assert.False(Directory.Exists(Path.Combine(DeployRoot, "e-w")));
        Assert.Empty(StagingContents());
    }

    [Fact]
    public async Task Rejects_a_named_start_file_that_is_missing()
    {
        using var package = TestPackages.Simple("http://e/w", "<content src=\"missing.html\"/>");

        var ex = await Assert.ThrowsAsync<WidgetPackageException>(async () => await deployer.DeployAsync(package));
        Assert.Contains(ex!.Errors, item => item.Contains("missing.html"));
    }

    [Theory]
    [InlineData("C:/Users")]
    [InlineData("/")]
    [InlineData("not an iri")]
    [InlineData("")]
    public async Task Rejects_ids_that_are_not_iris(string id)
    {
        using var package = TestPackages.Simple(id);
        await Assert.ThrowsAnyAsync<WidgetPackageException>(() => deployer.DeployAsync(package));
    }

    [Fact]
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
            Assert.StartsWith(DeployRoot, result.Widget.RootDirectory);
        }

        await deployer.UndeployAsync(WidgetIdentifier.CreateSlug(id));

        Assert.Equal("keep", File.ReadAllText(Path.Combine(sentinel, "keep.txt")));
    }

    [Fact]
    public async Task A_rejected_redeploy_leaves_the_previous_version_untouched()
    {
        using (var v1 = TestPackages.Simple("http://e/w", body: "one"))
        {
            await deployer.DeployAsync(v1);
        }

        using var broken = TestPackages.Simple("http://e/w", "<content src=\"missing.html\"/>", version: "2.0");
        await Assert.ThrowsAnyAsync<WidgetPackageException>(() => deployer.DeployAsync(broken));

        Assert.True(registry.TryGet("e-w", out var live));
        Assert.Equal("1.0", live.Widget.Version);
        Assert.Equal(
            "one",
            TestPackages.WithoutRuntime(File.ReadAllText(Path.Combine(live.RootDirectory, "index.html")))
        );
        Assert.Equal("1.0", (await repository.FindBySlugAsync("e-w"))!.Version);
        Assert.Empty(deployer.GetVersions("e-w"));
    }

    [Fact]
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

        Assert.NotNull(second.ReplacedVersionId);
        Assert.Equal(new[] { "1.0" }, deployer.GetVersions("e-w").Select(v => v.Version));

        var restored = await deployer.RollbackAsync("e-w");

        Assert.Equal("1.0", restored!.Widget.Version);
        Assert.Equal(
            "one",
            TestPackages.WithoutRuntime(File.ReadAllText(Path.Combine(restored.RootDirectory, "index.html")))
        );
        Assert.True(registry.TryGet("e-w", out var live) && live.Widget.Version == "1.0");

        // The version that was rolled back is itself archived, so the rollback can be undone.
        Assert.Equivalent(new[] { "1.0", "2.0" }, deployer.GetVersions("e-w").Select(v => v.Version));
        Assert.Equal(new[] { "deployed:e-w", "deployed:e-w", "deployed:e-w" }, listener.Events);
    }

    private const string RevisionPattern = @"^\d{8}T\d{9}Z(-\d+)?$";

    [Fact]
    public async Task Deploy_assigns_a_revision()
    {
        using var package = TestPackages.Simple("http://e/w");
        var result = await deployer.DeployAsync(package);

        Assert.Matches(RevisionPattern, result.Widget.Widget.Revision);
        Assert.Equal(result.Widget.Widget.Revision, (await repository.FindBySlugAsync("e-w"))!.Revision);
    }

    [Fact]
    public async Task Redeploy_archives_the_old_revision_under_its_own_id()
    {
        DeploymentResult first;
        using (var v1 = TestPackages.Simple("http://e/w", version: "1.0"))
            first = await deployer.DeployAsync(v1);
        using (var v2 = TestPackages.Simple("http://e/w", version: "2.0"))
        {
            var second = await deployer.DeployAsync(v2);
            Assert.NotEqual(first.Widget.Widget.Revision, second.Widget.Widget.Revision);
            Assert.Equal(first.Widget.Widget.Revision, second.ReplacedVersionId);
        }

        Assert.Equal(first.Widget.Widget.Revision, deployer.GetVersions("e-w").First().VersionId);
    }

    [Fact]
    public async Task The_local_marker_matches_the_live_revision()
    {
        using (var v1 = TestPackages.Simple("http://e/w", version: "1.0"))
            await deployer.DeployAsync(v1);
        using (var v2 = TestPackages.Simple("http://e/w", version: "2.0"))
            await deployer.DeployAsync(v2);
        Assert.True(registry.TryGet("e-w", out var live));
        Assert.Equal(live.Widget.Revision, store.ReadLocalRevision("e-w"));

        var restored = await deployer.RollbackAsync("e-w");

        Assert.Equal(restored!.Widget.Revision, store.ReadLocalRevision("e-w"));
        await deployer.UndeployAsync("e-w");
        Assert.Null(store.ReadLocalRevision("e-w"));
    }

    [Fact]
    public async Task A_rollback_is_a_new_revision()
    {
        DeploymentResult first;
        using (var v1 = TestPackages.Simple("http://e/w", version: "1.0"))
            first = await deployer.DeployAsync(v1);
        using (var v2 = TestPackages.Simple("http://e/w", version: "2.0"))
            await deployer.DeployAsync(v2);

        var restored = await deployer.RollbackAsync("e-w", first.Widget.Widget.Revision);

        Assert.Matches(RevisionPattern, restored!.Widget.Revision);
        Assert.DoesNotContain(restored.Widget.Revision, deployer.GetVersions("e-w").Select(v => v.VersionId));
        Assert.Equal("1.0", restored.Widget.Version);
    }

    [Fact]
    public async Task Keeps_only_the_configured_number_of_versions()
    {
        foreach (var version in new[] { "1", "2", "3", "4" })
        {
            using var package = TestPackages.Simple("http://e/w", version: version);
            await deployer.DeployAsync(package);
        }

        Assert.Equal(new[] { "3", "2" }, deployer.GetVersions("e-w").Select(v => v.Version));
    }

    [Fact]
    public async Task Rollback_returns_null_when_there_is_nothing_to_restore()
    {
        using var package = TestPackages.Simple("http://e/w");
        await deployer.DeployAsync(package);

        Assert.Null(await deployer.RollbackAsync("e-w"));
        Assert.Null(await deployer.RollbackAsync("e-w", "20990101T000000000Z"));
        Assert.Null(await deployer.RollbackAsync("e-w", "../../x"));
        Assert.Null(await deployer.RollbackAsync("unknown"));
    }

    [Fact]
    public async Task Undeploy_removes_files_versions_and_record()
    {
        for (var i = 0; i < 2; i++)
        {
            using var package = TestPackages.Simple("http://e/w");
            await deployer.DeployAsync(package);
        }

        Assert.True(await deployer.UndeployAsync("e-w"));

        Assert.False(Directory.Exists(Path.Combine(DeployRoot, "e-w")));
        Assert.False(Directory.Exists(Path.Combine(DeployRoot, ".versions", "e-w")));
        Assert.Empty(registry.GetAll());
        Assert.Empty(await repository.GetAllAsync());
        Assert.Equal("undeployed:e-w", listener.Events.Last());
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("../deploy")]
    [InlineData("")]
    public async Task Undeploy_returns_false_for_unknown_or_invalid_slugs(string slug) =>
        Assert.False(await deployer.UndeployAsync(slug));

    [Fact]
    public async Task Rejects_a_different_widget_that_maps_to_the_same_slug()
    {
        using (var first = TestPackages.Simple("http://example.com/a.b", body: "first"))
        {
            await deployer.DeployAsync(first);
        }

        using var second = TestPackages.Simple("http://example.com/a-b");
        await Assert.ThrowsAnyAsync<WidgetConflictException>(() => deployer.DeployAsync(second));
        Assert.True(
            registry.TryGet("example-com-a-b", out var live) && live.Widget.WidgetId == "http://example.com/a.b"
        );
    }

    [Fact]
    public async Task Rejects_a_widget_requiring_a_missing_feature()
    {
        using var package = TestPackages.Simple("http://e/w", "<feature name=\"http://example.com/camera\"/>");

        var ex = await Assert.ThrowsAsync<WidgetPackageException>(async () => await deployer.DeployAsync(package));
        Assert.Contains(ex!.Errors, item => item.Contains("http://example.com/camera"));
    }

    [Fact]
    public async Task Warns_about_a_missing_optional_feature()
    {
        using var package = TestPackages.Simple(
            "http://e/w",
            "<feature name=\"http://example.com/camera\" required=\"false\"/>"
        );
        var result = await deployer.DeployAsync(package);
        Assert.Contains(result.Warnings, item => item.Contains("http://example.com/camera"));
    }

    [Fact]
    public async Task Injects_features_in_request_order_into_every_start_file()
    {
        WriteFeature("first", "<script src=\"a.js\"/>");
        WriteFeature("http://example.com/second", "<script src=\"b.js\"/><stylesheet src=\"c.css\"/>");

        using var package = TestPackages.Create(
            new Dictionary<string, string>
            {
                ["config.xml"] = TestPackages.Manifest(
                    "http://e/w",
                    "<feature name=\"first\"/><feature name=\"http://example.com/second\"/>"
                ),
                ["index.html"] = TestPackages.Html,
                ["locales/fr/index.html"] = TestPackages.Html,
            }
        );

        var result = await deployer.DeployAsync(package);

        foreach (var file in new[] { "index.html", Path.Combine("locales", "fr", "index.html") })
        {
            var html = File.ReadAllText(Path.Combine(result.Widget.RootDirectory, file));
            var a = html.IndexOf("file=a.js", StringComparison.Ordinal);
            var b = html.IndexOf("file=b.js", StringComparison.Ordinal);
            var c = html.IndexOf("file=c.css", StringComparison.Ordinal);

            Assert.True(a > 0, file);
            Assert.True(b > a, file);
            Assert.True(c > b, file);
            Assert.Contains("featureId=http%3A%2F%2Fexample.com%2Fsecond", html);
            Assert.Contains("<body>hello</body>", html);
        }
    }

    [Fact]
    public async Task A_failing_listener_does_not_fail_the_deployment()
    {
        listener.Throw = true;
        using var package = TestPackages.Simple("http://e/w");

        var result = await deployer.DeployAsync(package);

        Assert.True(registry.TryGet(result.Widget.Slug, out _));
    }

    [Fact]
    public async Task Registry_initialisation_skips_widgets_whose_files_are_missing()
    {
        await repository.UpsertAsync(new Widget { WidgetId = "http://e/gone", Slug = "e-gone" });
        using (var package = TestPackages.Simple("http://e/w"))
        {
            await deployer.DeployAsync(package);
        }

        await registry.InitializeAsync();

        Assert.Equal(new[] { "e-w" }, registry.GetAll().Select(w => w.Slug));
    }

    private void WriteFeature(string id, string includes)
    {
        var directory = Path.Combine(settings.FeatureDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, FolderFeatureCatalog.ManifestFileName),
            $"<feature><name>{id}</name>{includes}</feature>"
        );
    }

    [Fact]
    public async Task Rollback_adds_the_runtime_to_an_old_version()
    {
        await deployer.DeployAsync(TestPackages.Simple("http://e/old", version: "1", body: "one"));
        await deployer.DeployAsync(TestPackages.Simple("http://e/old", version: "2", body: "two"));

        // A version archived before Widgt added the widget object has plain start pages.
        var archived = Directory.GetDirectories(store.VersionsDirectory("e-old")).Single();
        File.WriteAllText(Path.Combine(archived, "index.html"), "one");

        var restored = await deployer.RollbackAsync("e-old");

        var html = File.ReadAllText(Path.Combine(restored!.RootDirectory, "index.html"));
        Assert.Contains("id=\"widgt-widget\"", html);
        Assert.Equal("one", TestPackages.WithoutRuntime(html));
    }

    [Fact]
    public async Task Rollback_does_not_add_feature_scripts_twice()
    {
        var feature = Path.Combine(settings.FeatureDirectory, "extra");
        Directory.CreateDirectory(feature);
        File.WriteAllText(
            Path.Combine(feature, "feature.xml"),
            "<feature><name>extra</name><script src=\"lib.js\"/><stylesheet src=\"lib.css\"/></feature>"
        );
        File.WriteAllText(Path.Combine(feature, "lib.js"), "");
        File.WriteAllText(Path.Combine(feature, "lib.css"), "");
        const string Extra = "<feature name=\"extra\"/>";

        await deployer.DeployAsync(TestPackages.Simple("http://e/featured", Extra, version: "1"));
        await deployer.DeployAsync(TestPackages.Simple("http://e/featured", Extra, version: "2"));
        var restored = await deployer.RollbackAsync("e-featured");

        var html = File.ReadAllText(Path.Combine(restored!.RootDirectory, "index.html"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "file=lib\\.js"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "file=lib\\.css"));
    }
}
