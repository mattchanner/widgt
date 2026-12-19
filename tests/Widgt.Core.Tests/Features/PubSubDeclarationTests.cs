// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Features;
using Widgt.Core.Model;
using Widgt.Core.Packaging;
using Widgt.Tests;

namespace Widgt.Core.Tests.Features;

public sealed class PubSubDeclarationTests
{
    private static Widget WithPubSub(params (string Name, string Value)[] parameters)
    {
        var widget = new Widget { WidgetId = "http://example.org/w" };
        widget.Contents.Add(new Content { Widget = widget, Src = "index.html" });
        var feature = new FeatureRequest { Widget = widget, Name = PubSubDeclaration.FeatureName };
        foreach (var (name, value) in parameters)
            feature.Parameters.Add(
                new FeatureParameter
                {
                    Feature = feature,
                    Name = name,
                    Value = value,
                }
            );
        widget.Features.Add(feature);
        return widget;
    }

    [Fact]
    public void A_widget_without_the_feature_has_no_declaration()
    {
        Assert.Null(PubSubDeclaration.From(new Widget { WidgetId = "http://example.org/w" }));
    }

    [Fact]
    public void Undeclared_widgets_are_unrestricted()
    {
        var declaration = PubSubDeclaration.From(WithPubSub());

        Assert.NotNull(declaration);
        Assert.False(declaration.Restricted);
        Assert.Empty(declaration.Publishes);
        Assert.Empty(declaration.Subscribes);
        Assert.True(declaration.CanPublish("anything"));
        Assert.True(declaration.CanSubscribe("*"));
    }

    [Fact]
    public void Declared_widgets_are_restricted_both_ways()
    {
        var declaration = PubSubDeclaration.From(WithPubSub(("publishes", "x")))!;

        Assert.True(declaration.Restricted);
        Assert.True(declaration.CanPublish("x"));
        Assert.False(declaration.CanPublish("y"));
        Assert.False(declaration.CanSubscribe("x"));
    }

    [Fact]
    public void Values_are_space_separated_and_params_add_up()
    {
        var declaration = PubSubDeclaration.From(
            WithPubSub(
                ("publishes", "life.state"),
                ("subscribes", "life.command  host.theme\n"),
                ("subscribes", "extra"),
                ("other", "ignored")
            )
        )!;

        Assert.Equal(["life.state"], declaration.Publishes);
        Assert.Equal(["life.command", "host.theme", "extra"], declaration.Subscribes);
    }

    [Fact]
    public void Prefix_patterns_match_on_the_dot()
    {
        var declaration = PubSubDeclaration.From(WithPubSub(("subscribes", "life.*")))!;

        Assert.True(declaration.CanSubscribe("life.state"));
        Assert.True(declaration.CanSubscribe("life.a.b"));
        Assert.False(declaration.CanSubscribe("lifestyle"));
        Assert.False(declaration.CanSubscribe("life"));
        Assert.False(declaration.CanSubscribe("*"));
    }

    [Fact]
    public void Subscribing_to_a_prefix_needs_that_prefix_or_star_declared()
    {
        var declaration = PubSubDeclaration.From(WithPubSub(("subscribes", "life.*")))!;

        Assert.True(declaration.CanSubscribe("life.*"));
        Assert.False(declaration.CanSubscribe("other.*"));
    }

    [Fact]
    public void Star_matches_everything()
    {
        var declaration = PubSubDeclaration.From(WithPubSub(("publishes", "*"), ("subscribes", "*")))!;

        Assert.True(declaration.CanPublish("a.b"));
        Assert.True(declaration.CanSubscribe("*"));
        Assert.True(declaration.CanSubscribe("a.*"));
    }

    [Theory]
    [InlineData("**")]
    [InlineData(".*")]
    [InlineData("life.*.x")]
    [InlineData("li*fe")]
    [InlineData("life*")]
    public void Invalid_patterns_are_ignored_and_warned(string pattern)
    {
        Assert.False(PubSubDeclaration.IsValidPattern(pattern));
        var widget = WithPubSub(("publishes", pattern + " ok"));
        var declaration = PubSubDeclaration.From(widget)!;

        Assert.Equal(["ok"], declaration.Publishes);
        Assert.False(declaration.CanPublish("life.x"));

        var root = TestPackages.TempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(root, "index.html"), TestPackages.Html);
            Assert.Contains(
                $"The pub/sub pattern \"{pattern}\" in <param name=\"publishes\"> is not a topic, \"prefix.*\" or \"*\", and is ignored.",
                WidgetValidator.Validate(widget, root).Warnings
            );
        }
        finally
        {
            TestPackages.DeleteDirectory(root);
        }
    }

    [Theory]
    [InlineData("*")]
    [InlineData("life.*")]
    [InlineData("life.state")]
    [InlineData("a")]
    public void Valid_patterns(string pattern)
    {
        Assert.True(PubSubDeclaration.IsValidPattern(pattern));
    }
}
