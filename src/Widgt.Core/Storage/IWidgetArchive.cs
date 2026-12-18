// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Storage;

/// <summary>
/// A durable copy of every revision of every widget, shared by all instances of a server: the unpacked,
/// feature-injected files, zipped. Instances serve from their own disk and fetch from here when the database says a
/// widget's live revision is one they don't have.
/// </summary>
public interface IWidgetArchive
{
    /// <summary>Whether this archive is shared between instances. False for <see cref="NullWidgetArchive"/>.</summary>
    bool IsShared { get; }

    /// <summary>Stores a revision of a widget.</summary>
    Task PutAsync(string slug, string revision, Stream zip, CancellationToken cancellationToken);

    /// <summary>Opens a stored revision, or returns null when there is no such revision.</summary>
    Task<Stream?> OpenAsync(string slug, string revision, CancellationToken cancellationToken);

    /// <summary>Lists a widget's stored revisions, newest first.</summary>
    Task<IReadOnlyList<string>> ListAsync(string slug, CancellationToken cancellationToken);

    /// <summary>Deletes one revision of a widget, or every revision when <paramref name="revision"/> is null.</summary>
    Task DeleteAsync(string slug, string? revision, CancellationToken cancellationToken);
}

/// <summary>No shared archive: a single instance keeps its versions on its own disk.</summary>
public sealed class NullWidgetArchive : IWidgetArchive
{
    public bool IsShared => false;

    public Task PutAsync(string slug, string revision, Stream zip, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<Stream?> OpenAsync(string slug, string revision, CancellationToken cancellationToken) =>
        Task.FromResult<Stream?>(null);

    public Task<IReadOnlyList<string>> ListAsync(string slug, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task DeleteAsync(string slug, string? revision, CancellationToken cancellationToken) => Task.CompletedTask;
}
