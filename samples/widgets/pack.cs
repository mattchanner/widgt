#:property PublishAot=false
// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer
//
// Packs each folder in src/ into a .wgt next to this file:   dotnet run pack.cs [name ...]
//
// A folder is a widget as it will be deployed (config.xml at its root). A folder with a build.json is built from
// another repository first: the repository is cloned at a pinned commit, its commands are run, and the folder's own
// files (config.xml, icons...) are laid over the build output. Entries are sorted and timestamped alike, so packing
// the same sources gives the same package.
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;

var here = Here();
var sources = Path.Combine(here, "src");
var names =
    args.Length > 0
        ? args
        : Directory
            .GetDirectories(sources)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToArray();

foreach (var name in names)
{
    var folder = Path.Combine(sources, name);
    if (!File.Exists(Path.Combine(folder, "config.xml")))
    {
        Console.Error.WriteLine($"{name}: no config.xml in {folder}");
        return 1;
    }

    var staging = Directory.CreateTempSubdirectory("widgt-pack-").FullName;
    try
    {
        var recipe = Path.Combine(folder, "build.json");
        if (File.Exists(recipe))
        {
            var build = JsonSerializer.Deserialize<Build>(File.ReadAllText(recipe), JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException($"{recipe} is empty.");
            BuildFrom(build, staging);
        }

        Copy(folder, staging, skip: "build.json");

        var package = Path.Combine(here, name + ".wgt");
        Zip(staging, package);
        Console.WriteLine($"{name}: {package} ({new FileInfo(package).Length / 1024:N0} KiB)");
    }
    finally
    {
        Directory.Delete(staging, recursive: true);
    }
}

return 0;

static void BuildFrom(Build build, string staging)
{
    var checkout = Directory.CreateTempSubdirectory("widgt-source-").FullName;
    try
    {
        Run("git", $"init -q \"{checkout}\"", staging);
        Run("git", $"-C \"{checkout}\" fetch -q --depth 1 {build.Repository} {build.Commit}", staging);
        Run("git", $"-C \"{checkout}\" -c advice.detachedHead=false checkout -q FETCH_HEAD", staging);

        foreach (var command in build.Commands)
        {
            if (OperatingSystem.IsWindows())
                Run("cmd.exe", $"/d /c {command}", checkout);
            else
                Run("/bin/sh", $"-c \"{command}\"", checkout);
        }

        Copy(Path.Combine(checkout, build.Output), staging);
        foreach (var file in build.Include)
            File.Copy(Path.Combine(checkout, file), Path.Combine(staging, file), overwrite: true);
    }
    finally
    {
        // git marks its objects read only, which Directory.Delete refuses on Windows.
        foreach (var file in Directory.EnumerateFiles(checkout, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(checkout, recursive: true);
    }
}

static void Run(string fileName, string arguments, string directory)
{
    Console.WriteLine($"  > {fileName} {arguments}");
    using var process = Process.Start(new ProcessStartInfo(fileName, arguments) { WorkingDirectory = directory })
        ?? throw new InvalidOperationException($"Could not start {fileName}.");
    process.WaitForExit();
    if (process.ExitCode != 0)
        throw new InvalidOperationException($"{fileName} {arguments} exited with {process.ExitCode}.");
}

static void Copy(string from, string to, string? skip = null)
{
    foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(from, file);
        if (relative == skip)
            continue;

        var target = Path.Combine(to, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, overwrite: true);
    }
}

static void Zip(string folder, string package)
{
    var stamp = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    var files = Directory
        .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Select(f => (Path: f, Entry: Path.GetRelativePath(folder, f).Replace('\\', '/')))
        .OrderBy(f => f.Entry, StringComparer.Ordinal);

    File.Delete(package);
    using var zip = ZipFile.Open(package, ZipArchiveMode.Create);
    foreach (var (path, entryName) in files)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.SmallestSize);
        entry.LastWriteTime = stamp;
        using var target = entry.Open();
        using var source = File.OpenRead(path);
        source.CopyTo(target);
    }
}

static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

/// <summary>How to build a widget from another repository.</summary>
internal sealed record Build(string Repository, string Commit, string[] Commands, string Output, string[] Include);
