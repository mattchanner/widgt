# Migrating from Widgt 1.x

Version 2 replaces the .NET Framework 4.7.1 / OWIN implementation with .NET 10 and ASP.NET Core. The widget format is
unchanged: existing `.wgt` packages deploy as before.

## Breaking changes

| Area | 1.x | 2.0 |
| --- | --- | --- |
| Runtime | .NET Framework 4.7.1, Katana self host | .NET 10, Kestrel (`src/Widgt.Server`) |
| Widget URLs | `/widgt/{id with "." replaced by "_"}/…` | `/widgt/{slug}/…`, slug from the id (`example-com-widgets-hello`) |
| Get / delete one widget | `?widgetId={id}` | `/api/widgt/{slug}` |
| Deploy | Anyone | `X-Api-Key` header required (open in Development) |
| CORS | Any origin (and not actually applied) | Configured origins only |
| SignalR | ASP.NET SignalR 2 at `/signalr`, `widgetDeployed(id)` | ASP.NET Core SignalR at `/hubs/widgt`, `WidgetDeployed(id, slug)` |
| Hub | Clients could call `Deployed` to broadcast fake events | Clients can only listen |
| Database | EF6 + SQL Server Compact | EF Core + SQLite (or any EF Core provider) |
| Server side features | IronPython `.py`, `invoke(environment, params, logger)` on the OWIN dictionary, full .NET access | Sandboxed [Smolt](https://smolt-lang.org/) `.smolt`, `fun invoke(request, response, params)`; off by default |
| Missing required feature | Logged and ignored | Package rejected (W3C rule) |
| Errors | `500` for most failures | Problem details: `422` invalid, `413` too large, `409` slug clash |

The old database is not migrated. Redeploy your `.wgt` files into the new server (set `Widgt:SeedDirectory` to a
folder of packages to do it at start up).

## Fixed security issues

- A widget id such as `C:/Users` or `/` was turned into a directory path and **recursively deleted** on redeploy.
- `/features?…&file=` accepted `..` and absolute paths: any file on the server could be downloaded.
- Widget file and locale lookups did not check that the resolved path stayed inside the widget.
- DotNetZip (unmaintained, CVE-2024-48510) extracted entries without path checks or size limits.
- Deploy and delete endpoints had no authentication; uploads had no size limit.

## Fixed bugs

- Middleware sent a file and then carried on through the rest of the pipeline.
- CORS was registered after the endpoints it was meant to protect.
- A rejected redeploy deleted the existing widget first.
- `Deploy(FileInfo)` never closed the file, so it could never delete it.
- `Accept-Language` parsing dropped every language after the first `;q=` value.
- Requests were matched to widgets with `Contains`, so `foo` could capture `foobar`'s requests.
- Every static file request loaded every widget from the database (now served from an in-memory registry).
- `GET` of a single widget returned it without its names, contents or icons.
- Images, SVG and fonts were served as `text/plain`.
- Feature scripts from several features were injected in reverse order, and localized start files got none.
