// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Widgt.Core.Features;

/// <summary>
/// Discovers features from sub folders of <see cref="WidgtOptions.FeatureDirectory"/>, each holding a
/// <c>feature.xml</c>. Changed, added and removed features are picked up without a restart.
/// </summary>
public sealed partial class FolderFeatureCatalog : IFeatureCatalog
{
    /// <summary>The name of the feature manifest file.</summary>
    public const string ManifestFileName = "feature.xml";

    private static readonly TimeSpan RescanInterval = TimeSpan.FromSeconds(2);

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
    };

    private readonly string featureDirectory;
    private readonly ILogger<FolderFeatureCatalog> logger;
    private readonly TimeProvider timeProvider;
    private readonly Lock gate = new();
    private Dictionary<string, FeatureDefinition> features = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset lastScan = DateTimeOffset.MinValue;

    public FolderFeatureCatalog(
        IOptions<WidgtOptions> options,
        ILogger<FolderFeatureCatalog> logger,
        TimeProvider? timeProvider = null
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        featureDirectory = Path.GetFullPath(options.Value.FeatureDirectory);
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public bool TryGetFeature(string featureId, out FeatureDefinition feature)
    {
        ArgumentException.ThrowIfNullOrEmpty(featureId);

        lock (gate)
        {
            if (features.Count == 0 || IsStale())
                Rescan();

            if (features.TryGetValue(featureId, out feature!))
                return true;

            // Unknown feature: it may have been added since the last scan.
            if (timeProvider.GetUtcNow() - lastScan > RescanInterval)
            {
                Rescan();
                return features.TryGetValue(featureId, out feature!);
            }

            return false;
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<FeatureDefinition> GetAll()
    {
        lock (gate)
        {
            if (features.Count == 0 || IsStale())
                Rescan();
            return [.. features.Values];
        }
    }

    private bool IsStale() =>
        features.Values.Any(f =>
            !File.Exists(f.ManifestPath) || File.GetLastWriteTimeUtc(f.ManifestPath) != f.ManifestLastWriteUtc
        );

    private void Rescan()
    {
        lastScan = timeProvider.GetUtcNow();
        var found = new Dictionary<string, FeatureDefinition>(StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(featureDirectory))
        {
            LogMissingDirectory(featureDirectory);
            features = found;
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(featureDirectory))
        {
            var manifest = Path.Combine(directory, ManifestFileName);
            if (!File.Exists(manifest))
                continue;

            try
            {
                var feature = Load(manifest);
                if (!found.TryAdd(feature.Id, feature))
                    LogDuplicate(feature.Id, manifest);
            }
            catch (Exception ex)
                when (ex is XmlException or IOException or InvalidDataException or UnauthorizedAccessException)
            {
                LogLoadFailed(ex, manifest);
            }
        }

        features = found;
        LogScanned(found.Count, featureDirectory);
    }

    private FeatureDefinition Load(string manifestPath)
    {
        var lastWrite = File.GetLastWriteTimeUtc(manifestPath);

        XDocument document;
        using (var reader = XmlReader.Create(manifestPath, ReaderSettings))
        {
            document = XDocument.Load(reader);
        }

        var root = document.Root;
        if (root is null || root.Name != "feature")
        {
            throw new InvalidDataException($"Expected a <feature> root element in {manifestPath}.");
        }

        var id = root.Element("name")?.Value.Trim();
        if (string.IsNullOrEmpty(id))
        {
            throw new InvalidDataException($"The feature in {manifestPath} has no <name>.");
        }

        var includes = new List<FeatureInclude>();
        foreach (var element in root.Elements())
        {
            var type = element.Name.LocalName switch
            {
                "script" => FeatureIncludeType.Script,
                "stylesheet" => FeatureIncludeType.Stylesheet,
                "middleware" => FeatureIncludeType.Middleware,
                _ => (FeatureIncludeType?)null,
            };

            var src = element.Attribute("src")?.Value.Trim();
            if (type is null || string.IsNullOrEmpty(src))
                continue;

            var middlewarePath = element.Attribute("path")?.Value.Trim('/', ' ') ?? string.Empty;
            if (type == FeatureIncludeType.Middleware && middlewarePath.Length == 0)
            {
                LogMiddlewareWithoutPath(id, src);
                continue;
            }

            includes.Add(new FeatureInclude(type.Value, src, middlewarePath));
        }

        return new FeatureDefinition(id, Path.GetDirectoryName(manifestPath)!, manifestPath, lastWrite, includes);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Feature directory {Directory} does not exist; no features are available"
    )]
    private partial void LogMissingDirectory(string directory);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Feature {FeatureId} in {Manifest} is a duplicate and was ignored"
    )]
    private partial void LogDuplicate(string featureId, string manifest);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not load feature manifest {Manifest}")]
    private partial void LogLoadFailed(Exception exception, string manifest);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Loaded {Count} feature(s) from {Directory}")]
    private partial void LogScanned(int count, string directory);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Middleware {Src} in feature {FeatureId} has no path attribute and was ignored"
    )]
    private partial void LogMiddlewareWithoutPath(string featureId, string src);
}
