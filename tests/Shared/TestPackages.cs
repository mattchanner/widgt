// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;
using System.Text;

namespace Widgt.Tests;

/// <summary>Builds widget packages in memory for tests.</summary>
internal static class TestPackages
{
    public const string Html = "<!DOCTYPE html><html><head><title>t</title></head><body>hello</body></html>";

    public static string Manifest(string id, string extra = "", string version = "1.0") => $"""
        <?xml version="1.0"?>
        <widget xmlns="http://www.w3.org/ns/widgets" id="{id}" version="{version}" width="200" height="100">
          <name>Test widget</name>
          {extra}
        </widget>
        """;

    /// <summary>A minimal valid widget with an index.html start file.</summary>
    public static MemoryStream Simple(string id, string extra = "", string version = "1.0", string body = Html) =>
        Create(new Dictionary<string, string> { ["config.xml"] = Manifest(id, extra, version), ["index.html"] = body });

    /// <summary>Creates a zip from path / text pairs. Paths are written verbatim, so they can be malicious.</summary>
    public static MemoryStream Create(IEnumerable<KeyValuePair<string, string>> entries) =>
        CreateBinary(entries.Select(e => new KeyValuePair<string, byte[]>(e.Key, Encoding.UTF8.GetBytes(e.Value))));

    public static MemoryStream CreateBinary(
        IEnumerable<KeyValuePair<string, byte[]>> entries,
        CompressionLevel level = CompressionLevel.Optimal
    )
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                var entry = zip.CreateEntry(path, level);
                using var writer = entry.Open();
                writer.Write(content);
            }
        }

        stream.Position = 0;
        return stream;
    }

    /// <summary>Creates an empty, uniquely named temporary directory.</summary>
    /// <summary>
    /// Removes the widget object Widgt puts at the top of every start page (and the head it had to add for it), so tests
    /// can compare a page with what the package held.
    /// </summary>
    public static string WithoutRuntime(string html)
    {
        if (!html.Contains("widgt-widget", StringComparison.Ordinal))
            return html;

        var document = new HtmlAgilityPack.HtmlDocument();
        document.LoadHtml(html);
        foreach (
            var node in document
                .DocumentNode.Descendants("script")
                .Where(n =>
                    n.Id == "widgt-widget"
                    || n.GetAttributeValue("src", "").EndsWith("/_runtime/widget.js", StringComparison.Ordinal)
                )
                .ToList()
        )
        {
            node.Remove();
        }

        var head = document.DocumentNode.Element("head");
        if (head is not null && !head.HasChildNodes)
            head.Remove();
        return document.DocumentNode.OuterHtml;
    }

    public static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "widgt-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static void DeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
