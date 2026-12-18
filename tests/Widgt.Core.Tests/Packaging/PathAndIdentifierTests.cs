// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Deployment;
using Widgt.Core.Packaging;

namespace Widgt.Core.Tests.Packaging;

[TestFixture]
public class PathGuardTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "widgt-root");

    [TestCase("index.html")]
    [TestCase("scripts/app.js")]
    [TestCase("scripts\\app.js")]
    [TestCase("/index.html")]
    [TestCase("a/../index.html")]
    [TestCase("\\\\server\\share\\file")] // leading separators are stripped, so this stays inside the root
    public void Accepts_paths_inside_the_root(string path)
    {
        Assert.That(PathGuard.TryResolve(Root, path, out var full), Is.True);
        Assert.That(PathGuard.IsWithin(Root, full), Is.True);
    }

    [TestCase("../outside.txt")]
    [TestCase("..\\outside.txt")]
    [TestCase("a/../../outside.txt")]
    [TestCase("C:/Windows/win.ini")]
    [TestCase("C:\\Windows\\win.ini")]
    [TestCase("index.html:secret")]
    [TestCase("index\0.html")]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    [TestCase(".")]
    [TestCase("..")]
    public void Refuses_paths_that_escape_or_are_not_files(string? path) =>
        Assert.That(PathGuard.TryResolve(Root, path, out _), Is.False);

    [Test]
    public void A_sibling_directory_with_the_same_prefix_is_not_within() =>
        Assert.That(PathGuard.IsWithin(Root, Root + "-evil" + Path.DirectorySeparatorChar + "x"), Is.False);
}

[TestFixture]
public class WidgetIdentifierTests
{
    [TestCase("http://example.com/widgets/HelloWorld", "example-com-widgets-helloworld")]
    [TestCase("https://www.opera.com/widgets/bubbles", "www-opera-com-widgets-bubbles")]
    [TestCase("http://locales/testing", "locales-testing")]
    [TestCase("urn:uuid:6e8bc430-9c3a-11d9-9669-0800200c9a66", "urn-uuid-6e8bc430-9c3a-11d9-9669-0800200c9a66")]
    [TestCase("file:///C:/Users", "c-users")]
    [TestCase("http://con", "con-widget")]
    public void CreateSlug_produces_a_safe_name(string id, string expected)
    {
        var slug = WidgetIdentifier.CreateSlug(id);
        Assert.That(slug, Is.EqualTo(expected));
        Assert.That(WidgetStore.IsValidSlug(slug), Is.True);
    }

    [Test]
    public void CreateSlug_truncates_long_ids_and_keeps_them_distinct()
    {
        var a = WidgetIdentifier.CreateSlug("http://example.com/" + new string('a', 200) + "/one");
        var b = WidgetIdentifier.CreateSlug("http://example.com/" + new string('a', 200) + "/two");

        Assert.Multiple(() =>
        {
            Assert.That(a, Has.Length.LessThanOrEqualTo(WidgetIdentifier.MaxSlugLength));
            Assert.That(a, Is.Not.EqualTo(b));
            Assert.That(WidgetStore.IsValidSlug(a), Is.True);
        });
    }

    [Test]
    public void CreateSlug_never_returns_an_empty_name() =>
        Assert.That(WidgetStore.IsValidSlug(WidgetIdentifier.CreateSlug("http://...")), Is.True);

    [TestCase("http://example.com/w")]
    [TestCase("urn:example:widget")]
    public void Validate_accepts_absolute_iris(string id) => Assert.That(WidgetIdentifier.Validate(id), Is.Empty);

    [TestCase("")]
    [TestCase("not a uri")]
    [TestCase("/")]
    [TestCase("relative/path")]
    [TestCase("C:/Users")]
    [TestCase("C:\\Windows")]
    [TestCase("\\\\server\\share")]
    [TestCase("http://example.com/\u0001")]
    public void Validate_rejects_unusable_ids(string id) => Assert.That(WidgetIdentifier.Validate(id), Is.Not.Empty);
}
