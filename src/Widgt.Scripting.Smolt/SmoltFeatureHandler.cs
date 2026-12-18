// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Collections.Concurrent;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Smolt;
using Smolt.Runtime;
using Widgt.AspNetCore.Scripting;
using Widgt.Core;

namespace Widgt.Scripting.Smolt;

/// <summary>Limits applied to every feature script run.</summary>
public sealed class SmoltFeatureOptions
{
    /// <summary>The configuration section the options bind to.</summary>
    public const string SectionName = "Widgt:Scripting:SmoltLimits";

    /// <summary>Gets or sets the longest a script may take to handle one request.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets or sets the most loop passes and calls one request may take.</summary>
    public long MaxSteps { get; set; } = 1_000_000;

    /// <summary>Gets or sets the most bytes one request may allocate.</summary>
    public long MaxMemoryBytes { get; set; } = 64L * 1024 * 1024;

    /// <summary>Gets or sets the largest request body passed to a script.</summary>
    public int MaxRequestBodyBytes { get; set; } = 1024 * 1024;

    /// <summary>Gets or sets the most characters a script may write to the response.</summary>
    public int MaxResponseChars { get; set; } = 4 * 1024 * 1024;
}

/// <summary>The request as seen by a feature script (<c>request.method</c>, <c>request.body</c> and so on).
/// The body is read up front, so scripts never block on I/O.</summary>
public sealed class ScriptRequest
{
    /// <summary>Gets the HTTP method.</summary>
    public required string Method { get; init; }

    /// <summary>Gets the path inside the widget, for example <c>api/items</c>.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the query string values.</summary>
    public required IDictionary<string, string> Query { get; init; }

    /// <summary>Gets the request headers.</summary>
    public required IDictionary<string, string> Headers { get; init; }

    /// <summary>Gets the request body as text.</summary>
    public required string Body { get; init; }
}

/// <summary>The response a feature script builds. It is written to the client after the script returns.</summary>
public sealed class ScriptResponse(int maxChars)
{
    private readonly StringBuilder body = new();

    /// <summary>Gets or sets the status code.</summary>
    public int StatusCode { get; set; } = StatusCodes.Status200OK;

    /// <summary>Gets or sets the content type.</summary>
    public string ContentType { get; set; } = "text/plain; charset=utf-8";

    /// <summary>Gets the response headers; the script's changes are kept.</summary>
    public IDictionary<string, string> Headers { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    internal string Body => body.ToString();

    /// <summary>Appends text to the response body.</summary>
    public void Write(string text)
    {
        if (body.Length + (text?.Length ?? 0) > maxChars)
        {
            throw new InvalidOperationException($"The response is larger than {maxChars:N0} characters.");
        }

        body.Append(text);
    }
}

/// <summary>
/// Runs <c>.smolt</c> middleware scripts in a sandbox. A script defines <c>fun invoke(request, response, params)</c>
/// and returns <c>true</c> when it handled the request; it may log with <c>Log.info(...)</c>.
/// Scripts get only Smolt's safe built-ins: no files, environment, network, processes or imports, and every run is
/// bounded in time, steps and memory.
/// </summary>
public sealed partial class SmoltFeatureHandler(
    ILogger<SmoltFeatureHandler> logger,
    IOptions<SmoltFeatureOptions> options
) : IServerFeatureHandler
{
    /// <summary>The extension of feature scripts this handler runs.</summary>
    public const string Extension = ".smolt";

    private readonly ConcurrentDictionary<string, (DateTime LastWriteUtc, SmoltScript Script)> cache = new(
        StringComparer.OrdinalIgnoreCase
    );

    /// <inheritdoc />
    public bool CanHandle(string scriptPath) => scriptPath.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<bool> HandleAsync(HttpContext context, ServerFeatureInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(invocation);

        var outcome = await WidgtTelemetry.TrackScriptAsync(invocation.Feature.Id, invocation.Widget.Slug, () =>
            RunAsync(context, invocation)
        );
        return outcome != WidgtTelemetry.ScriptOutcome.NotHandled;
    }

    /// <summary>Runs the script, returning one of <see cref="WidgtTelemetry.ScriptOutcome"/>.</summary>
    private async Task<string> RunAsync(HttpContext context, ServerFeatureInvocation invocation)
    {
        var limits = options.Value;
        var request = await ReadRequestAsync(context, invocation.Path, limits.MaxRequestBodyBytes);
        if (request is null)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return WidgtTelemetry.ScriptOutcome.Error;
        }

        var name = Path.GetFileName(invocation.ScriptPath);
        var script = Compile(invocation.ScriptPath);
        if (script.HasErrors)
        {
            LogDiagnostics(name, script.Diagnostics);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return WidgtTelemetry.ScriptOutcome.Error;
        }

        var response = new ScriptResponse(limits.MaxResponseChars);
        bool handled;

        try
        {
            var smolt = CreateSandbox(name, limits);
            await smolt.RunAsync(script, context.RequestAborted);
            if (smolt.HasError || smolt.HasRuntimeError)
            {
                LogDiagnostics(name, smolt.Diagnostics);
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                return WidgtTelemetry.ScriptOutcome.Error;
            }

            if (!smolt.HasGlobal("invoke"))
            {
                LogNoInvoke(name);
                return WidgtTelemetry.ScriptOutcome.NotHandled;
            }

            var parameters = new Dictionary<string, string>(invocation.Parameters, StringComparer.Ordinal);
            var result = await smolt.CallAsync("invoke", context.RequestAborted, request, response, parameters);
            handled = result is true;
        }
        catch (ScriptException ex)
        {
            LogDiagnostics(name, ex.Diagnostics);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return WidgtTelemetry.ScriptOutcome.Error;
        }

        if (!handled)
            return WidgtTelemetry.ScriptOutcome.NotHandled;

        context.Response.StatusCode = response.StatusCode;
        context.Response.ContentType = response.ContentType;
        foreach (var (header, value) in response.Headers)
            context.Response.Headers[header] = value;
        await context.Response.WriteAsync(response.Body, context.RequestAborted);
        return WidgtTelemetry.ScriptOutcome.Handled;
    }

    private SmoltLang CreateSandbox(string name, SmoltFeatureOptions limits)
    {
        var smolt = new SmoltLang(TextWriter.Null, TextWriter.Null, TextReader.Null)
        {
            Imports = ImportPolicy.None,
            Timeout = limits.Timeout,
            MaxSteps = limits.MaxSteps,
            MaxMemory = limits.MaxMemoryBytes,
            Log = entry => LogScript(ToLogLevel(entry.Level), name, entry.Message),
        };

        // Safe keeps pure helpers (Json, Regex, Math, Date...) and drops File, Dir, Env, Http, OAuth, Shell and input.
        smolt.UseBuiltins(Builtins.Safe);
        return smolt;
    }

    private SmoltScript Compile(string scriptPath)
    {
        var lastWrite = File.GetLastWriteTimeUtc(scriptPath);
        if (cache.TryGetValue(scriptPath, out var cached) && cached.LastWriteUtc == lastWrite)
            return cached.Script;

        var script = SmoltLang.Compile(File.ReadAllText(scriptPath, Encoding.UTF8), scriptPath);
        cache[scriptPath] = (lastWrite, script);
        return script;
    }

    private void LogDiagnostics(string name, IEnumerable<Diagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics.Where(d => !d.IsWarning))
        {
            LogScriptFailed(name, diagnostic.Line, diagnostic.Column, diagnostic.Message);
        }
    }

    private static LogLevel ToLogLevel(ScriptLogLevel level) =>
        level switch
        {
            ScriptLogLevel.Debug => LogLevel.Debug,
            ScriptLogLevel.Info => LogLevel.Information,
            ScriptLogLevel.Warning => LogLevel.Warning,
            _ => LogLevel.Error,
        };

    private static async Task<ScriptRequest?> ReadRequestAsync(HttpContext context, string path, int maxBodyBytes)
    {
        var httpRequest = context.Request;
        if (httpRequest.ContentLength > maxBodyBytes)
            return null;

        using var body = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await httpRequest.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
        {
            if (body.Length + read > maxBodyBytes)
                return null;
            body.Write(buffer, 0, read);
        }

        return new ScriptRequest
        {
            Method = httpRequest.Method,
            Path = path,
            Query = httpRequest.Query.ToDictionary(
                q => q.Key,
                q => q.Value.ToString(),
                StringComparer.OrdinalIgnoreCase
            ),
            Headers = httpRequest.Headers.ToDictionary(
                h => h.Key,
                h => h.Value.ToString(),
                StringComparer.OrdinalIgnoreCase
            ),
            Body = Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length),
        };
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Feature script {Script} does not define invoke(request, response, params)"
    )]
    private partial void LogNoInvoke(string script);

    [LoggerMessage(Level = LogLevel.Error, Message = "Feature script {Script} failed at {Line}:{Column}: {Message}")]
    private partial void LogScriptFailed(string script, int line, int column, string message);

    [LoggerMessage(Message = "[{Script}] {Message}")]
    private partial void LogScript(LogLevel level, string script, string message);
}
