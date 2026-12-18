// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;
using Widgt.Core.Packaging;
using Widgt.Tests;

namespace Widgt.Core.Tests.Packaging;

public class WidgetPackageTests : IDisposable
{
    private string root = null!;
    private string target = null!;

    public WidgetPackageTests()
    {
        root = TestPackages.TempDirectory();
        target = Path.Combine(root, "target");
    }

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private async Task<string> Save(Stream package)
    {
        var file = Path.Combine(root, Guid.NewGuid().ToString("N") + ".wgt");
        await WidgetPackage.BufferAsync(package, file, new PackageLimits(), CancellationToken.None);
        return file;
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("sub/../../evil.txt")]
    public async Task Extract_rejects_entries_that_escape_the_target(string entryName)
    {
        var file = await Save(
            TestPackages.Create(
                new Dictionary<string, string>
                {
                    ["config.xml"] = TestPackages.Manifest("http://e/w"),
                    [entryName] = "pwned",
                }
            )
        );

        await Assert.ThrowsAnyAsync<WidgetPackageException>(() =>
            WidgetPackage.ExtractAsync(file, target, new PackageLimits(), CancellationToken.None)
        );
        Assert.False(File.Exists(Path.Combine(root, "evil.txt")));
    }

    [Fact]
    public async Task Extract_unpacks_sub_directories()
    {
        var file = await Save(
            TestPackages.Create(
                new Dictionary<string, string>
                {
                    ["config.xml"] = TestPackages.Manifest("http://e/w"),
                    ["scripts/"] = "",
                    ["scripts/app.js"] = "js",
                }
            )
        );

        await WidgetPackage.ExtractAsync(file, target, new PackageLimits(), CancellationToken.None);

        Assert.Equal("js", File.ReadAllText(Path.Combine(target, "scripts", "app.js")));
    }

    [Fact]
    public async Task Extract_enforces_the_entry_limit()
    {
        var entries = Enumerable.Range(0, 11).ToDictionary(i => $"f{i}.txt", _ => "x");
        var file = await Save(TestPackages.Create(entries));

        await Assert.ThrowsAnyAsync<PackageTooLargeException>(() =>
            WidgetPackage.ExtractAsync(file, target, new PackageLimits { MaxEntries = 10 }, CancellationToken.None)
        );
    }

    [Fact]
    public async Task Extract_enforces_the_uncompressed_size_limit()
    {
        // A tiny archive that inflates to 2 MiB: a miniature zip bomb.
        var file = await Save(
            TestPackages.CreateBinary([new("bomb.bin", new byte[2 * 1024 * 1024])], CompressionLevel.SmallestSize)
        );
        Assert.True(new FileInfo(file).Length < 64 * 1024);

        await Assert.ThrowsAnyAsync<PackageTooLargeException>(() =>
            WidgetPackage.ExtractAsync(
                file,
                target,
                new PackageLimits { MaxUncompressedBytes = 1024 * 1024 },
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task Extract_rejects_duplicate_entries()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var _ in Enumerable.Range(0, 2))
            {
                using var writer = new StreamWriter(zip.CreateEntry("index.html").Open());
                await writer.WriteAsync("x");
            }
        }

        stream.Position = 0;
        var file = await Save(stream);

        await Assert.ThrowsAnyAsync<WidgetPackageException>(() =>
            WidgetPackage.ExtractAsync(file, target, new PackageLimits(), CancellationToken.None)
        );
    }

    [Fact]
    public async Task Buffer_enforces_the_package_size_limit()
    {
        using var big = new MemoryStream(new byte[2048]);
        await Assert.ThrowsAnyAsync<PackageTooLargeException>(() =>
            WidgetPackage.BufferAsync(
                big,
                Path.Combine(root, "big.wgt"),
                new PackageLimits { MaxPackageBytes = 1024 },
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task ReadManifest_rejects_a_file_that_is_not_a_zip()
    {
        var file = await Save(new MemoryStream([0, 0, 0, 0, 0]));
        Assert.ThrowsAny<WidgetPackageException>(() => WidgetPackage.ReadManifest(file, new PackageLimits()));
    }

    [Theory]
    [InlineData("noconfigfile")]
    [InlineData("ConfigInWrongDir")]
    public void ReadManifest_requires_config_xml_at_the_root(string package)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Widgets", package + ".wgt");
        Assert.ThrowsAny<WidgetPackageException>(() => WidgetPackage.ReadManifest(file, new PackageLimits()));
    }

    [Fact]
    public async Task ReadManifest_finds_config_xml_in_any_case()
    {
        var file = await Save(
            TestPackages.Create(new Dictionary<string, string> { ["CONFIG.XML"] = TestPackages.Manifest("http://e/w") })
        );
        Assert.Equal("http://e/w", WidgetPackage.ReadManifest(file, new PackageLimits()).WidgetId);
    }
}
