// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Client;

namespace Widgt.Embedding;

/// <summary>
/// A desktop host that embeds widgets from a running Widgt server in WebView2.
/// Usage: <c>Widgt.Embedding [server-url]</c> (default <c>http://localhost:9000</c>).
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var server = new Uri(args.FirstOrDefault() ?? "http://localhost:9000");

        ApplicationConfiguration.Initialize();

        using var http = new HttpClient { BaseAddress = server };
        Application.Run(new MainForm(server, new WidgtClient(http)));
    }
}
