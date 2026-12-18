// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text.Json;
using Widgt.Tests;

namespace Widgt.Cli.Tests;

public sealed class ValidateAndPackTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private static string LifeSource => Path.Combine(Repository.Root(), "samples", "widgets", "src", "life");

    private string Folder(string name, params (string Path, string Text)[] files)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        foreach (var (path, text) in files)
            File.WriteAllText(Path.Combine(folder, path), text);
        return folder;
    }

    [Fact]
    public async Task Validate_accepts_a_good_widget()
    {
        var result = await Cli.RunAsync("validate", LifeSource);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("life: valid", result.Output);
    }

    [Fact]
    public async Task Validate_accepts_a_package()
    {
        var result = await Cli.RunAsync("validate", Repository.Sample("life"));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("life.wgt: valid", result.Output);
    }

    [Fact]
    public async Task Validate_reports_errors()
    {
        var folder = Folder("no-manifest", ("index.html", "<p>hi</p>"));

        var result = await Cli.RunAsync("validate", folder);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("config.xml", result.Error);
    }

    [Fact]
    public async Task Validate_warns_about_features_the_server_must_have()
    {
        var folder = Folder(
            "featured",
            ("config.xml", TestPackages.Manifest("http://e/featured", "<feature name=\"http://example.org/charts\"/>")),
            ("index.html", "<p>hi</p>")
        );

        var result = await Cli.RunAsync("validate", folder);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Feature \"http://example.org/charts\" must be installed on the server.", result.Output);
    }

    [Fact]
    public async Task Validate_json_prints_the_outcome()
    {
        var result = await Cli.RunAsync("validate", LifeSource, "--json");

        Assert.Equal(0, result.ExitCode);
        using var json = JsonDocument.Parse(result.Output);
        Assert.True(json.RootElement.GetProperty("valid").GetBoolean());
        Assert.Equal("https://example.org/widgt/life", json.RootElement.GetProperty("id").GetString());
        Assert.Equal(0, json.RootElement.GetProperty("errors").GetArrayLength());
    }

    [Fact]
    public async Task Pack_writes_a_wgt_named_after_the_folder()
    {
        var result = await Cli.RunAsync("pack", LifeSource, "-o", root);

        Assert.Equal(0, result.ExitCode);
        var package = Path.Combine(root, "life.wgt");
        Assert.Equal(await File.ReadAllBytesAsync(Repository.Sample("life")), await File.ReadAllBytesAsync(package));
    }

    [Fact]
    public async Task Pack_refuses_an_invalid_widget()
    {
        var folder = Folder("broken", ("index.html", "<p>hi</p>"));
        var output = Path.Combine(root, "out");

        var result = await Cli.RunAsync("pack", folder, "-o", output);

        Assert.Equal(1, result.ExitCode);
        Assert.False(File.Exists(Path.Combine(output, "broken.wgt")));
    }

    [Fact]
    public async Task A_path_that_does_not_exist_is_an_error()
    {
        var result = await Cli.RunAsync("validate", Path.Combine(root, "nowhere"));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nowhere", result.Error);
    }
}
