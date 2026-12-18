# Server side features

A feature can answer requests as well as add files. A `middleware` include names a script and a path, and requests to
that path under any widget that asks for the feature are passed to the script. The script decides what to return.

Scripts are written in [Smolt](https://smolt-lang.org/), a small scripting language for .NET, and run in its sandbox.
They're off unless the server turns them on.

## Turning scripts on

Set `Widgt:Scripting:Smolt` to `true`:

```json
{ "Widgt": { "Scripting": { "Smolt": true } } }
```

The server registers the Smolt runtime at start up (`AddWidgtSmolt()`). With scripting off, `.smolt` middleware is
ignored, so a widget that requires a feature made only of scripts gets a 404 from its paths.

## A feature with a script

```text
features/
  proverbs/
    feature.xml
    proverbs.smolt
```

```xml
<feature>
  <name>proverbs</name>
  <middleware src="proverbs.smolt" path="api/proverb"/>
</feature>
```

A widget at `/widgt/example-org-widgt-proverbs/` that asks for `proverbs` can now call `api/proverb` by relative URL:

```js
const proverb = await (await fetch("api/proverb")).json();
```

The path matches itself and anything below it: `api/proverb` and `api/proverb/today`, but not `api/proverbs`. A
`locales/{language}/` prefix is removed before matching, so the call works from a localized page too.

## Writing the script

The script defines a function called `invoke`, which Widgt calls for each matching request:

```js
fun invoke(request, response, params) {
    if (request.method != "GET") {
        response.statusCode = 405
        response.headers["Allow"] = "GET"
        return true
    }

    Log.info("hello from ${request.path}")
    response.contentType = "application/json"
    response.write(Json.stringify({ greeting: params["greeting"], query: request.query["q"] }))
    return true
}
```

Return `true` when the script has produced the response. Return `false` to pass the request on, to the next matching
script or to the widget's own files.

| | |
| --- | --- |
| `request.method` | `GET`, `POST` and so on |
| `request.path` | The path inside the widget, such as `api/proverb/today`, without any `locales/` prefix |
| `request.query` | Query string values, by name |
| `request.headers` | Request headers, by name |
| `request.body` | The body as text. A bigger body than `MaxRequestBodyBytes` (1 MiB) gets a `413` without running the script |
| `response.statusCode` | 200 unless set |
| `response.contentType` | `text/plain; charset=utf-8` unless set |
| `response.headers` | Headers to add |
| `response.write(text)` | Appends to the body |
| `params` | The `param` values the widget gave in its manifest, by name |

`Log.info`, `Log.warn` and `Log.error` write to the server's log under the script's name. Errors in a script, whether
it fails to compile or fails while running, are logged with the line and column, and the request gets a `500`.

Scripts are compiled the first time they're used and again whenever the file changes, so you can edit a script on a
running server.

## The sandbox

Feature scripts run with Smolt's safe built-ins only. They can work with text, numbers, lists, maps, JSON, dates,
regular expressions and random numbers, but they **can't** reach files, environment variables, the network, other
processes or other modules. Each request is limited:

| Setting (`Widgt:Scripting:SmoltLimits`) | Default | |
| --- | --- | --- |
| `Timeout` | `00:00:02` | Wall clock time |
| `MaxSteps` | `1000000` | Loop passes and calls |
| `MaxMemoryBytes` | `67108864` (64 MiB) | Memory allocated |
| `MaxRequestBodyBytes` | `1048576` (1 MiB) | Request body passed to the script |
| `MaxResponseChars` | `4194304` | Characters written to the response |

A script that goes over a limit is stopped and the request gets a `500`.

Widgets can't bring their own scripts: they can only ask for features installed on the server. Keep the feature
directory writable only by people you trust, since the sandbox runs inside the server process. See
[Hosting untrusted widgets](hosting-untrusted-widgets.md#5-decide-on-server-side-scripting).

## Other script languages

Scripting is pluggable. `Widgt.Scripting.Smolt` is one implementation of `IServerFeatureHandler`, which says which
script files it handles and runs them:

```csharp
public sealed class LuaFeatureHandler : IServerFeatureHandler
{
    public bool CanHandle(string scriptPath) => scriptPath.EndsWith(".lua", StringComparison.OrdinalIgnoreCase);

    public async Task<bool> HandleAsync(HttpContext context, ServerFeatureInvocation invocation)
    {
        // invocation.ScriptPath, invocation.Parameters, invocation.Path, invocation.Widget ...
        await context.Response.WriteAsync("handled");
        return true;
    }
}

builder.Services.AddSingleton<IServerFeatureHandler, LuaFeatureHandler>();
```

Take the same care with sandboxing as the Smolt handler does: a handler runs with the server's permissions.
