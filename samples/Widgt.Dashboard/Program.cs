// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

// A stand-in for "your application": a page on a different origin from the Widgt server that lists widgets, embeds
// them in sandboxed frames and follows deployments live. Everything interesting happens in wwwroot/app.js; this host
// only serves the files and tells the page where the Widgt server is (WidgtServer, default http://localhost:9000).
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var widgtServer = app.Configuration["WidgtServer"] ?? "http://localhost:9000";

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/config.json", () => new { widgtServer = widgtServer.TrimEnd('/') });

app.Run();
