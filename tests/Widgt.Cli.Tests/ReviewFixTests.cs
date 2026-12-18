// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Widgt.Server.Tests;
using Widgt.Tests;

namespace Widgt.Cli.Tests;

/// <summary>Answers every request with whatever <c>respond</c> returns, counting them.</summary>
internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public int Requests;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Interlocked.Increment(ref Requests);
        return Task.FromResult(respond(request));
    }

    public Func<Uri, HttpClient> Clients =>
        server => new HttpClient(this, disposeHandler: false) { BaseAddress = server };
}

public sealed class ReviewFixTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();

    public void Dispose() => TestPackages.DeleteDirectory(root);

    private static string LifeSource => Path.Combine(Repository.Root(), "samples", "widgets", "src", "life");

    private string CopyOfLife()
    {
        var folder = Path.Combine(root, "life");
        foreach (var file in Directory.EnumerateFiles(LifeSource, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(LifeSource, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return folder;
    }

    [Fact]
    public async Task Packing_into_the_widget_folder_works_and_leaves_the_package_out()
    {
        var folder = CopyOfLife();

        var first = await Cli.RunAsync("pack", folder, "-o", folder);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(folder, "life.wgt"));
        var second = await Cli.RunAsync("pack", folder, "-o", folder);

        Assert.Equal(0, first.ExitCode);
        Assert.Equal(0, second.ExitCode);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(folder, "life.wgt")));
        Assert.Equal(await File.ReadAllBytesAsync(Repository.Sample("life")), bytes);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith(".wgt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Deploy_explains_a_server_that_answers_with_a_web_page()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>Sign in</html>", Encoding.UTF8, "text/html"),
        });

        var result = await Cli.RunAsync(
            handler.Clients,
            "deploy",
            LifeSource,
            "--server",
            "http://localhost",
            "-k",
            "k"
        );

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("did not answer like a Widgt server", result.Error);
    }

    [Fact]
    public async Task Deploy_reports_a_redirect_instead_of_following_it()
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("https://sso.example/login");
            return response;
        });

        var result = await Cli.RunAsync(
            handler.Clients,
            "deploy",
            LifeSource,
            "--server",
            "http://localhost",
            "-k",
            "k"
        );

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("redirected to https://sso.example/login", result.Error);
    }

    [Fact]
    public async Task The_real_client_does_not_send_the_key_on_a_redirect()
    {
        // A one-request server that redirects; a client that followed would come back with a second request.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requests = new List<string>();
        var serving = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var request = await ReadRequestAsync(stream);
                lock (requests)
                    requests.Add(request);
                var reply = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{port}/login\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                );
                await stream.WriteAsync(reply);
            }
        });

        var result = await Cli.RunAsync("deploy", LifeSource, "--server", $"http://127.0.0.1:{port}", "-k", "SECRET");
        listener.Stop();

        Assert.Equal(1, result.ExitCode);
        lock (requests)
            Assert.DoesNotContain(requests, r => r.StartsWith("GET /login", StringComparison.Ordinal));
        Assert.DoesNotContain("SECRET", result.Output + result.Error);
    }

    [Fact]
    public async Task Unreachable_does_not_print_credentials_in_the_address()
    {
        var result = await Cli.RunAsync("deploy", LifeSource, "--server", "http://user:hunter2@127.0.0.1:1", "-k", "k");

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("Could not reach http://127.0.0.1:1/", result.Error);
        Assert.DoesNotContain("hunter2", result.Error);
    }

    [Fact]
    public async Task Deploy_json_prints_the_result()
    {
        using var server = new WidgtServerFactory();

        var result = await Cli.RunAsync(
            _ => server.CreateClient(),
            "deploy",
            LifeSource,
            "--server",
            "http://localhost",
            "-k",
            WidgtServerFactory.ApiKey,
            "--json"
        );

        Assert.Equal(0, result.ExitCode);
        using var json = JsonDocument.Parse(result.Output);
        Assert.True(json.RootElement.GetProperty("deployed").GetBoolean());
        Assert.Equal("example-org-widgt-life", json.RootElement.GetProperty("slug").GetString());
        Assert.Equal("https://example.org/widgt/life", json.RootElement.GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Array, json.RootElement.GetProperty("warnings").ValueKind);
        Assert.Equal(0, json.RootElement.GetProperty("errors").GetArrayLength());
    }

    [Fact]
    public async Task Deploy_json_reports_an_invalid_widget()
    {
        var folder = Path.Combine(root, "broken");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "config.xml"), "<widget");

        var result = await Cli.RunAsync("deploy", folder, "--server", "http://localhost", "--json");

        Assert.Equal(1, result.ExitCode);
        using var json = JsonDocument.Parse(result.Output);
        Assert.False(json.RootElement.GetProperty("deployed").GetBoolean());
        Assert.NotEqual(0, json.RootElement.GetProperty("errors").GetArrayLength());
    }

    [Fact]
    public async Task Watch_keeps_going_when_a_deploy_throws()
    {
        var folder = CopyOfLife();
        var handler = new StubHandler(_ => throw new InvalidOperationException("Something unexpected."));
        using var stop = new CancellationTokenSource();
        var output = TextWriter.Synchronized(new StringWriter());
        var errorText = new StringWriter();
        var error = TextWriter.Synchronized(errorText);

        var watching = Program.RunAsync(
            ["watch", folder, "--server", "http://localhost", "-k", "k"],
            output,
            error,
            stop.Token,
            handler.Clients
        );
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (Volatile.Read(ref handler.Requests) < 1 && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        await Task.Delay(300);
        Assert.False(watching.IsCompleted, $"watch stopped: {errorText}");

        await File.AppendAllTextAsync(Path.Combine(folder, "index.html"), "<!-- edit -->");
        while (Volatile.Read(ref handler.Requests) < 2 && DateTime.UtcNow < deadline)
            await Task.Delay(50);

        Assert.Equal(2, Volatile.Read(ref handler.Requests));
        Assert.False(watching.IsCompleted);
        lock (error)
            Assert.Contains("Something unexpected.", errorText.ToString());
        await stop.CancelAsync();
        Assert.Equal(0, await watching.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Watch_stops_cleanly_when_a_failure_races_ctrl_c()
    {
        var folder = CopyOfLife();
        using var stop = new CancellationTokenSource();
        var handler = new StubHandler(_ =>
        {
            stop.Cancel();
            throw new InvalidOperationException("Failed while stopping.");
        });

        var exitCode = await Program
            .RunAsync(
                ["watch", folder, "--server", "http://localhost", "-k", "k"],
                TextWriter.Null,
                TextWriter.Null,
                stop.Token,
                handler.Clients
            )
            .WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(0, exitCode);
    }

    /// <summary>Reads a whole HTTP/1.1 request, body included, so replying never cuts the client off mid-send.</summary>
    private static async Task<string> ReadRequestAsync(NetworkStream stream)
    {
        var received = new List<byte>();
        var buffer = new byte[8192];
        int headerEnd;
        while ((headerEnd = IndexOf(received, "\r\n\r\n"u8.ToArray())) < 0)
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0)
                return Encoding.ASCII.GetString([.. received]);
            received.AddRange(buffer.AsSpan(0, read).ToArray());
        }

        var headers = Encoding.ASCII.GetString([.. received], 0, headerEnd);
        var length = headers
            .Split("\r\n")
            .Select(line => line.Split(':', 2))
            .Where(parts =>
                parts.Length == 2 && parts[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
            )
            .Select(parts => int.Parse(parts[1].Trim(), System.Globalization.CultureInfo.InvariantCulture))
            .FirstOrDefault();
        var chunked = headers.Contains("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase);
        bool Complete() =>
            chunked
                ? IndexOf(received, "\r\n0\r\n\r\n"u8.ToArray(), headerEnd) >= 0
                : received.Count >= headerEnd + 4 + length;
        while (!Complete())
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0)
                break;
            received.AddRange(buffer.AsSpan(0, read).ToArray());
        }
        return headers;
    }

    private static int IndexOf(List<byte> haystack, byte[] needle, int from = 0)
    {
        for (var i = from; i <= haystack.Count - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length && match; j++)
                match = haystack[i + j] == needle[j];
            if (match)
                return i;
        }
        return -1;
    }
}
