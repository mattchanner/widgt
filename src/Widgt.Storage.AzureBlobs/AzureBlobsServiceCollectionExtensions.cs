// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Widgt.Core.Storage;

namespace Widgt.Storage.AzureBlobs;

/// <summary>Where the shared widget archive lives. Bound from <c>Widgt:AzureBlobs</c>.</summary>
public sealed class AzureBlobsOptions
{
    /// <summary>The configuration section these options are read from.</summary>
    public const string Section = "Widgt:AzureBlobs";

    /// <summary>The storage account's connection string.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>The blob container that holds every widget revision. Created on first use.</summary>
    public string Container { get; set; } = "widgt";
}

/// <summary>Registers the Azure Blob Storage widget archive.</summary>
public static class AzureBlobsServiceCollectionExtensions
{
    /// <summary>
    /// Keeps every widget revision in Azure Blob Storage, replacing the local-only archive, so several
    /// server instances can share deployments. Reads <c>Widgt:AzureBlobs</c> from <paramref name="configuration"/>.
    /// </summary>
    public static IServiceCollection AddWidgtAzureBlobs(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<AzureBlobsOptions>().Bind(configuration.GetSection(AzureBlobsOptions.Section));
        services.Replace(
            ServiceDescriptor.Singleton<IWidgetArchive>(provider =>
            {
                var options = provider.GetRequiredService<IOptions<AzureBlobsOptions>>().Value;
                if (string.IsNullOrWhiteSpace(options.ConnectionString))
                    throw new InvalidOperationException(
                        $"Set {AzureBlobsOptions.Section}:ConnectionString to use Azure Blob Storage for widgets."
                    );
                return new AzureBlobWidgetArchive(
                    new BlobServiceClient(options.ConnectionString).GetBlobContainerClient(options.Container)
                );
            })
        );
        return services;
    }
}
