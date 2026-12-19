# Running in production

## Docker

The repository has a Dockerfile for the server. Build it from the repository root:

```bash
docker build -f src/Widgt.Server/Dockerfile -t widgt .
```

Run it with a volume for its data and at least one API key:

```bash
docker run -d --name widgt -p 8080:8080 \
  -v widgt-data:/app/data \
  -e Widgt__Security__ApiKeys__0="$(openssl rand -hex 32)" \
  widgt
```

The image:

- listens on port 8080, over HTTP. Put it behind a reverse proxy or load balancer that handles TLS.
- runs as the unprivileged `app` user.
- keeps the database, the deployed widgets and their archived versions in `/app/data`. Mount a volume there, or
  they're lost with the container.
- has the features from `src/Widgt.Server/features` in `/app/features`. To install your own, mount a folder over it,
  or build an image of your own on top of this one.

## Health checks

`GET /health` returns `200 Healthy` when the server can reach its database, and `503` when it can't. Point your
orchestrator's readiness probe at it.

## Monitoring

Set `OTEL_EXPORTER_OTLP_ENDPOINT` to an OpenTelemetry collector and the server sends it traces, metrics and logs over
OTLP: its own, ASP.NET Core's (every request, Kestrel's connections) and Widgt's. Without it the server sends nothing.
The service is named `widgt` unless `OTEL_SERVICE_NAME` names it (Aspire sets it to each resource's name); the other
standard `OTEL_*` variables, such as `OTEL_EXPORTER_OTLP_HEADERS`, work too.

To try it, run the standalone Aspire dashboard and point the server at it:

```bash
docker run --rm -p 18888:18888 -p 4317:18889 mcr.microsoft.com/dotnet/aspire-dashboard
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet run --project src/Widgt.Server
```

Then open <http://localhost:18888> (the login token is in the container's log).

Widgt's own instruments, all under the name `Widgt`:

| Instrument | Type | Tags | |
| --- | --- | --- | --- |
| `widgt.deployments` | counter | `widgt.operation` (`deploy`, `rollback`, `undeploy`), `widgt.outcome` (`success`, `invalid`, `conflict`, `too_large`, `not_found`, `error`) | Deployments, rollbacks and removals |
| `widgt.deployment.duration` | histogram, seconds | `widgt.operation` | How long they take |
| `widgt.widget.requests` | counter | `widgt.slug`, `http.response.status_code` | Requests to deployed widgets, files and feature scripts alike |
| `widgt.script.runs` | counter | `widgt.feature`, `widgt.outcome` (`handled`, `not_handled`, `error`) | Server side feature script runs; runs the client abandoned aren't counted |
| `widgt.script.duration` | histogram, seconds | `widgt.feature` | How long scripts take |
| `widgt.widgets.deployed` | gauge | | Widgets deployed now |

Traces have a `widgt.deploy`, `widgt.rollback` or `widgt.undeploy` span for each deployment, tagged with
`widgt.slug` and `widgt.widget_id`, and a `widgt.script` span for each script run. Widgt's traces and metrics never
record request bodies, API keys or script output. Logs are exported too, though, and those include whatever feature
scripts write with `Log`.

## Before you go live

- **Set API keys**, and keep them in a secret store. See [Managing widgets](managing-widgets.md#api-keys).
- **Serve widgets from their own host name**, such as `widgets.example.com`, apart from your app. See
  [Hosting untrusted widgets](hosting-untrusted-widgets.md).
- **List your app's origin** in `Widgt:Security:CorsOrigins` if pages on it call the API or hub.
- **Leave `SeedDirectory` empty** and `AllowAnonymousManagement` off. Both are for development.
- **Decide on scripting.** `Widgt:Scripting:Smolt` is off by default.
- **Back up `/app/data`**. The database and the widget files go together: restore both from the same point in time.
  With [more than one instance](#more-than-one-instance), back up the PostgreSQL database and the blob container
  instead: every instance rebuilds its own files from them.

## More than one instance

By default the server keeps widgets in SQLite and on local disk, which suits one instance. To run several behind a
load balancer, give them three things to share:

| Setting | What it shares |
| --- | --- |
| `ConnectionStrings:WidgtPostgreSql` | The record of what's deployed, in PostgreSQL. |
| `Widgt:AzureBlobs:ConnectionString` | Every revision of every widget, in Azure Blob Storage, so any instance can fetch what another deployed and roll back to it. |
| `Widgt:Redis:Configuration` | Change notices between instances, and pub/sub and hub messages to clients connected to other instances. |

Set all three. With only some set, the server logs a warning at start-up naming what's missing, and instances won't
see each other's widgets.

When a widget is deployed, rolled back or removed on one instance, the others hear about it through Redis and fetch
the new revision from blob storage, usually within a second. Each instance also checks every
`Widgt:Sync:ReconcileSeconds` (60 by default), and at start-up, that it has every widget the database lists, so an
instance that missed a notice catches up. Each instance still serves widget files from its own disk, so serving
never waits on blob storage.

The load balancer doesn't need sticky sessions for Widgt's own hub clients (`<widgt-widget>`, `WidgtClient`, the
server's gallery page, the dashboard sample, live reload): they connect with WebSockets straight away, skipping SignalR's negotiate request, so
one request does it all. It must pass WebSockets through. A SignalR client of your own that negotiates first does need
sticky sessions, or the same `skipNegotiation` and WebSockets settings.

### Try it locally with Aspire

[`samples/Widgt.AppHost`](https://github.com/mattchanner/widgt/tree/master/samples/Widgt.AppHost) starts two servers
behind a load balancer, with PostgreSQL, Azurite and Redis in containers, the dashboard sample and the sample
widgets, using one command:

```bash
dotnet run --project samples/Widgt.AppHost
```

Its README lists what to try. It opens management to anyone, so it's for your own machine only.

### Moving an existing server to several instances

The new PostgreSQL database starts empty, and widgets deployed before the switch aren't in blob storage. After
switching, **deploy each widget again** through any instance. Until then, an instance keeps serving the widgets it
already had on its own disk (it logs a warning for each), but other instances don't have them. Versions archived
before the switch aren't carried over: the version list starts with the first deploy after it.

### Deploying the same widget at once

Two deploys of the same widget at the same moment on different instances both succeed: the one saved last wins, the
other is kept as an archived version, and every instance ends up serving the winner.

## Upgrading from 1.x

See [Migrating from 1.x](migrating-from-1.x.md).
