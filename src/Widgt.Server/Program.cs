// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.AspNetCore;
using Widgt.Data;
using Widgt.Server;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddWidgt(builder.Configuration);

// SQLite by default; PostgreSQL, blob storage and Redis when configured, so several instances can share widgets.
var scaleOutWarning = builder.Services.AddWidgtStorage(builder.Configuration);

// Server side feature scripts are off unless enabled. They run sandboxed, with per request limits.
if (builder.Configuration.GetValue<bool>("Widgt:Scripting:Smolt"))
{
    builder.Services.AddWidgtSmolt();
}

// Traces, metrics and logs go to an OpenTelemetry collector when OTEL_EXPORTER_OTLP_ENDPOINT is set.
builder.AddWidgtServerTelemetry();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<WidgtDbContext>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment())
    app.UseHsts();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.MapHealthChecks("/health");
app.MapWidgt();

app.Logger.LogInformation(
    "Widget management is {Mode}",
    app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<WidgtSecurityOptions>>().Value switch
    {
        { AllowAnonymousManagement: true } => "OPEN TO ANYONE (development only)",
        { ApiKeys.Count: > 0 } => "protected by API key",
        _ => "disabled (configure Widgt:Security:ApiKeys)",
    }
);

if (scaleOutWarning is not null)
    app.Logger.LogWarning("{ScaleOutWarning}", scaleOutWarning);

await app.Services.MigrateWidgtDatabaseAsync();
await app.RunAsync();

/// <summary>The entry point, made public so integration tests can host the server.</summary>
public partial class Program;
