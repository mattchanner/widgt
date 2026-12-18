// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Model;
using Widgt.Core.Packaging;
using Widgt.Tests;

namespace Widgt.Core.Tests.Packaging;

public sealed class WidgetValidatorTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();

    public WidgetValidatorTests() => File.WriteAllText(Path.Combine(root, "index.html"), TestPackages.Html);

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private Widget WidgetWithAccess(params string[] origins)
    {
        var widget = new Widget { WidgetId = "http://example.org/w" };
        widget.Contents.Add(new Content { Widget = widget, Src = "index.html" });
        foreach (var origin in origins)
            widget.AccessRequests.Add(new AccessRequest { Widget = widget, Origin = origin });
        return widget;
    }

    [Fact]
    public void Warns_about_an_access_origin_that_is_not_an_origin()
    {
        var report = WidgetValidator.Validate(WidgetWithAccess("example.com"), root);

        Assert.True(report.IsValid);
        Assert.Contains(
            "<access origin=\"example.com\"> is not an origin (scheme://host[:port]) and is ignored.",
            report.Warnings
        );
    }

    [Theory]
    [InlineData("https://api.example.com")]
    [InlineData("*")]
    public void Accepts_usable_access_origins(string origin)
    {
        Assert.Empty(WidgetValidator.Validate(WidgetWithAccess(origin), root).Warnings);
    }
}
