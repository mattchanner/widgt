// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text;
using Azure.Storage.Blobs;
using Testcontainers.Azurite;
using Widgt.Storage.AzureBlobs;

namespace Widgt.Extensions.Tests;

/// <summary>One Azurite container for the archive tests.</summary>
public sealed class AzuriteFixture : IAsyncLifetime
{
    private AzuriteContainer? container;

    public string ConnectionString => container!.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        if (!Docker.Available)
            return;
        container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0")
            .WithInMemoryPersistence()
            // A newer Azure SDK may ask for an API version this Azurite does not know yet; the calls we use are old.
            .WithCommand("--skipApiVersionCheck")
            .Build();
        await container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null)
            await container.DisposeAsync();
    }
}

public sealed class AzureBlobArchiveTests(AzuriteFixture azurite) : IClassFixture<AzuriteFixture>
{
    private AzureBlobWidgetArchive NewArchive()
    {
        Docker.Require();
        // A container per test, so tests don't see each other's blobs.
        var container = new BlobServiceClient(azurite.ConnectionString).GetBlobContainerClient(
            "t" + Guid.NewGuid().ToString("n")
        );
        return new AzureBlobWidgetArchive(container);
    }

    private static MemoryStream Zip(string text) => new(Encoding.UTF8.GetBytes(text));

    private static async Task<string?> ReadAsync(Stream? stream)
    {
        if (stream is null)
            return null;
        await using (stream)
        using (var reader = new StreamReader(stream))
            return await reader.ReadToEndAsync();
    }

    [Fact]
    public async Task Put_then_open_round_trips()
    {
        var archive = NewArchive();

        await archive.PutAsync("e-w", "20260101T000000000Z", Zip("one"), default);

        Assert.True(archive.IsShared);
        Assert.Equal("one", await ReadAsync(await archive.OpenAsync("e-w", "20260101T000000000Z", default)));
    }

    [Fact]
    public async Task Putting_a_revision_again_replaces_it()
    {
        var archive = NewArchive();

        await archive.PutAsync("e-w", "20260101T000000000Z", Zip("one"), default);
        await archive.PutAsync("e-w", "20260101T000000000Z", Zip("again"), default);

        Assert.Equal("again", await ReadAsync(await archive.OpenAsync("e-w", "20260101T000000000Z", default)));
    }

    [Fact]
    public async Task List_is_newest_first()
    {
        var archive = NewArchive();
        foreach (var revision in new[] { "20260102T000000000Z", "20260101T000000000Z", "20260103T000000000Z" })
            await archive.PutAsync("e-w", revision, Zip(revision), default);
        await archive.PutAsync("e-w2", "20260104T000000000Z", Zip("other widget"), default);

        Assert.Equal(
            ["20260103T000000000Z", "20260102T000000000Z", "20260101T000000000Z"],
            await archive.ListAsync("e-w", default)
        );
    }

    [Fact]
    public async Task Delete_one_revision()
    {
        var archive = NewArchive();
        await archive.PutAsync("e-w", "20260101T000000000Z", Zip("one"), default);
        await archive.PutAsync("e-w", "20260102T000000000Z", Zip("two"), default);

        await archive.DeleteAsync("e-w", "20260101T000000000Z", default);

        Assert.Equal(["20260102T000000000Z"], await archive.ListAsync("e-w", default));
    }

    [Fact]
    public async Task Delete_all()
    {
        var archive = NewArchive();
        await archive.PutAsync("e-w", "20260101T000000000Z", Zip("one"), default);
        await archive.PutAsync("e-w", "20260102T000000000Z", Zip("two"), default);
        await archive.PutAsync("e-w2", "20260102T000000000Z", Zip("kept"), default);

        await archive.DeleteAsync("e-w", null, default);

        Assert.Empty(await archive.ListAsync("e-w", default));
        Assert.Single(await archive.ListAsync("e-w2", default));
    }

    [Theory]
    [InlineData("../e-other/20260101T000000000Z")]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("")]
    public async Task A_revision_that_is_not_a_plain_name_is_refused(string revision)
    {
        var archive = NewArchive();
        await archive.PutAsync("e-other", "20260101T000000000Z", Zip("other widget"), default);

        Assert.Null(await archive.OpenAsync("e-w", revision, default));
        await Assert.ThrowsAsync<ArgumentException>(() => archive.PutAsync("e-w", revision, Zip("x"), default));
        await archive.DeleteAsync("e-w", revision, default);
        Assert.Single(await archive.ListAsync("e-other", default));
    }

    [Fact]
    public async Task Open_a_missing_revision_is_null()
    {
        var archive = NewArchive();

        Assert.Null(await archive.OpenAsync("e-w", "20260101T000000000Z", default));
        Assert.Empty(await archive.ListAsync("e-w", default));
    }
}
