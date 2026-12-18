// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text.Json;
using System.Xml.Linq;
using HtmlAgilityPack;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Widgt.Core.Features;
using Widgt.Core.Localization;
using Widgt.Core.Model;
using Widgt.Core.Packaging;
using Widgt.Tests;

namespace Widgt.Core.Tests.Features;

public sealed class WidgetRuntimeInjectorTests : IDisposable
{
    private const string Manifest = """
        <widget xmlns="http://www.w3.org/ns/widgets" id="http://example.org/clock" version="2.1" width="300" height="200">
          <name short="Clock">World clock</name>
          <name xml:lang="fr" short="Horloge">Horloge mondiale</name>
          <description>Shows the time</description>
          <author href="https://example.org" email="me@example.org">Ann Author</author>
          <preference name="city" value="London"/>
          <preference name="city" xml:lang="fr" value="Paris"/>
          <preference name="mode" value="fixed" readonly="true"/>
          <preference name="tricky" value="&lt;/script&gt;&lt;b&gt;"/>
        </widget>
        """;

    private readonly string root = TestPackages.TempDirectory();

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private static Widget Clock() => new ConfigFileParser().Parse(XDocument.Parse(Manifest));

    private static HtmlDocument Page(string html = "<html><head><title>t</title></head><body></body></html>")
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);
        return document;
    }

    private static WidgetRuntimeMetadata Read(HtmlDocument document) =>
        JsonSerializer.Deserialize<WidgetRuntimeMetadata>(
            document.GetElementbyId(WidgetRuntimeInjector.MetadataElementId)!.InnerText,
            JsonSerializerOptions.Web
        )!;

    [Fact]
    public void Describes_the_widget_in_the_default_language()
    {
        var metadata = WidgetRuntimeInjector.Describe(Clock(), new LocaleName("en"), "example-org-clock");

        Assert.Equal("example-org-clock", metadata.Slug);
        Assert.Equal("http://example.org/clock", metadata.Id);
        Assert.Equal("2.1", metadata.Version);
        Assert.Equal("World clock", metadata.Name);
        Assert.Equal("Clock", metadata.ShortName);
        Assert.Equal("Shows the time", metadata.Description);
        Assert.Equal("Ann Author", metadata.Author);
        Assert.Equal("me@example.org", metadata.AuthorEmail);
        Assert.Equal("https://example.org", metadata.AuthorHref);
        Assert.Equal(300, metadata.Width);
        Assert.Equal(200, metadata.Height);
        Assert.Equal(
            ["city=London", "mode=fixed (read only)", "tricky=</script><b>"],
            metadata.Preferences.Select(p => $"{p.Name}={p.Value}{(p.ReadOnly ? " (read only)" : "")}")
        );
    }

    [Fact]
    public void Describe_uses_the_localized_name_and_preferences()
    {
        var metadata = WidgetRuntimeInjector.Describe(Clock(), new LocaleName("fr"), "example-org-clock");

        Assert.Equal("Horloge mondiale", metadata.Name);
        Assert.Equal("Horloge", metadata.ShortName);
        Assert.Equal(
            ["city=Paris", "mode=fixed", "tricky=</script><b>"],
            metadata.Preferences.Select(p => $"{p.Name}={p.Value}")
        );
    }

    [Fact]
    public void Inserts_the_metadata_block_and_script_first_in_head()
    {
        var document = Page("<html><head><script src=\"mine.js\"></script></head><body></body></html>");
        WidgetRuntimeInjector.Inject(
            document,
            WidgetRuntimeInjector.Describe(Clock(), new LocaleName("en"), "c"),
            "/widgt"
        );

        var head = document.DocumentNode.SelectSingleNode("//head")!;
        var elements = head.ChildNodes.Where(n => n.NodeType == HtmlNodeType.Element).ToList();
        Assert.Equal("widgt-widget", elements[0].Id);
        Assert.Equal("application/json", elements[0].GetAttributeValue("type", ""));
        Assert.Equal("/widgt/_runtime/widget.js", elements[1].GetAttributeValue("src", ""));
        Assert.Equal("mine.js", elements[2].GetAttributeValue("src", ""));
    }

    [Fact]
    public void Escapes_markup_inside_values()
    {
        var document = Page();
        WidgetRuntimeInjector.Inject(
            document,
            WidgetRuntimeInjector.Describe(Clock(), new LocaleName("en"), "c"),
            "/widgt"
        );

        var html = document.DocumentNode.OuterHtml;
        Assert.DoesNotContain("</script><b>", html);
        Assert.Contains("\\u003c/script", html, StringComparison.OrdinalIgnoreCase);

        var reparsed = Page(html);
        Assert.Single(reparsed.DocumentNode.SelectNodes("//*[@id='widgt-widget']")!);
        Assert.Equal("</script><b>", Read(reparsed).Preferences.Single(p => p.Name == "tricky").Value);
    }

    [Fact]
    public void Injecting_twice_keeps_one_block()
    {
        var document = Page();
        var metadata = WidgetRuntimeInjector.Describe(Clock(), new LocaleName("en"), "c");
        WidgetRuntimeInjector.Inject(document, metadata, "/widgt");
        WidgetRuntimeInjector.Inject(document, metadata with { Version = "3" }, "/widgt");

        Assert.Single(document.DocumentNode.SelectNodes("//*[@id='widgt-widget']")!);
        Assert.Single(document.DocumentNode.SelectNodes("//script[@src='/widgt/_runtime/widget.js']")!);
        Assert.Equal("3", Read(document).Version);
    }

    [Fact]
    public void Feature_injection_adds_the_runtime_to_every_start_file()
    {
        File.WriteAllText(Path.Combine(root, "index.html"), TestPackages.Html);
        Directory.CreateDirectory(Path.Combine(root, "locales", "fr"));
        File.WriteAllText(Path.Combine(root, "locales", "fr", "index.html"), TestPackages.Html);
        var widget = Clock();
        widget.Slug = "example-org-clock";
        widget.Contents.Add(new Content { Widget = widget, Src = "index.html" });

        var options = Options.Create(new WidgtOptions { FeatureDirectory = root });
        var injector = new FeatureInjector(
            new FolderFeatureCatalog(options, NullLogger<FolderFeatureCatalog>.Instance),
            options,
            NullLogger<FeatureInjector>.Instance
        );
        var report = injector.Inject(widget, root);

        Assert.True(report.IsValid);
        var english = new HtmlDocument();
        english.Load(Path.Combine(root, "index.html"));
        var french = new HtmlDocument();
        french.Load(Path.Combine(root, "locales", "fr", "index.html"));
        Assert.Equal("World clock", Read(english).Name);
        Assert.Equal("Horloge mondiale", Read(french).Name);
        Assert.Equal("example-org-clock", Read(french).Slug);
    }
}
