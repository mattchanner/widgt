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
