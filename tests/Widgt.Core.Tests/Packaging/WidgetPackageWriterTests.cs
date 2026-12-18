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

    /// <summary>Each central directory entry's "made by" system (0 is MS-DOS) and external attributes.</summary>
    private static List<(byte System, uint Attributes)> CentralDirectory(byte[] zip)
    {
        var end = zip.Length - 22;
        while (BitConverter.ToUInt32(zip, end) != 0x06054b50)
            end--;
        var count = BitConverter.ToUInt16(zip, end + 10);
        var at = (int)BitConverter.ToUInt32(zip, end + 16);
        var entries = new List<(byte, uint)>();
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(0x02014b50u, BitConverter.ToUInt32(zip, at));
            entries.Add((zip[at + 5], BitConverter.ToUInt32(zip, at + 38)));
            at +=
                46
                + BitConverter.ToUInt16(zip, at + 28)
                + BitConverter.ToUInt16(zip, at + 30)
                + BitConverter.ToUInt16(zip, at + 32);
        }
        return entries;
    }

    [Fact]
    public async Task Packages_record_no_platform_details()
    {
        // .NET on Linux records Unix as the system and the file's permissions; on Windows, neither. The bytes must match.
        using var output = new MemoryStream();
        await WidgetPackageWriter.WriteAsync(
            Path.Combine(Repository.Root(), "samples", "widgets", "src", "life"),
            output
        );

        Assert.All(CentralDirectory(output.ToArray()), e => Assert.Equal(((byte)0, 0u), e));
    }

    [Fact]
    public void Platform_details_are_cleared()
    {
        using var buffer = new MemoryStream();
        using (
            var zip = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Create, true)
        )
        {
            zip.CreateEntry("a.txt").ExternalAttributes = unchecked((int)0x81A40000); // -rw-r--r--, as Linux writes it
            zip.CreateEntry("b/c.txt").ExternalAttributes = unchecked((int)0x81A40000);
        }
        var bytes = buffer.ToArray();
        foreach (var offset in CentralDirectoryOffsets(bytes))
            bytes[offset + 5] = 3; // made by Unix

        WidgetPackageWriter.ClearPlatformDetails(bytes);

        Assert.All(CentralDirectory(bytes), e => Assert.Equal(((byte)0, 0u), e));
        using var reread = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        Assert.Equal(["a.txt", "b/c.txt"], reread.Entries.Select(e => e.FullName));
    }

    private static IEnumerable<int> CentralDirectoryOffsets(byte[] zip)
    {
        for (var i = 0; i + 4 <= zip.Length; i++)
            if (BitConverter.ToUInt32(zip, i) == 0x02014b50)
                yield return i;
    }
}
