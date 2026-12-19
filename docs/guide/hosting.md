# Adding Widgt to your app

`src/Widgt.Server` is a small ASP.NET Core app, and most of it is two calls into `Widgt.AspNetCore`. You can make the
same calls in your own app to host widgets beside your own endpoints.

## The two calls

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddWidgt(builder.Configuration);                          // options, deployer, hub, auth, CORS
builder.Services.AddWidgtSqlite("Data Source=data/widgt.db");             // where widget records are kept

var app = builder.Build();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapWidgt();                                                            // files, features, API and hub

await app.Services.MigrateWidgtDatabaseAsync();
app.Run();
```

`AddWidgt` reads the `Widgt` section of configuration, as described in [Configuration](configuration.md), and checks
it at start up. `MapWidgt` maps:

- widget files at `/widgt/{slug}/…`,
- feature files at `/features`,
- the REST API at `/api/widgt`,
- the SignalR hub at `/hubs/widgt`.

The API and hub paths are parameters of `MapWidgt`. The file prefixes are `Widgt:WidgetPathPrefix` and
`Widgt:FeaturePathPrefix`.

Call `UseCors`, `UseAuthentication` and `UseAuthorization` before `MapWidgt`: the API uses them for its
[keys](managing-widgets.md#api-keys) and [allowed origins](configuration.md#security). Your own authentication
schemes are unaffected. Management endpoints use Widgt's API key scheme through a policy named `WidgtManagement`.

## Storing widget records

Deployed files live in `Widgt:DeployDirectory`. Records of what's deployed, with names, descriptions and so on, live
in an `IWidgetRepository`:

| Registration | |
| --- | --- |
| *(none)* | In memory. Fine for tests. A restart forgets the widgets, though their files stay on disk. |
| `AddWidgtSqlite(connectionString)` | SQLite, through Entity Framework Core. |
| `AddWidgtDbContext(options => …)` | Any EF Core provider, such as `options.UseNpgsql(…)` or `options.UseSqlServer(…)`. |
| Your own `IWidgetRepository` | Register it after `AddWidgt`. |

`MigrateWidgtDatabaseAsync` creates the database or brings it up to date. The migrations in `Widgt.Data` are
generated for SQLite. With a different provider, generate migrations for it in your own project, or create the
schema with `Database.EnsureCreatedAsync()`.

## More than one instance

Three opt-in packages let several instances of your app share widgets. Each is its own package, so an app that
runs one instance doesn't take Azure, Redis or PostgreSQL dependencies.

| Package | Registration | |
| --- | --- | --- |
| `Widgt.Data.PostgreSql` | `AddWidgtPostgreSql(connectionString)` | Widget records in PostgreSQL. Brings its own migrations, so `MigrateWidgtDatabaseAsync` works. |
| `Widgt.Storage.AzureBlobs` | `AddWidgtAzureBlobs(configuration)` | Every revision in Azure Blob Storage. Reads `Widgt:AzureBlobs`. |
| `Widgt.Redis` | `AddWidgtRedis(configuration)` | Change notices and the SignalR backplane over Redis. Reads `Widgt:Redis`. |

```csharp
builder.Services.AddWidgt(builder.Configuration);
builder.Services.AddWidgtPostgreSql(builder.Configuration.GetConnectionString("WidgtPostgreSql")!);
builder.Services.AddWidgtAzureBlobs(builder.Configuration);
builder.Services.AddWidgtRedis(builder.Configuration);
```

Use all three together. See [Deployment](deployment.md#more-than-one-instance) for how instances keep in step.

## Server side scripts

To run [server side features](server-features.md), add the Smolt handler. You can set its limits in code as well as in
configuration:

```csharp
builder.Services.AddWidgtSmolt(limits => limits.Timeout = TimeSpan.FromSeconds(1));
```

## Telemetry

Widgt reports traces and metrics through .NET's built in `ActivitySource` and `Meter`, both named
`WidgtTelemetry.Name` (`"Widgt"`), so it adds no dependency. To collect them with OpenTelemetry:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(WidgtTelemetry.Name))
    .WithMetrics(m => m.AddMeter(WidgtTelemetry.Name));
```

[Running in production](deployment.md#monitoring) lists the instruments.

## Reacting to deployments

Implement `IWidgetLifecycleListener` to run code when a widget is deployed or removed, for example to warm a cache or
write an audit record. The SignalR notifications are sent by a listener like this.

```csharp
public sealed class AuditListener(ILogger<AuditListener> logger) : IWidgetLifecycleListener
{
    public Task OnDeployedAsync(WidgetModel widget, CancellationToken cancellationToken)
    {
        logger.LogInformation("Deployed {Id} as {Slug}", widget.Widget.WidgetId, widget.Slug);
        return Task.CompletedTask;
    }

    public Task OnUndeployedAsync(WidgetModel widget, CancellationToken cancellationToken)
    {
        logger.LogInformation("Removed {Slug}", widget.Slug);
        return Task.CompletedTask;
    }
}

builder.Services.AddSingleton<IWidgetLifecycleListener, AuditListener>();
```

## Deploying from code

`IWidgetDeployer` is what the API calls. Use it directly to deploy packages from a background job or an admin page
of your own:

```csharp
app.MapPost("/admin/install-defaults", async (IWidgetDeployer deployer, CancellationToken ct) =>
{
    foreach (var file in Directory.EnumerateFiles("defaults", "*.wgt"))
    {
        await using var package = File.OpenRead(file);
        await deployer.DeployAsync(package, ct);
    }
    return Results.NoContent();
}).RequireAuthorization("Admin");
```

To deploy a folder of packages at start up, set `Widgt:SeedDirectory`. Packages whose widget is already deployed are
skipped.

The [API reference](../api/index.md) lists every public type.
