// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Widgt.Core.Storage;
using Widgt.Storage.AzureBlobs;

namespace Widgt.Extensions.Tests;

public sealed class AzureBlobsRegistrationTests(AzuriteFixture azurite) : IClassFixture<AzuriteFixture>
{
    private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public async Task AddWidgtAzureBlobs_replaces_the_local_archive()
    {
        Assert.SkipUnless(Docker.Available, Docker.Missing);
        var container = "r" + Guid.NewGuid().ToString("n");
        var services = new ServiceCollection();
        services.TryAddSingleton<IWidgetArchive, NullWidgetArchive>();

        services.AddWidgtAzureBlobs(
            Configuration(
                ("Widgt:AzureBlobs:ConnectionString", azurite.ConnectionString),
                ("Widgt:AzureBlobs:Container", container)
            )
        );

        await using var provider = services.BuildServiceProvider();
        var archive = provider.GetRequiredService<IWidgetArchive>();
        Assert.IsType<AzureBlobWidgetArchive>(archive);
        await archive.PutAsync("e-w", "20260101T000000000Z", new MemoryStream(Encoding.UTF8.GetBytes("x")), default);
        Assert.True(
            await new BlobServiceClient(azurite.ConnectionString)
                .GetBlobContainerClient(container)
                .GetBlobClient("e-w/20260101T000000000Z.zip")
                .ExistsAsync()
        );
    }

    [Fact]
    public void The_container_defaults_to_widgt()
    {
        Assert.Equal("widgt", new AzureBlobsOptions().Container);
    }

    [Fact]
    public void A_missing_connection_string_is_reported_when_the_archive_is_first_used()
    {
        var services = new ServiceCollection();
        services.AddWidgtAzureBlobs(Configuration());

        using var provider = services.BuildServiceProvider();
        var error = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IWidgetArchive>());
        Assert.Contains("Widgt:AzureBlobs:ConnectionString", error.Message);
    }
}
