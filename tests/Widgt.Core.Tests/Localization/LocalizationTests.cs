// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Localization;
using Widgt.Core.Model;
using Widgt.Core.Tests.Packaging;
using Widgt.Tests;

namespace Widgt.Core.Tests.Localization;

public class LocaleNameTests
{
    [Fact]
    public void It_throws_for_a_null_locale() => Assert.Throws<ArgumentNullException>(() => new LocaleName(null!));

    [Fact]
    public void It_throws_for_an_empty_locale() => Assert.Throws<ArgumentException>(() => new LocaleName(string.Empty));

    [Fact]
    public void It_lower_cases_and_normalises_the_delimiter() =>
        Assert.Equal("en-gb", new LocaleName("en_GB").ToString());

    [Fact]
    public void It_has_structural_equality() => Assert.Equal(new LocaleName("en-gb"), new LocaleName("en-GB"));

    [Fact]
    public void It_is_not_equal_to_a_different_locale() =>
        Assert.NotEqual(new LocaleName("de-DE"), new LocaleName("en-GB"));

    [Fact]
    public void It_partially_matches_a_bare_language() => Assert.True(new LocaleName("en-GB").PartiallyMatches("en"));

    [Theory]
    [InlineData("en-")]
    [InlineData("en-GB")]
    [InlineData("e")]
    public void It_does_not_partially_match(string other) =>
        Assert.False(new LocaleName("en-GB").PartiallyMatches(other));

    [Fact]
    public void Equality_operators_work()
    {
        Assert.True(new LocaleName("en-GB") == new LocaleName("en-GB"));
        Assert.False(new LocaleName("en-GB") == new LocaleName("en-US"));
        Assert.False(new LocaleName("en-GB") == null);
        Assert.False(null == new LocaleName("en"));
        Assert.True(new LocaleName("en-GB") != new LocaleName("en"));
    }

    [Fact]
    public void ParseLanguageHeader_orders_by_quality_and_keeps_every_language()
    {
        // The old parser cut the header at the first ';', silently dropping "fr" here.
        var locales = LocaleName.ParseLanguageHeader("fr;q=0.5, en-GB, en;q=0.9, de;q=0");
        Assert.Equal(new[] { "en-gb", "en", "fr" }, locales.Select(l => l.Value));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("../../etc")]
    [InlineData("en/../..")]
    [InlineData("en\\x")]
    [InlineData("")]
    public void ParseLanguageHeader_drops_wildcards_and_malformed_tags(string header) =>
        Assert.Empty(LocaleName.ParseLanguageHeader(header));
}

public class LocalizrTests
{
    private sealed class LanguageAware(string language) : ILanguageAware
    {
        public string Language { get; set; } = language;
    }

    [Fact]
    public void BestMatches_returns_exact_then_partial_then_unlocalized()
    {
        var input = new[] { "", "de-DE", "en-GB", "en", "en-", "en-US" }.Select(l => new LanguageAware(l));
        var matches = input.BestMatches(new LocaleName("en-GB")).Select(m => m.Language);
        Assert.Equal(new[] { "en-GB", "en", "" }, matches);
    }

    [Fact]
    public void Description_localized_to_first_matching_en()
    {
        var descriptions = ConfigFiles.Parse("ElementLocalizationDescription").LocalizedTo("en-US").Descriptions;
        Assert.Equal("This element would be used.", descriptions.Single().Text);
    }

    [Fact]
    public void Description_localized_to_first_unlocalized_when_nothing_matches()
    {
        var descriptions = ConfigFiles.Parse("ElementLocalizationDescription").LocalizedTo("fr-FR").Descriptions;
        Assert.StartsWith("This element is unlocalized", descriptions.Single().Text);
    }

    [Fact]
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

        Assert.Equal("en-GB", localized.Descriptions.Single().Language);
        Assert.Equal("en-GB", localized.Names.Single().Language);
        Assert.Equal("en-GB", localized.Icons.Single().Language);
        Assert.Equal("en-GB", localized.Preferences.Single().Language);
        Assert.Equal("en-GB", localized.Features.Single().Language);
        Assert.Equal("en-GB", localized.Licenses.Single().Language);
        Assert.Equal("en-GB", localized.Contents.Single().Language);
    }

    [Fact]
    public void LocalizedTo_copies_non_localized_content()
    {
        var widget = new Widget
        {
            Author = new Author
            {
                HRef = "href",
                Email = "email",
                Contents = "Contents",
            },
            DefaultLocale = "cn",
            Height = 200,
            Width = 300,
            WidgetId = "http://example/widget",
            Version = "1.0",
            ViewModes = { "fullscreen" },
        };
        widget.AccessRequests.Add(new AccessRequest { Origin = "http://example.com", Subdomains = true });

        var localized = widget.LocalizedTo("en-GB");

        Assert.Same(widget.Author, localized.Author);
        Assert.Equal("cn", localized.DefaultLocale);
        Assert.Equal(200, localized.Height);
        Assert.Equal(300, localized.Width);
        Assert.Equal("1.0", localized.Version);
        Assert.Equal("http://example/widget", localized.WidgetId);
        Assert.Equal(new[] { "fullscreen" }, localized.ViewModes);
        Assert.Equal("http://example.com", localized.AccessRequests.Single().Origin);
    }
}

public class FolderLocalizationTests : IDisposable
{
    private string root = null!;

    public FolderLocalizationTests()
    {
        root = TestPackages.TempDirectory();
        Directory.CreateDirectory(Path.Combine(root, "widget", "locales", "en-gb"));
        File.WriteAllText(Path.Combine(root, "widget", "index.html"), "default");
        File.WriteAllText(Path.Combine(root, "widget", "locales", "en-gb", "index.html"), "british");
        File.WriteAllText(Path.Combine(root, "secret.txt"), "secret");
    }

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private string WidgetRoot => Path.Combine(root, "widget");

    [Fact]
    public void Picks_the_localized_copy() =>
        Assert.Equal(
            "british",
            File.ReadAllText(Localizr.ResolveFile(WidgetRoot, "index.html", [new LocaleName("en-GB")])!)
        );

    [Fact]
    public void Falls_back_to_the_unlocalized_file() =>
        Assert.Equal(
            "default",
            File.ReadAllText(Localizr.ResolveFile(WidgetRoot, "index.html", [new LocaleName("fr")])!)
        );

    [Fact]
    public void Returns_null_for_a_missing_file() => Assert.Null(Localizr.ResolveFile(WidgetRoot, "missing.html", []));

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("..\\secret.txt")]
    public void Refuses_paths_outside_the_widget(string path) =>
        Assert.Null(Localizr.ResolveFile(WidgetRoot, path, []));

    [Fact]
    public void Ignores_locales_that_would_escape_the_locales_folder()
    {
        // A LocaleName built directly (not from a header) is not validated, so ResolveFile must check it.
        File.WriteAllText(Path.Combine(root, "widget", "locales", "index.html"), "wrong");
        var resolved = Localizr.ResolveFile(WidgetRoot, "secret.txt", [new LocaleName("..")]);
        Assert.Null(resolved);
    }
}
