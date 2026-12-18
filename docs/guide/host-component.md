# Embedding with one tag

The quickest way to put a widget in a page is the `<widgt-widget>` element. Load its script from your Widgt server,
then add one tag per widget:

```html
<script src="https://widgets.example.com/widgt/_host/widgt-widget.js"></script>

<widgt-widget server="https://widgets.example.com" slug="example-org-widgt-life"></widgt-widget>
```

The element fetches the widget's details from the API and frames its start page at the size its manifest declares. The
frame is sandboxed. When the widget is redeployed, the element reloads it. When the widget is removed, the element says
so. Widgets on the same page can [message each other](pubsub.md) without any setup.

If your page is on a different origin from the Widgt server, add the page's origin to `Widgt:Security:CorsOrigins`, as
for any [embedding app](embedding.md#list-the-widgets). The script itself loads from any origin.

## Attributes

| Attribute | |
| --- | --- |
| `server` | The Widgt server's address. Required. |
| `slug` | The widget's slug, as the API and the server's own page show it. Required. Changing it shows the other widget. |
| `lang` | A language, such as `fr`: the server then serves that language's copy of the widget's files. |
| `width`, `height` | A size in pixels, instead of the manifest's. Without either, the widget gets 300 × 200. |
| `sandbox` | The frame's sandbox. The default is `allow-scripts allow-same-origin allow-forms allow-popups`. |
| `live` | `live="false"` stops the element following redeployments and removals. |
| `min-width`, `min-height`, `max-width`, `max-height` | Limits for a widget that [resizes itself](pubsub.md#asking-the-host). The minimums are 50 unless set; the maximums are the window's size unless set. A new widget (another `slug`) starts from its own size again. |
| `theme`, `accent` | What `widgt.host.theme()` tells widgets: `theme` is `light` or `dark` (without it, the browser's colour scheme), and `accent` a colour. The page's theme is its first element's; changing it tells every widget on the page. |

The element is `inline-block`, and the frame fills it, so your own CSS can size and place the element like an image.

## Events

Each event bubbles, and its `detail.widget` is the widget as the API describes it.

| Event | When |
| --- | --- |
| `widgt-load` | The widget's page has loaded. |
| `widgt-updated` | The widget was redeployed, and the element has reloaded it. |
| `widgt-removed` | The widget was removed from the server. The element shows a note instead. |
| `widgt-error` | The widget couldn't be shown: `detail.message` says why, such as an unknown slug or an unreachable server. |
| `widgt-resize` | The widget asked to be resized: `detail.width` and `detail.height` are the size applied. |

```js
document.addEventListener("widgt-error", (event) => console.warn(event.detail.message));
```

## From script

The element's `widget` property holds the widget's details once loaded, `frame` is its `<iframe>`, and `reload()` loads
it again. `liveConnected` is true once the element is following redeployments.

The page shares one pub/sub broker with its widgets, `WidgtHost.broker`, so it can take part too:

```js
WidgtHost.broker.subscribe("life.state", (data) => console.log("Life:", data));
WidgtHost.broker.publish("theme", "dark");
```

Widgets can ask the page to resize them, open a link or tell them the theme; see
[Asking the host](pubsub.md#asking-the-host). To answer differently, register your own handler:
`WidgtHost.broker.handle("openLink", ({ url }) => { /* ... */ })`.

Don't also create a broker with `WidgtPubSub.createBroker()` on a page that uses the element: messages would be
delivered twice.

The dashboard sample (`samples/Widgt.Dashboard`) is built on the element.
