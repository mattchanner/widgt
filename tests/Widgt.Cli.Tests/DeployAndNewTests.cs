// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Server.Tests;
using Widgt.Tests;

namespace Widgt.Cli.Tests;

public sealed class DeployAndNewTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private static string LifeSource => Path.Combine(Repository.Root(), "samples", "widgets", "src", "life");

    /// <summary>Copies the life sample, so a test can change it.</summary>
    private string CopyOfLife(string name = "life")
    {
        var folder = Path.Combine(root, name);
        foreach (var file in Directory.EnumerateFiles(LifeSource, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(LifeSource, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return folder;
    }

    [Fact]
    public async Task Deploy_a_folder()
    {
        using var server = new WidgtServerFactory();

        var result = await Cli.RunAsync(
            _ => server.CreateClient(),
            "deploy",
            LifeSource,
            "--server",
            "http://localhost",
            "--api-key",
            WidgtServerFactory.ApiKey
        );

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Deployed life as example-org-widgt-life", result.Output);
        var widget = await server.CreateWidgtClient().GetWidgetAsync("example-org-widgt-life");
        Assert.Equal("Game of Life", widget?.Name);
    }

    private static Task<Cli.Result> DeployAsync(WidgtServerFactory server, params string[] paths) =>
        Cli.RunAsync(
            _ => server.CreateClient(),
            ["deploy", .. paths, "--server", "http://localhost", "--api-key", WidgtServerFactory.ApiKey]
        );

    private string Packages(params string[] ids)
    {
        var folder = Path.Combine(root, "packages");
        Directory.CreateDirectory(folder);
        foreach (var id in ids)
        {
            using var package = TestPackages.Simple("http://e/" + id);
            using var file = File.Create(Path.Combine(folder, id + ".wgt"));
            package.CopyTo(file);
        }
        return folder;
    }

    [Fact]
    public async Task Deploy_several_packages()
    {
        using var server = new WidgtServerFactory();
        var packages = Packages("a", "b");

        var result = await DeployAsync(server, LifeSource, Path.Combine(packages, "*.wgt"));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Deployed life as example-org-widgt-life", result.Output);
        Assert.Contains("Deployed a.wgt as e-a", result.Output);
        Assert.Contains("Deployed b.wgt as e-b", result.Output);
    }

    [Fact]
    public async Task A_pattern_that_matches_nothing_is_an_error()
    {
        using var server = new WidgtServerFactory();

        var result = await DeployAsync(server, Path.Combine(root, "*.wgt"));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"Nothing matches {Path.Combine(root, "*.wgt")}.", result.Error);
    }

    [Fact]
    public async Task One_failure_does_not_stop_the_others()
    {
        using var server = new WidgtServerFactory();
        var packages = Packages("a");
        var broken = Path.Combine(root, "broken");
        Directory.CreateDirectory(broken);

        var result = await DeployAsync(server, broken, Path.Combine(packages, "a.wgt"));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Deployed a.wgt as e-a", result.Output);
    }

    [Fact]
    public async Task Skip_existing_skips_the_same_version()
    {
        using var server = new WidgtServerFactory();
        Assert.Equal(0, (await DeployAsync(server, LifeSource, "--skip-existing")).ExitCode);

        var again = await DeployAsync(server, LifeSource, "--skip-existing");
        var changed = CopyOfLife();
        var config = Path.Combine(changed, "config.xml");
        File.WriteAllText(
            config,
            File.ReadAllText(config)
                .Replace("        version=\"1.0\"", "        version=\"1.1\"", StringComparison.Ordinal)
        );
        var newer = await DeployAsync(server, changed, "--skip-existing");

        Assert.Equal(0, again.ExitCode);
        Assert.Contains("Skipped life (1.0 is already deployed)", again.Output);
        Assert.Contains("Deployed life as example-org-widgt-life", newer.Output);
        Assert.Equal("1.1", (await server.CreateWidgtClient().GetWidgetAsync("example-org-widgt-life"))?.Version);
    }

    [Fact]
    public async Task Deploy_prints_warnings()
    {
        using var server = new WidgtServerFactory();
        var folder = CopyOfLife();
        File.Delete(Path.Combine(folder, "icon.svg"));

        var result = await Cli.RunAsync(
            _ => server.CreateClient(),
            "deploy",
            folder,
            "--server",
            "http://localhost",
            "--api-key",
            WidgtServerFactory.ApiKey
        );

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("warning: The icon \"icon.svg\" named in the manifest is not in the package.", result.Output);
    }

    [Fact]
    public async Task Deploy_without_a_key_is_refused()
    {
        using var server = new WidgtServerFactory();

        var result = await Cli.RunAsync(
            _ => server.CreateClient(),
            "deploy",
            LifeSource,
            "--server",
            "http://localhost",
            "--api-key",
            "wrong-key"
        );

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("The server refused the API key. Set --api-key or WIDGT_API_KEY.", result.Error);
        Assert.DoesNotContain("wrong-key", result.Output + result.Error);
    }

    [Fact]
    public async Task Deploy_refuses_an_invalid_widget_without_sending_it()
    {
        var requests = 0;
        var folder = Path.Combine(root, "broken");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "config.xml"), "<widget xmlns=\"http://www.w3.org/ns/widgets\"/>");

        var result = await Cli.RunAsync(
            _ =>
            {
                requests++;
                return new HttpClient();
            },
            "deploy",
            folder,
            "--server",
            "http://localhost",
            "--api-key",
            "k"
        );

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("broken: invalid", result.Error);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task Deploy_to_nowhere()
    {
        // Port 1 on the loopback address: nothing listens there, so the connection is refused at once.
        var result = await Cli.RunAsync("deploy", LifeSource, "--server", "http://127.0.0.1:1", "--api-key", "k");

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("Could not reach http://127.0.0.1:1/", result.Error);
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("deploy")]
    [InlineData("pack", "--no-such-option", ".")]
    public async Task A_usage_error_exits_2(params string[] args)
    {
        var result = await Cli.RunAsync(args);

        Assert.Equal(2, result.ExitCode);
        Assert.NotEqual("", result.Error);
    }

    [Fact]
    public async Task New_creates_a_valid_widget()
    {
        var folder = Path.Combine(root, "hello");

        var created = await Cli.RunAsync("new", folder, "--id", "https://example.org/hello");
        var validated = await Cli.RunAsync("validate", folder);

        Assert.Equal(0, created.ExitCode);
        Assert.Equal(0, validated.ExitCode);
        Assert.Contains("hello: valid", validated.Output);
        Assert.Equal("", validated.Output.Replace("hello: valid", "").Trim());
        var config = File.ReadAllText(Path.Combine(folder, "config.xml"));
        Assert.Contains("id=\"https://example.org/hello\"", config);
        Assert.Contains("<name>hello</name>", config);
    }

    [Fact]
    public async Task New_escapes_the_name_and_id()
    {
        var folder = Path.Combine(root, "R&D <board>".Replace('<', '(').Replace('>', ')'));

        var created = await Cli.RunAsync("new", folder, "--id", "https://example.org/r?a=1&b=2");
        var validated = await Cli.RunAsync("validate", folder);

        Assert.Equal(0, created.ExitCode);
        Assert.Equal(0, validated.ExitCode);
    }

    [Fact]
    public async Task New_refuses_a_non_empty_folder()
    {
        var folder = Path.Combine(root, "busy");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "mine");

        var refused = await Cli.RunAsync("new", folder);

        Assert.Equal(1, refused.ExitCode);
        Assert.Contains("is not empty", refused.Error);
        Assert.False(File.Exists(Path.Combine(folder, "config.xml")));

        var forced = await Cli.RunAsync("new", folder, "--force");

        Assert.Equal(0, forced.ExitCode);
        Assert.True(File.Exists(Path.Combine(folder, "config.xml")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "notes.txt")));
    }
}
