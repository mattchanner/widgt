// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;
using Widgt.Core.Packaging;
using Widgt.Tests;

namespace Widgt.Core.Tests.Packaging;

public sealed class WidgetPackageWriterTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private string Source(params (string Path, string Text)[] files)
    {
        var source = Path.Combine(root, "src");
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(source, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        return source;
    }

    private static async Task<byte[]> PackAsync(string source)
    {
        using var buffer = new MemoryStream();
        await WidgetPackageWriter.WriteAsync(source, buffer, TestContext.Current.CancellationToken);
        return buffer.ToArray();
    }

    [Fact]
    public async Task Writes_the_same_bytes_twice()
    {
        var source = Source(("config.xml", TestPackages.Manifest("http://e/same")), ("index.html", "<p>hi</p>"));
        var first = await PackAsync(source);

        File.SetLastWriteTimeUtc(Path.Combine(source, "index.html"), DateTime.UtcNow.AddDays(-3));
        var second = await PackAsync(source);

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Sorts_entries_and_uses_forward_slashes()
    {
        var source = Source(
            ("index.html", "i"),
            ("config.xml", TestPackages.Manifest("http://e/sorted")),
            (Path.Combine("locales", "fr", "index.html"), "f"),
            (Path.Combine("b dir", "ü.js"), "u")
        );

        using var zip = new ZipArchive(new MemoryStream(await PackAsync(source)));

        string[] expected = ["b dir/ü.js", "config.xml", "index.html", "locales/fr/index.html"];
        Assert.Equal(expected, zip.Entries.Select(e => e.FullName));
        Assert.Equal(expected, WidgetPackageWriter.EntryNames(source));
        Assert.All(zip.Entries, e =>
            Assert.Equal(WidgetPackageWriter.EntryTimestamp, e.LastWriteTime.ToUniversalTime())
        );
    }

    [Fact]
    public async Task Skips_hidden_files_and_build_json()
    {
        var source = Source(
            ("config.xml", TestPackages.Manifest("http://e/hidden")),
            ("index.html", "i"),
            (".DS_Store", "x"),
            (Path.Combine(".git", "HEAD"), "ref"),
            (Path.Combine("js", ".eslintrc"), "{}"),
            ("build.json", "{}")
        );

        Assert.Equal(["config.xml", "index.html"], WidgetPackageWriter.EntryNames(source));
        using var zip = new ZipArchive(new MemoryStream(await PackAsync(source)));
        Assert.Equal(["config.xml", "index.html"], zip.Entries.Select(e => e.FullName));
    }

    [Fact]
    public async Task Packs_that_the_server_accepts()
    {
        var source = Source(("config.xml", TestPackages.Manifest("http://e/accepted")), ("index.html", "<p>ok</p>"));
        var package = Path.Combine(root, "accepted.wgt");
        await File.WriteAllBytesAsync(package, await PackAsync(source), TestContext.Current.CancellationToken);

        var widget = WidgetPackage.ReadManifest(package, new PackageLimits());

        Assert.Equal("http://e/accepted", widget.WidgetId);
    }

    [Fact]
    public async Task Matches_the_committed_sample()
    {
        var bytes = await PackAsync(Path.Combine(Repository.Root(), "samples", "widgets", "src", "life"));

        Assert.Equal(
            await File.ReadAllBytesAsync(Repository.Sample("life"), TestContext.Current.CancellationToken),
            bytes
        );
    }
}
