// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Deployment;
using Widgt.Core.Packaging;

namespace Widgt.Core.Tests.Packaging;

public class PathGuardTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "widgt-root");

    [Theory]
    [InlineData("index.html")]
    [InlineData("scripts/app.js")]
    [InlineData("scripts\\app.js")]
    [InlineData("/index.html")]
    [InlineData("a/../index.html")]
    [InlineData("\\\\server\\share\\file")] // leading separators are stripped, so this stays inside the root
    public void Accepts_paths_inside_the_root(string path)
    {
        Assert.True(PathGuard.TryResolve(Root, path, out var full));
        Assert.True(PathGuard.IsWithin(Root, full));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("..\\outside.txt")]
    [InlineData("a/../../outside.txt")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("index.html:secret")]
    [InlineData("index\0.html")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData(".")]
    [InlineData("..")]
    public void Refuses_paths_that_escape_or_are_not_files(string? path) =>
        Assert.False(PathGuard.TryResolve(Root, path, out _));

    [Fact]
    public void A_sibling_directory_with_the_same_prefix_is_not_within() =>
        Assert.False(PathGuard.IsWithin(Root, Root + "-evil" + Path.DirectorySeparatorChar + "x"));
}

public class WidgetIdentifierTests
{
    [Theory]
    [InlineData("http://example.com/widgets/HelloWorld", "example-com-widgets-helloworld")]
    [InlineData("https://www.opera.com/widgets/bubbles", "www-opera-com-widgets-bubbles")]
    [InlineData("http://locales/testing", "locales-testing")]
    [InlineData("urn:uuid:6e8bc430-9c3a-11d9-9669-0800200c9a66", "urn-uuid-6e8bc430-9c3a-11d9-9669-0800200c9a66")]
    [InlineData("file:///C:/Users", "c-users")]
    [InlineData("http://con", "con-widget")]
    public void CreateSlug_produces_a_safe_name(string id, string expected)
    {
        var slug = WidgetIdentifier.CreateSlug(id);
        Assert.Equal(expected, slug);
        Assert.True(WidgetStore.IsValidSlug(slug));
    }

    [Fact]
    public void CreateSlug_truncates_long_ids_and_keeps_them_distinct()
    {
        var a = WidgetIdentifier.CreateSlug("http://example.com/" + new string('a', 200) + "/one");
        var b = WidgetIdentifier.CreateSlug("http://example.com/" + new string('a', 200) + "/two");

        Assert.True(a.Length <= WidgetIdentifier.MaxSlugLength);
        Assert.NotEqual(b, a);
        Assert.True(WidgetStore.IsValidSlug(a));
    }

    [Fact]
    public void CreateSlug_never_returns_an_empty_name() =>
        Assert.True(WidgetStore.IsValidSlug(WidgetIdentifier.CreateSlug("http://...")));

    [Theory]
    [InlineData("http://example.com/w")]
    [InlineData("urn:example:widget")]
    public void Validate_accepts_absolute_iris(string id) => Assert.Empty(WidgetIdentifier.Validate(id));

    [Theory]
    [InlineData("")]
    [InlineData("not a uri")]
    [InlineData("/")]
    [InlineData("relative/path")]
    [InlineData("C:/Users")]
    [InlineData("C:\\Windows")]
    [InlineData("\\\\server\\share")]
    [InlineData("http://example.com/\u0001")]
    public void Validate_rejects_unusable_ids(string id) => Assert.NotEmpty(WidgetIdentifier.Validate(id));
}
