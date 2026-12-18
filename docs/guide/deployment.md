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
The service is named `widgt`; the other standard `OTEL_*` variables, such as `OTEL_EXPORTER_OTLP_HEADERS`, work too.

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

## One instance

Run one instance of the server. Each instance keeps the list of deployed widgets in memory and sends notifications
only to its own clients, so a second instance wouldn't see widgets deployed through the first until it restarted.

## Upgrading from 1.x

See [Migrating from 1.x](migrating-from-1.x.md).
