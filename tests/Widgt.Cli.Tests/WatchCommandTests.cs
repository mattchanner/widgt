// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text.RegularExpressions;
using Widgt.Server.Tests;
using Widgt.Tests;

namespace Widgt.Cli.Tests;

public sealed class WatchCommandTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();
    private readonly StringWriter outputText = new();
    private readonly StringWriter errorText = new();
    private readonly TextWriter output;
    private readonly TextWriter error;

    public WatchCommandTests()
    {
        output = TextWriter.Synchronized(outputText);
        error = TextWriter.Synchronized(errorText);
    }

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private string Output
    {
        get
        {
            lock (output)
                return outputText.ToString();
        }
    }

    private string Error
    {
        get
        {
            lock (error)
                return errorText.ToString();
        }
    }

    private string CopyOfLife()
    {
        var source = Path.Combine(Repository.Root(), "samples", "widgets", "src", "life");
        var folder = Path.Combine(root, "life");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return folder;
    }

    private Task<int> Watch(WidgtServerFactory server, string folder, CancellationToken stop) =>
        Program.RunAsync(
            ["watch", folder, "--server", "http://localhost", "--api-key", WidgtServerFactory.ApiKey],
            output,
            error,
            stop,
            _ => server.CreateClient()
        );

    private static int Count(string text, string what) => Regex.Matches(text, Regex.Escape(what)).Count;

    private async Task Eventually(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"{because}\n{Output}{Error}");
            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task Watch_redeploys_after_a_change()
    {
        using var server = new WidgtServerFactory();
        var folder = CopyOfLife();
        using var stop = new CancellationTokenSource();

        var watching = Watch(server, folder, stop.Token);
        await Eventually(() => Count(Output, "Deployed life") == 1, "no first deploy");

        var index = Path.Combine(folder, "index.html");
        await File.WriteAllTextAsync(
            index,
            (await File.ReadAllTextAsync(index)).Replace("</body>", "<p>v2</p></body>")
        );
        await Eventually(() => Count(Output, "Deployed life") == 2, "no redeploy");

        await stop.CancelAsync();
        Assert.Equal(0, await watching.WaitAsync(TimeSpan.FromSeconds(10)));
        var html = await server.CreateClient().GetStringAsync("/widgt/example-org-widgt-life/index.html");
        Assert.Contains("<p>v2</p>", html);
    }

    [Fact]
    public async Task Watch_keeps_going_after_an_invalid_save()
    {
        using var server = new WidgtServerFactory();
        var folder = CopyOfLife();
        using var stop = new CancellationTokenSource();

        var watching = Watch(server, folder, stop.Token);
        await Eventually(() => Count(Output, "Deployed life") == 1, "no first deploy");

        var config = Path.Combine(folder, "config.xml");
        var good = await File.ReadAllTextAsync(config);
        await File.WriteAllTextAsync(config, "<widget");
        await Eventually(() => Error.Contains("life: invalid"), "no errors printed");
        Assert.False(watching.IsCompleted);

        await File.WriteAllTextAsync(config, good.Replace("        version=\"1.0\"", "        version=\"1.1\""));
        await Eventually(() => Count(Output, "Deployed life") == 2, "no redeploy after the fix");

        await stop.CancelAsync();
        Assert.Equal(0, await watching.WaitAsync(TimeSpan.FromSeconds(10)));
        var widget = await server.CreateWidgtClient().GetWidgetAsync("example-org-widgt-life");
        Assert.Equal("1.1", widget?.Version);
    }

    [Fact]
    public async Task Watch_needs_a_folder()
    {
        var result = await Cli.RunAsync("watch", Path.Combine(root, "missing"), "--server", "http://localhost");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("is not a folder", result.Error);
    }
}
