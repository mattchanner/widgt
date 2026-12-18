// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Widgt.Core.Features;
using Widgt.Tests;

namespace Widgt.Core.Tests.Features;

[TestFixture]
public class FolderFeatureCatalogTests
{
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private string root = null!;
    private ManualClock clock = null!;
    private FolderFeatureCatalog catalog = null!;

    [SetUp]
    public void SetUp()
    {
        root = TestPackages.TempDirectory();
        clock = new ManualClock();
        catalog = new FolderFeatureCatalog(Options.Create(new WidgtOptions { FeatureDirectory = root }), NullLogger<FolderFeatureCatalog>.Instance, clock);
    }

    [TearDown]
    public void TearDown() => TestPackages.DeleteDirectory(root);

    private string Write(string folder, string xml)
    {
        var directory = Path.Combine(root, folder);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FolderFeatureCatalog.ManifestFileName);
        File.WriteAllText(path, xml);
        return path;
    }

    [Test]
    public void Loads_includes_in_document_order()
    {
        Write("ch", """
            <feature>
              <name>charts</name>
              <script src="a.js"/>
              <stylesheet src="b.css"/>
              <middleware src="c.smolt" path="/api/"/>
              <middleware src="ignored.smolt"/>
              <unknown src="x"/>
            </feature>
            """);

        Assert.That(catalog.TryGetFeature("CHARTS", out var feature), Is.True);
        Assert.That(feature.Includes, Is.EqualTo(new[]
        {
            new FeatureInclude(FeatureIncludeType.Script, "a.js"),
            new FeatureInclude(FeatureIncludeType.Stylesheet, "b.css"),
            new FeatureInclude(FeatureIncludeType.Middleware, "c.smolt", "api"),
        }));
    }

    [Test]
    public void Picks_up_a_feature_added_after_start_up()
    {
        Write("one", "<feature><name>one</name></feature>");
        Assert.That(catalog.TryGetFeature("two", out _), Is.False);

        Write("two", "<feature><name>two</name></feature>");
        clock.Now += TimeSpan.FromSeconds(5);

        Assert.That(catalog.TryGetFeature("two", out _), Is.True);
    }

    [Test]
    public void Reloads_a_changed_feature()
    {
        var path = Write("one", "<feature><name>one</name><script src=\"old.js\"/></feature>");
        Assert.That(catalog.TryGetFeature("one", out _), Is.True);

        File.WriteAllText(path, "<feature><name>one</name><script src=\"new.js\"/></feature>");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

        Assert.That(catalog.TryGetFeature("one", out var feature), Is.True);
        Assert.That(feature.Includes.Single().Src, Is.EqualTo("new.js"));
    }

    [Test]
    public void Skips_malformed_manifests()
    {
        Write("bad", "<feature><name>bad");
        Write("noname", "<feature/>");
        Write("dtd", "<!DOCTYPE feature [<!ENTITY x \"y\">]><feature><name>&x;</name></feature>");
        Write("good", "<feature><name>good</name></feature>");

        Assert.That(catalog.GetAll().Select(f => f.Id), Is.EqualTo(new[] { "good" }));
    }

    [Test]
    public void Has_no_features_when_the_directory_is_missing()
    {
        TestPackages.DeleteDirectory(root);
        Assert.That(catalog.GetAll(), Is.Empty);
    }
}
