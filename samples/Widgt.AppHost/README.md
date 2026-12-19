# Widgt on Aspire

A whole scaled-out Widgt system on your machine, started with one command, for trying things out. It runs the same
shape as a production deployment with [more than one instance](../../docs/guide/deployment.md#more-than-one-instance):

| Resource | What it is |
| --- | --- |
| `widgt-a`, `widgt-b` | Two Widgt servers, each with its own widget folder. |
| `widgt` | A YARP load balancer in front of both. This is the address to use. |
| `postgres` / `widgt-db` | PostgreSQL, holding the record of what's deployed. |
| `storage` / `widgt-blobs` | Azurite, the Azure Storage emulator, holding every revision of every widget. |
| `redis` | Redis, carrying change notices and hub messages between the servers. |
| `dashboard` | The [dashboard sample](../Widgt.Dashboard), pointed at `widgt`. |
| `seed` | Deploys the [sample widgets](../widgets) through `widgt`, skipping any already there, then exits. |

You need the .NET 10 SDK and Docker running.

```bash
dotnet run --project samples/Widgt.AppHost
```

The Aspire dashboard opens in your browser, with a link to each resource. The first start pulls the container images,
which takes a few minutes.

> [!WARNING]
> Management is open to anyone here (`Widgt:Security:AllowAnonymousManagement`), so anything that can reach the ports
> can deploy and remove widgets. This is for trying things out on your own machine. Don't use it as a template for a
> real deployment: see [Running in production](../../docs/guide/deployment.md).

## Things to try

- Open the `dashboard` resource and deploy a widget. Both servers' console logs (in the Aspire dashboard) show it
  arriving: one from the deploy, the other from the change notice.
- Stop `widgt-a` from the Aspire dashboard. The `widgt` address keeps serving from `widgt-b`. Start it again and it
  catches up with anything deployed while it was down.
- Open **Traces** in the Aspire dashboard and find a deploy: its `widgt.deploy` span sits under the HTTP request, tagged
  with the widget's slug. **Metrics** has request counts, script runs and the number of deployed widgets for each server.

## Starting again from nothing

The containers keep their data in Docker volumes, and the servers keep widget files in `samples/Widgt.AppHost/.data`,
so widgets survive a restart. To wipe everything, stop the AppHost, then:

```bash
docker volume rm widgt-azurite widgt-redis widgt-postgres
rm -rf samples/Widgt.AppHost/.data
```

Pass `--Widgt:Ephemeral=true` to start with nothing and keep nothing, as the tests do.

## The container tunnel is off

The `widgt` load balancer runs in a container and forwards to the servers, which run on your machine. Aspire 17.0.2's
container tunnel fails to route to them ("Container tunnel service widgt-a-1 should have valid address at this point"),
so the load balancer never starts. The AppHost turns the tunnel off (`ASPIRE_ENABLE_CONTAINER_TUNNEL=false`), and
containers reach the servers through Docker's host gateway instead. Set the variable to `true` yourself to try the
tunnel again on a later Aspire.
