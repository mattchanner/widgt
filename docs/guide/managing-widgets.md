# Managing widgets

Widgets are deployed, listed, removed and rolled back through a REST API under `/api/widgt`. The server describes it in
OpenAPI at `/openapi/v1.json`, and `Widgt.Client` wraps it for .NET.

## From the browser

The server's own page, <http://localhost:9000> in development, manages widgets without any tools:

- Drop `.wgt` packages anywhere on the drop zone, or press it to choose them. Each is deployed in turn, and problems
  with a package are listed under its name.
- Open a widget's **Versions** to see the versions it replaced, and roll back to one.
- **Remove** asks first, then deletes the widget and all its archived versions.
- **Recent changes** shows the last 50 deployments, rollbacks and removals as they happen, wherever they came from.

Outside development the page needs an [API key](#api-keys) to change anything. Type it into the page; it is kept only
until the tab closes.

## The API

| Method | Path | Key | |
| --- | --- | --- | --- |
| `GET` | `/api/widgt` | | Every deployed widget, localized by `Accept-Language` |
| `GET` | `/api/widgt/{slug}` | | One widget |
| `POST` or `PUT` | `/api/widgt` | ✔ | Deploy a package, replacing any earlier version |
| `DELETE` | `/api/widgt/{slug}` | ✔ | Remove a widget and its archived versions |
| `GET` | `/api/widgt/{slug}/versions` | | The archived versions |
| `POST` | `/api/widgt/{slug}/rollback?versionId=` | ✔ | Restore an archived version |

A widget looks like this:

```json
{
  "id": "https://example.org/widgt/world-clocks",
  "slug": "example-org-widgt-world-clocks",
  "name": "Horloges du monde",
  "description": "L'heure dans quatre villes. Le cadran s'assombrit là où il fait nuit.",
  "version": "1.0",
  "width": 340,
  "height": 250,
  "startFilePath": "/widgt/example-org-widgt-world-clocks/index.html",
  "iconPath": "/widgt/example-org-widgt-world-clocks/icon.svg",
  "deployedAt": "2026-12-18T10:55:03.3573966+00:00"
}
```

`startFilePath` and `iconPath` are relative to the server, and already point at the best language's copy.

## API keys

Reading is open to anyone. Deploying, removing and rolling back need a key in the `X-Api-Key` header, from the list in
`Widgt:Security:ApiKeys`:

```bash
export Widgt__Security__ApiKeys__0="$(openssl rand -hex 32)"
```

With no keys configured, nobody can make changes. In Development, `Widgt:Security:AllowAnonymousManagement` is on, and
anybody can. To change keys without downtime, add the new key, move clients over to it, then remove the old one.

## Deploying

Send the package as a `multipart/form-data` field called `widget`:

```bash
curl -H "X-Api-Key: $KEY" -F "widget=@clock.wgt" https://widgets.example.com/api/widgt
```

or as the raw body with the type `application/widget`:

```bash
curl -H "X-Api-Key: $KEY" -H "Content-Type: application/widget" --data-binary @clock.wgt https://widgets.example.com/api/widgt
```

`POST` and `PUT` do the same thing. A successful deployment returns `201 Created`:

```json
{
  "widget": { "id": "https://example.org/widgets/clock", "slug": "example-org-widgets-clock", "...": "..." },
  "warnings": ["The icon \"icon.png\" named in the manifest is not in the package."],
  "replacedVersionId": "20261218T105503357Z"
}
```

Deployment is all or nothing. The package is unpacked and checked beside the live widget, and only replaces it once
everything has passed. A rejected package leaves the deployed version as it was.

## Errors

Failures are [problem details](https://www.rfc-editor.org/rfc/rfc9457):

| Status | When |
| --- | --- |
| `400` | The request has no package in it. |
| `401` | A change was made without a valid key. |
| `404` | The widget or version doesn't exist. |
| `409` | A different widget already has the slug this one would get. |
| `413` | The package is over a [size limit](configuration.md). |
| `415` | The body is neither multipart nor a widget package. |
| `422` | The package is invalid, or isn't a zip. `errors` lists every problem. |

```json
{
  "title": "The widget package is invalid",
  "status": 422,
  "detail": "The widget package has several problems; see errors.",
  "errors": [
    "The widget id \"clock\" is not an absolute IRI.",
    "The widget requires the feature \"maps\", which is not available on this server."
  ]
}
```

## Versions and rollback

Each time a widget is redeployed, the version it replaces is archived. Widgt keeps the newest three per widget; set
`Widgt:MaxRetainedVersions` to keep more, or `0` to keep none.

```bash
curl https://widgets.example.com/api/widgt/example-org-widgets-clock/versions
```

```json
[
  { "versionId": "20261218T105503357Z", "archivedAt": "2026-12-18T10:55:03.357+00:00", "version": "1.1" },
  { "versionId": "20261217T091212004Z", "archivedAt": "2026-12-17T09:12:12.004+00:00", "version": "1.0" }
]
```

Roll back to the newest archived version, or to a particular one:

```bash
curl -X POST -H "X-Api-Key: $KEY" https://widgets.example.com/api/widgt/example-org-widgets-clock/rollback
curl -X POST -H "X-Api-Key: $KEY" "https://widgets.example.com/api/widgt/example-org-widgets-clock/rollback?versionId=20261217T091212004Z"
```

Rolling back archives the current version, and the version you restore stays in the archive, so you can go back and
forth. Pages that follow the
[hub](embedding.md#live-updates) hear about a rollback as a deployment.

## From .NET

`Widgt.Client` wraps the API. Give it an `HttpClient` whose `BaseAddress` is the server, and a key if you're making
changes:

```csharp
using Widgt.Client;

var http = new HttpClient { BaseAddress = new Uri("https://widgets.example.com/") };
var widgt = new WidgtClient(http, apiKey: Environment.GetEnvironmentVariable("WIDGT_KEY"));

await using var package = File.OpenRead("clock.wgt");
var result = await widgt.DeployAsync(package, "clock.wgt");
foreach (var warning in result.Warnings) Console.WriteLine(warning);

var widgets = await widgt.GetWidgetsAsync();
var versions = await widgt.GetVersionsAsync(result.Widget.Slug);
await widgt.RollbackAsync(result.Widget.Slug);
```

A refused request throws `WidgtApiException`, with the status code and the server's problem details in its message.
In an ASP.NET Core app, register the `HttpClient` with `IHttpClientFactory` rather than creating one each time.
