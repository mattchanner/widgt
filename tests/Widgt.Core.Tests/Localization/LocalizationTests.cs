// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Localization;
using Widgt.Core.Model;
using Widgt.Core.Tests.Packaging;
using Widgt.Tests;

namespace Widgt.Core.Tests.Localization;

[TestFixture]
public class LocaleNameTests
{
    [Test]
    public void It_throws_for_a_null_locale() => Assert.That(() => new LocaleName(null!), Throws.ArgumentNullException);

    [Test]
    public void It_throws_for_an_empty_locale() => Assert.That(() => new LocaleName(string.Empty), Throws.ArgumentException);

    [Test]
    public void It_lower_cases_and_normalises_the_delimiter() => Assert.That(new LocaleName("en_GB").ToString(), Is.EqualTo("en-gb"));

    [Test]
    public void It_has_structural_equality() => Assert.That(new LocaleName("en-GB"), Is.EqualTo(new LocaleName("en-gb")));

    [Test]
    public void It_is_not_equal_to_a_different_locale() => Assert.That(new LocaleName("en-GB"), Is.Not.EqualTo(new LocaleName("de-DE")));

    [Test]
    public void It_partially_matches_a_bare_language() => Assert.That(new LocaleName("en-GB").PartiallyMatches("en"), Is.True);

    [TestCase("en-")]
    [TestCase("en-GB")]
    [TestCase("e")]
    public void It_does_not_partially_match(string other) => Assert.That(new LocaleName("en-GB").PartiallyMatches(other), Is.False);

    [Test]
    public void Equality_operators_work()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new LocaleName("en-GB") == new LocaleName("en-GB"), Is.True);
            Assert.That(new LocaleName("en-GB") == new LocaleName("en-US"), Is.False);
            Assert.That(new LocaleName("en-GB") == null, Is.False);
            Assert.That(null == new LocaleName("en"), Is.False);
            Assert.That(new LocaleName("en-GB") != new LocaleName("en"), Is.True);
        });
    }

    [Test]
    public void ParseLanguageHeader_orders_by_quality_and_keeps_every_language()
    {
        // The old parser cut the header at the first ';', silently dropping "fr" here.
        var locales = LocaleName.ParseLanguageHeader("fr;q=0.5, en-GB, en;q=0.9, de;q=0");
        Assert.That(locales.Select(l => l.Value), Is.EqualTo(new[] { "en-gb", "en", "fr" }));
    }

    [TestCase("*")]
    [TestCase("../../etc")]
    [TestCase("en/../..")]
    [TestCase("en\\x")]
    [TestCase("")]
    public void ParseLanguageHeader_drops_wildcards_and_malformed_tags(string header) =>
        Assert.That(LocaleName.ParseLanguageHeader(header), Is.Empty);
}

[TestFixture]
public class LocalizrTests
{
    private sealed class LanguageAware(string language) : ILanguageAware
    {
        public string Language { get; set; } = language;
    }

    [Test]
    public void BestMatches_returns_exact_then_partial_then_unlocalized()
    {
        var input = new[] { "", "de-DE", "en-GB", "en", "en-", "en-US" }.Select(l => new LanguageAware(l));
        var matches = input.BestMatches(new LocaleName("en-GB")).Select(m => m.Language);
        Assert.That(matches, Is.EqualTo(new[] { "en-GB", "en", "" }));
    }

    [Test]
    public void Description_localized_to_first_matching_en()
    {
        var descriptions = ConfigFiles.Parse("ElementLocalizationDescription").LocalizedTo("en-US").Descriptions;
        Assert.That(descriptions.Single().Text, Is.EqualTo("This element would be used."));
    }

    [Test]
    public void Description_localized_to_first_unlocalized_when_nothing_matches()
    {
        var descriptions = ConfigFiles.Parse("ElementLocalizationDescription").LocalizedTo("fr-FR").Descriptions;
        Assert.That(descriptions.Single().Text, Does.StartWith("This element is unlocalized"));
    }

    [Test]
    public void LocalizedTo_keeps_one_element_per_collection()
    {
        string[] languages = ["en-GB", "en-US", "de-DE", "en", ""];
        var widget = new Widget();
        foreach (var lang in languages)
        {
            widget.Descriptions.Add(new Description { Language = lang, Text = lang });
            widget.Names.Add(new Name { Language = lang, Value = lang });
            widget.Icons.Add(new Icon { Language = lang, Src = lang });
            widget.Preferences.Add(new Preference { Language = lang, Name = lang });
            widget.Features.Add(new FeatureRequest { Language = lang, Name = lang });
            widget.Licenses.Add(new License { Language = lang, Contents = lang });
            widget.Contents.Add(new Content { Language = lang, Src = lang });
        }

        var localized = widget.LocalizedTo("en-GB");

        Assert.Multiple(() =>
        {
            Assert.That(localized.Descriptions.Single().Language, Is.EqualTo("en-GB"));
            Assert.That(localized.Names.Single().Language, Is.EqualTo("en-GB"));
            Assert.That(localized.Icons.Single().Language, Is.EqualTo("en-GB"));
            Assert.That(localized.Preferences.Single().Language, Is.EqualTo("en-GB"));
            Assert.That(localized.Features.Single().Language, Is.EqualTo("en-GB"));
            Assert.That(localized.Licenses.Single().Language, Is.EqualTo("en-GB"));
            Assert.That(localized.Contents.Single().Language, Is.EqualTo("en-GB"));
        });
    }

    [Test]
    public void LocalizedTo_copies_non_localized_content()
    {
        var widget = new Widget
        {
            Author = new Author { HRef = "href", Email = "email", Contents = "Contents" },
            DefaultLocale = "cn",
            Height = 200,
            Width = 300,
            WidgetId = "http://example/widget",
            Version = "1.0",
            ViewModes = { "fullscreen" },
        };
        widget.AccessRequests.Add(new AccessRequest { Origin = "http://example.com", Subdomains = true });

        var localized = widget.LocalizedTo("en-GB");

        Assert.Multiple(() =>
        {
            Assert.That(localized.Author, Is.SameAs(widget.Author));
            Assert.That(localized.DefaultLocale, Is.EqualTo("cn"));
            Assert.That(localized.Height, Is.EqualTo(200));
            Assert.That(localized.Width, Is.EqualTo(300));
            Assert.That(localized.Version, Is.EqualTo("1.0"));
            Assert.That(localized.WidgetId, Is.EqualTo("http://example/widget"));
            Assert.That(localized.ViewModes, Is.EqualTo(new[] { "fullscreen" }));
            Assert.That(localized.AccessRequests.Single().Origin, Is.EqualTo("http://example.com"));
        });
    }
}

[TestFixture]
public class FolderLocalizationTests
{
    private string root = null!;

    [SetUp]
    public void SetUp()
    {
        root = TestPackages.TempDirectory();
        Directory.CreateDirectory(Path.Combine(root, "widget", "locales", "en-gb"));
        File.WriteAllText(Path.Combine(root, "widget", "index.html"), "default");
        File.WriteAllText(Path.Combine(root, "widget", "locales", "en-gb", "index.html"), "british");
        File.WriteAllText(Path.Combine(root, "secret.txt"), "secret");
    }

    [TearDown]
    public void TearDown() => TestPackages.DeleteDirectory(root);

    private string WidgetRoot => Path.Combine(root, "widget");

    [Test]
    public void Picks_the_localized_copy() =>
        Assert.That(File.ReadAllText(Localizr.ResolveFile(WidgetRoot, "index.html", [new LocaleName("en-GB")])!), Is.EqualTo("british"));

    [Test]
    public void Falls_back_to_the_unlocalized_file() =>
        Assert.That(File.ReadAllText(Localizr.ResolveFile(WidgetRoot, "index.html", [new LocaleName("fr")])!), Is.EqualTo("default"));

    [Test]
    public void Returns_null_for_a_missing_file() =>
        Assert.That(Localizr.ResolveFile(WidgetRoot, "missing.html", []), Is.Null);

    [TestCase("../secret.txt")]
    [TestCase("..\\secret.txt")]
    public void Refuses_paths_outside_the_widget(string path) =>
        Assert.That(Localizr.ResolveFile(WidgetRoot, path, []), Is.Null);

    [Test]
    public void Ignores_locales_that_would_escape_the_locales_folder()
    {
        // A LocaleName built directly (not from a header) is not validated, so ResolveFile must check it.
        File.WriteAllText(Path.Combine(root, "widget", "locales", "index.html"), "wrong");
        var resolved = Localizr.ResolveFile(WidgetRoot, "secret.txt", [new LocaleName("..")]);
        Assert.That(resolved, Is.Null);
    }
}
