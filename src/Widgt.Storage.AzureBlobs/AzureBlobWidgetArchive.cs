// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Widgt.Core.Storage;

namespace Widgt.Storage.AzureBlobs;

/// <summary>
/// Keeps every revision of every widget as a blob named <c>{slug}/{revision}.zip</c>, so every server
/// instance can fetch a revision another instance deployed. The container is created on first use.
/// </summary>
public sealed class AzureBlobWidgetArchive(BlobContainerClient container) : IWidgetArchive
{
    private readonly SemaphoreSlim creating = new(1, 1);
    private volatile bool created;

    /// <inheritdoc />
    public bool IsShared => true;

    /// <inheritdoc />
    public async Task PutAsync(string slug, string revision, Stream zip, CancellationToken cancellationToken)
    {
        if (!IsPlainName(slug) || !IsPlainName(revision))
            throw new ArgumentException($"\"{slug}/{revision}\" is not a widget revision.", nameof(revision));
        await EnsureContainerAsync(cancellationToken);
        await container.GetBlobClient(Name(slug, revision)).UploadAsync(zip, overwrite: true, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Stream?> OpenAsync(string slug, string revision, CancellationToken cancellationToken)
    {
        if (!IsPlainName(slug) || !IsPlainName(revision))
            return null;
        try
        {
            var buffer = new MemoryStream();
            await container.GetBlobClient(Name(slug, revision)).DownloadToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            return buffer;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListAsync(string slug, CancellationToken cancellationToken)
    {
        var revisions = new List<string>();
        if (!IsPlainName(slug))
            return revisions;
        try
        {
            await foreach (
                var blob in container.GetBlobsAsync(new GetBlobsOptions { Prefix = Prefix(slug) }, cancellationToken)
            )
            {
                var name = blob.Name[Prefix(slug).Length..];
                if (name.EndsWith(".zip", StringComparison.Ordinal) && !name.Contains('/'))
                    revisions.Add(name[..^".zip".Length]);
            }
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return [];
        }
        revisions.Sort(StringComparer.Ordinal);
        revisions.Reverse();
        return revisions;
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string slug, string? revision, CancellationToken cancellationToken)
    {
        if (!IsPlainName(slug) || (revision is not null && !IsPlainName(revision)))
            return;
        var revisions = revision is null ? await ListAsync(slug, cancellationToken) : [revision];
        foreach (var each in revisions)
        {
            try
            {
                await container
                    .GetBlobClient(Name(slug, each))
                    .DeleteIfExistsAsync(cancellationToken: cancellationToken);
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                // The container is gone, so the blob is too.
            }
        }
    }

    private async Task EnsureContainerAsync(CancellationToken cancellationToken)
    {
        if (created)
            return;
        await creating.WaitAsync(cancellationToken);
        try
        {
            if (!created)
            {
                await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
                created = true;
            }
        }
        finally
        {
            creating.Release();
        }
    }

    /// <summary>One path segment: no separators and no dot segments, so a name can't reach another widget's blobs.</summary>
    private static bool IsPlainName(string name) =>
        !string.IsNullOrEmpty(name)
        && name is not ("." or "..")
        && name.IndexOfAny(['/', '\\', '?', '#', '%']) < 0
        && !name.Any(char.IsControl);

    private static string Prefix(string slug) => slug + "/";

    private static string Name(string slug, string revision) => $"{slug}/{revision}.zip";
}
