// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Model;
using Widgt.Core.Storage;

namespace Widgt.Tests;

/// <summary>
/// What every <see cref="IWidgetRepository"/> must do. Each store runs these by deriving from this class and
/// giving a fresh, empty repository per test.
/// </summary>
public abstract class WidgetRepositoryContract
{
    /// <summary>A new, empty repository.</summary>
    protected abstract Task<IWidgetRepository> CreateAsync();

    internal static Widget Sample(string slug = "e-w", string id = "http://example.org/w") =>
        new()
        {
            WidgetId = id,
            Slug = slug,
            Version = "1.2",
            Height = 200,
            Width = 300,
            ViewModes = ["windowed", "floating"],
            DefaultLocale = "en",
            Revision = "20260101T000000000Z",
            DeployedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, 678, TimeSpan.Zero),
            Author = new Author
            {
                HRef = "http://example.org",
                Email = "a@example.org",
                Contents = "Ann",
            },
            Names = [new Name { Value = "Widget", Short = "W" }, new Name { Value = "Widget FR", Language = "fr" }],
            Descriptions = [new Description { Text = "Does things" }],
            Icons = [new Icon { Src = "icon.png" }],
            Contents =
            [
                new Content
                {
                    Src = "index.html",
                    Type = "text/html",
                    Encoding = "UTF-8",
                },
            ],
            Preferences =
            [
                new Preference
                {
                    Name = "colour",
                    Value = "red",
                    Readonly = true,
                },
                new Preference { Name = "size", Value = "big" },
            ],
            Features =
            [
                new FeatureRequest
                {
                    Name = "http://widgt.org/pubsub",
                    Required = false,
                    Parameters = [new FeatureParameter { Name = "topic", Value = "a.b" }],
                },
            ],
            Licenses = [new License { HRef = "http://example.org/l", Contents = "MIT" }],
            AccessRequests = [new AccessRequest { Origin = "https://api.example.org", Subdomains = true }],
        };

    [Fact]
    public async Task A_widget_round_trips_with_its_whole_manifest()
    {
        var repository = await CreateAsync();

        await repository.UpsertAsync(Sample());
        var found = await repository.FindBySlugAsync("e-w");

        Assert.NotNull(found);
        Assert.Equal("http://example.org/w", found.WidgetId);
        Assert.Equal("1.2", found.Version);
        Assert.Equal(200, found.Height);
        Assert.Equal(300, found.Width);
        Assert.Equal(["windowed", "floating"], found.ViewModes);
        Assert.Equal("en", found.DefaultLocale);
        Assert.Equal("20260101T000000000Z", found.Revision);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, 678, TimeSpan.Zero), found.DeployedAt);
        Assert.Equal("Ann", found.Author?.Contents);
        Assert.Equal(["Widget", "Widget FR"], found.Names.Select(n => n.Value));
        Assert.Equal("fr", found.Names[1].Language);
        Assert.Equal("Does things", Assert.Single(found.Descriptions).Text);
        Assert.Equal("icon.png", Assert.Single(found.Icons).Src);
        Assert.Equal("index.html", Assert.Single(found.Contents).Src);
        Assert.Equal(["colour", "size"], found.Preferences.Select(p => p.Name));
        Assert.True(found.Preferences[0].Readonly);
        var feature = Assert.Single(found.Features);
        Assert.False(feature.Required);
        Assert.Equal("a.b", Assert.Single(feature.Parameters).Value);
        Assert.Equal("MIT", Assert.Single(found.Licenses).Contents);
        Assert.True(Assert.Single(found.AccessRequests).Subdomains);
    }

    [Fact]
    public async Task Upserting_the_same_slug_replaces_the_widget()
    {
        var repository = await CreateAsync();
        await repository.UpsertAsync(Sample());

        var second = Sample();
        second.Version = "2.0";
        second.Names = [new Name { Value = "Renamed" }];
        await repository.UpsertAsync(second);

        var found = await repository.FindBySlugAsync("e-w");
        Assert.Equal("2.0", found?.Version);
        Assert.Equal("Renamed", Assert.Single(found!.Names).Value);
        Assert.Single(await repository.GetAllAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Simultaneous_upserts_of_one_slug_all_succeed(bool exists)
    {
        var repository = await CreateAsync();
        if (exists)
            await repository.UpsertAsync(Sample());

        // Two instances saving the same widget at once: neither save may fail, and one of them wins whole.
        var saves = Enumerable
            .Range(0, 4)
            .Select(i =>
            {
                var widget = Sample();
                widget.Version = "v" + i;
                return Task.Run(() => repository.UpsertAsync(widget));
            })
            .ToArray();
        await Task.WhenAll(saves);

        var all = await repository.GetAllAsync();
        var winner = Assert.Single(all);
        Assert.StartsWith("v", winner.Version);
        Assert.Equal(2, winner.Names.Count);
    }

    [Fact]
    public async Task Get_all_returns_every_widget()
    {
        var repository = await CreateAsync();
        await repository.UpsertAsync(Sample("e-a", "http://example.org/a"));
        await repository.UpsertAsync(Sample("e-b", "http://example.org/b"));

        var all = await repository.GetAllAsync();

        Assert.Equal(["e-a", "e-b"], all.Select(w => w.Slug).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_missing_slug_is_null()
    {
        var repository = await CreateAsync();

        Assert.Null(await repository.FindBySlugAsync("nope"));
    }

    [Fact]
    public async Task Slugs_are_case_sensitive()
    {
        var repository = await CreateAsync();
        await repository.UpsertAsync(Sample("e-w"));

        Assert.Null(await repository.FindBySlugAsync("E-W"));
    }

    [Fact]
    public async Task Delete_removes_the_widget_once()
    {
        var repository = await CreateAsync();
        await repository.UpsertAsync(Sample());

        Assert.True(await repository.DeleteAsync("e-w"));
        Assert.False(await repository.DeleteAsync("e-w"));
        Assert.Null(await repository.FindBySlugAsync("e-w"));
    }
}
