<p align="center"><img src="logo/widgt-softer.svg" alt="" width="128" height="128"></p>

# Widgt

**[Website and documentation](https://mattchanner.github.io/widgt/)**

A .NET host for [W3C packaged web apps ("widgets")](https://www.w3.org/TR/widgets/). Upload a `.wgt` package and Widgt
unpacks it, checks it, serves its files with folder based localization, injects any server registered features into its
start page, and tells connected clients about it in real time.

Built on .NET 10 and ASP.NET Core. Version 2 is a rewrite of the original 2014 OWIN code; see
[Migrating from 1.x](https://mattchanner.github.io/widgt/docs/guide/migrating-from-1.x.html) for what changed.

## Features

- **The W3C widget object**: every widget page gets `window.widget`, with its manifest's details and `preferences`
  that start from `config.xml` and are remembered between visits.
- **Manifest localization**: `xml:lang` elements in `config.xml` are matched against `Accept-Language`.
- **Folder localization**: `locales/{lang}/…` copies of files are served in preference to the originals. A host can
  choose the language in the URL (`/widgt/{slug}/locales/fr/…`) instead of relying on the browser's.
- **Features**: client side libraries registered once on the server (`features/{name}/feature.xml`) and injected into
  every widget that asks for them, plus optional sandboxed server side features written in [Smolt](https://smolt-lang.org/).
- **One-tag embedding**: `<widgt-widget server="…" slug="…">` frames a widget at its size, sandboxed, reloads
  it on redeploy and joins it to pub/sub.
- **Live notifications**: a SignalR hub announces deployments, so pages and apps can reload widgets automatically.
- **Widgets talking to each other**: publish and subscribe between widgets on the same page, through a broker the
  host page loads from `/widgt/_host/pubsub.js`. See [the guide](https://mattchanner.github.io/widgt/docs/guide/pubsub.html).
- **REST management API**: deploy, redeploy, remove and roll back widgets; OpenAPI description at `/openapi/v1.json`.
- **The `widgt` command line**: create, validate, pack and deploy widgets, or redeploy on every save with
  `widgt watch`. See [the guide](https://mattchanner.github.io/widgt/docs/guide/cli.html).
- **Versioning**: each redeploy archives the previous version; roll back with one call.
- **Persistence**: Entity Framework Core (SQLite by default; any EF Core provider works).

## Quick start

```bash
dotnet run --project src/Widgt.Server --launch-profile http
```

Open <http://localhost:9000>. In Development the [sample widgets](samples/widgets/README.md) are deployed at start up and
management is open to anyone. Outside Development, management needs an API key:

```bash
export Widgt__Security__ApiKeys__0="$(openssl rand -hex 32)"
curl -H "X-Api-Key: $Widgt__Security__ApiKeys__0" -F "widget=@samples/widgets/life.wgt" http://localhost:9000/api/widgt
```

To try two servers behind a load balancer, with PostgreSQL, Azurite and Redis in containers (needs Docker), see
[Widgt on Aspire](samples/Widgt.AppHost/README.md):

```bash
dotnet run --project samples/Widgt.AppHost
```

### Docker

```bash
docker build -f src/Widgt.Server/Dockerfile -t widgt .
docker run -p 8080:8080 -v widgt-data:/app/data -e Widgt__Security__ApiKeys__0=change-me widgt
```

`GET /health` reports readiness.

## API

| Method | Path | Auth | Description |
| --- | --- | --- | --- |
| `GET` | `/api/widgt` | – | List widgets, localized by `Accept-Language` |
| `GET` | `/api/widgt/{slug}` | – | One widget |
| `POST`/`PUT` | `/api/widgt` | key | Deploy a package (`multipart/form-data`, or a raw `application/widget` body) |
| `DELETE` | `/api/widgt/{slug}` | key | Remove a widget and its archived versions |
| `GET` | `/api/widgt/{slug}/versions` | – | Archived versions |
| `POST` | `/api/widgt/{slug}/rollback[?versionId=]` | key | Restore an archived version |
| `GET` | `/widgt/{slug}/{path}` | – | Widget files |
| `GET` | `/features?featureId=&file=` | – | Feature files |
| hub | `/hubs/widgt` | – | `WidgetDeployed(id, slug)`, `WidgetUndeployed(id, slug)` |

Errors are [RFC 9457 problem details](https://www.rfc-editor.org/rfc/rfc9457). An invalid package returns `422` with an
`errors` array listing every problem found.

A widget's **slug** is derived from its id: `http://example.com/widgets/Hello` becomes `example-com-widgets-hello`.

`Widgt.Client` wraps the API and hub for .NET callers.

### Embedding widgets in your own app

`samples/Widgt.Dashboard` is a small web app on its own origin that does what an embedding application needs to:
it reads the widget list from the API (localized with `Accept-Language`), pins widgets to a board in sandboxed
`<iframe>`s at the size each declares, and follows the hub so tiles reload when a widget is redeployed and show when it
is removed. Run it next to the server:

```bash
dotnet run --project src/Widgt.Server --launch-profile http        # http://localhost:9000
dotnet run --project samples/Widgt.Dashboard --launch-profile http # http://localhost:9010
```

The Development settings already list `http://localhost:9010` in `Widgt:Security:CorsOrigins`; add your own app's
origin there in other environments.

## Configuration

All settings live under `Widgt` (see `src/Widgt.Server/appsettings.json`):

| Setting | Default | |
| --- | --- | --- |
| `DeployDirectory` | `data/widgets` | Where packages are unpacked |
| `FeatureDirectory` | `features` | Server registered features |
| `WidgetPathPrefix` / `FeaturePathPrefix` | `/widgt` / `/features` | URL prefixes |
| `MaxRetainedVersions` | `3` | Archived versions kept per widget (0 disables) |
| `Limits:*` | 50 MiB package, 250 MiB unpacked, 10,000 entries | Upload limits |
| `SeedDirectory` | – | `.wgt` files deployed at start up |
| `Security:ApiKeys` | – | Keys accepted in `X-Api-Key` |
| `Security:AllowAnonymousManagement` | `false` | Development only |
| `Security:CorsOrigins` | – | Browser origins allowed to call the API |
| `Security:WidgetContentSecurityPolicy` | – | CSP header for widget files |
| `Security:EnforceAccessRequests` | `false` | Limit widgets to the origins in their `<access>` elements |
| `Scripting:Smolt` | `false` | Enable server side Smolt features |
| `Scripting:SmoltLimits:*` | 2 s, 1M steps, 64 MiB | Per request limits for feature scripts |

The database is `ConnectionStrings:Widgt` (default `Data Source=data/widgt.db`).

Widgets are untrusted content served from your origin. Read
[Hosting untrusted widgets](https://mattchanner.github.io/widgt/docs/guide/hosting-untrusted-widgets.html)
before exposing Widgt to widget authors you do not control.

## Features

A feature is a folder in the feature directory containing a `feature.xml`:

```xml
<feature>
  <name>charts</name>
  <script src="charts.js" />
  <stylesheet src="theme.css" />
  <middleware src="api.smolt" path="api" />   <!-- server side, needs Scripting:Smolt -->
</feature>
```

A widget asks for it with `<feature name="charts"/>` in `config.xml`. A widget that *requires* a feature the server does
not have is rejected, as the specification says. Features are picked up without a restart.

Server side scripts are [Smolt](https://smolt-lang.org/) files that define `fun invoke(request, response, params)` and
return `true` when they handle the request (`false` lets the request fall through to the widget's files):

```
fun invoke(request, response, params) {
    Log.info("hello from ${request.path}")
    response.contentType = "application/json"
    response.write(Json.stringify({ greeting: params["greeting"], body: request.body }))
    return true
}
```

`request` has `method`, `path`, `query`, `headers` and `body`; `response` has `statusCode`, `contentType`, `headers` and
`write(text)`. Scripts run sandboxed: only Smolt's safe built-ins are available (no files, environment, network,
processes or imports), and each request is limited in time, steps and memory. See `src/Widgt.Server/features/echo`.

## Development

The website is `site/` (the home page) and `docs/` (DocFX), published by `.github/workflows/pages.yml`. To build the
docs locally: `dotnet tool restore && dotnet docfx docs/docfx.json --serve`.


```bash
dotnet build Widgt.slnx
dotnet test --solution Widgt.slnx
dotnet tool restore && dotnet ef migrations add <Name> -p src/Widgt.Data -s src/Widgt.Data   # schema changes
```

Every warning is an error, and C# is formatted by [CSharpier](https://csharpier.com). Your first build installs a
[Husky.Net](https://alirezanet.github.io/Husky.Net/) pre-commit hook that formats the C# and MSBuild files you commit
(set `HUSKY=0` to build without installing it). To format everything, run `dotnet tool restore && dotnet csharpier format .`;
CI runs `dotnet csharpier check .`. The commit
that first formatted everything is listed in `.git-blame-ignore-revs`; to skip it in `git blame`, run
`git config blame.ignoreRevsFile .git-blame-ignore-revs`.

| Project | |
| --- | --- |
| `src/Widgt.Core` | Manifest parsing, packaging, localization, features, deployment |
| `src/Widgt.Data` | EF Core repository and migrations |
| `src/Widgt.AspNetCore` | Endpoints, API, hub, API key auth (`AddWidgt` / `MapWidgt`) |
| `src/Widgt.Scripting.Smolt` | Optional sandboxed server side Smolt features |
| `src/Widgt.Contracts` / `src/Widgt.Client` | DTOs and a .NET client |
| `src/Widgt.Server` | The host |

## Licence

MIT. Bundled third party files are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
