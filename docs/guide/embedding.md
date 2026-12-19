# Embedding widgets

Widgt serves widgets. Showing them is up to your app: a portal, an intranet home page, a kiosk or a dashboard. This
page covers the parts every such app needs, and the dashboard sample in the repository puts them together.

## The short way

The [`<widgt-widget>` element](host-component.md) does everything on this page for one widget: one script tag and one
element tag. Read on to build it yourself, or to see what the element does for you.

## List the widgets

Fetch the list from the API. Send the language you want the names in:

```js
const server = "https://widgets.example.com";
const response = await fetch(`${server}/api/widgt`, { headers: { "Accept-Language": "fr" } });
const widgets = await response.json();
```

If your app runs on a different origin from Widgt, which is the [safer arrangement](hosting-untrusted-widgets.md),
add your app's origin to `Widgt:Security:CorsOrigins`:

```json
{ "Widgt": { "Security": { "CorsOrigins": [ "https://app.example.com" ] } } }
```

## Show a widget

Put each widget in an `<iframe>` at the size its manifest asks for:

```js
function frameFor(widget, language) {
  const frame = document.createElement("iframe");
  frame.title = widget.name;
  frame.width = widget.width ?? 300;
  frame.height = widget.height ?? 200;
  frame.sandbox = "allow-scripts allow-same-origin allow-forms allow-popups";
  frame.src = new URL(withLanguage(widget.startFilePath, widget.slug, language), server);
  return frame;
}
```

The `sandbox` attribute stops a widget from navigating your page, opening dialogs or downloading files without asking.
`allow-same-origin` is only safe here because the widget comes from a **different origin** from your app. Read
[Hosting untrusted widgets](hosting-untrusted-widgets.md) before you choose these flags.

## Choose the language

The browser sends its own language with every request the frame makes. To show a widget in a language the user picked
in your app, put `locales/{language}/` after the slug, as described in [Localization](localization.md):

```js
function withLanguage(path, slug, language) {
  if (!language) return path;
  const prefix = `/${slug}/`;
  const at = path.indexOf(prefix) + prefix.length;
  return `${path.slice(0, at)}locales/${language}/${path.slice(at)}`;
}
```

`/widgt/example-org-widgt-world-clocks/index.html` becomes
`/widgt/example-org-widgt-world-clocks/locales/fr/index.html`. Everything the page loads by relative URL keeps the
language.

## Live updates

The server announces every deployment, redeployment, rollback and removal on a SignalR hub at `/hubs/widgt`. Clients
only listen; they can't send anything.

| Message | Arguments | When |
| --- | --- | --- |
| `WidgetDeployed` | `id`, `slug` | A widget was deployed, redeployed or rolled back |
| `WidgetUndeployed` | `id`, `slug` | A widget was removed |

From a browser, with the [SignalR JavaScript client](https://www.npmjs.com/package/@microsoft/signalr):

```js
const hub = new signalR.HubConnectionBuilder()
  .withUrl(`${server}/hubs/widgt`, {
    skipNegotiation: true,
    transport: signalR.HttpTransportType.WebSockets,
    withCredentials: false,
  })
  .withAutomaticReconnect()
  .build();

hub.on("WidgetDeployed", (id, slug) => reloadFrame(slug));
hub.on("WidgetUndeployed", (id, slug) => markRemoved(slug));
await hub.start();
```

Reload a frame by setting its `src` again with a new query string, so the browser doesn't use its cached copy. The
hub is covered by the same CORS origins as the API. `withCredentials: false` is needed when the origins differ,
because Widgt's CORS policy doesn't allow credentials. `skipNegotiation` with the WebSockets transport connects in one
request, so it works behind a load balancer without sticky sessions (see
[More than one instance](deployment.md#more-than-one-instance)).

From .NET, `WidgtClient.CreateHubConnection` builds the same connection, also over WebSockets without negotiating:

```csharp
var hub = WidgtClient.CreateHubConnection(
    new Uri("https://widgets.example.com/"),
    deployed: (id, slug) => Console.WriteLine($"{slug} was deployed"),
    undeployed: (id, slug) => Console.WriteLine($"{slug} was removed"));

await hub.StartAsync();
```

### Widgets that reload themselves

A widget opened on its own, outside any host, can reload itself when it is redeployed. Ask for the live reload
feature in its manifest:

```xml
<feature name="http://widgt.com/live-reload" required="false"/>
```

The server adds the SignalR client and a short script to the widget's start page. Use it while you develop a widget,
and leave it out of widgets that a host already reloads.

## The dashboard sample

`samples/Widgt.Dashboard` is a working example of everything on this page, in about 300 lines of plain JavaScript
with no build step. It runs on its own origin, lists the widgets in a catalogue, pins them to a board at their
declared size, remembers the board in `localStorage`, has a language picker, follows the hub and runs the
[pub/sub broker](pubsub.md) so widgets can message each other. Pinned widgets
flash when they are redeployed and show when they have been removed.

```bash
dotnet run --project src/Widgt.Server --launch-profile http        # http://localhost:9000
dotnet run --project samples/Widgt.Dashboard --launch-profile http # http://localhost:9010
```

Its `app.js` is the place to start if you're writing your own host. The
[source is on GitHub](https://github.com/mattchanner/widgt/tree/master/samples/Widgt.Dashboard).
