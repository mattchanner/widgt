# Widgets talking to each other

Widgets on the same page can send each other messages. One widget publishes to a topic, and every other widget
subscribed to that topic receives the message. Use it to keep widgets in step, for example a calendar that tells the
others which day is selected, or one widget that controls another.

It has two halves:

- **In each widget**, the `http://widgt.com/pubsub` feature adds `widgt.pubsub.publish` and
  `widgt.pubsub.subscribe`.
- **In the page that shows the widgets**, a small broker passes messages between the iframes. Widgt serves the
  broker, so a host page only has to load it.

Messages travel between windows with `postMessage`. They never go to the server.

## In a widget

Ask for the feature in `config.xml`:

```xml
<feature name="http://widgt.com/pubsub" required="false"/>
```

The server adds a script to the top of the start page, so `widgt.pubsub` is ready before your own scripts run.

```js
const pubsub = window.widgt?.pubsub;   // undefined if the server doesn't have the feature

// Send. data can be anything structured clone copies: strings, numbers, objects, arrays, dates...
pubsub?.publish("calendar.day", { date: "2026-12-18" });

// Receive. Returns a function that ends the subscription.
const unsubscribe = pubsub?.subscribe("calendar.day", (data, message) => {
  console.log(`${message.from} chose ${data.date}`);
});
```

- A topic is any string of 1 to 200 characters. Dotted names such as `calendar.day` keep them tidy, but the dots mean
  nothing to Widgt: topics match exactly.
- Subscribe to `"*"` to receive every topic. You can't publish to `"*"`.
- A widget never receives its own messages.
- With `required="false"`, a widget still deploys on a server without the feature. Check for `window.widgt?.pubsub`
  before you use it, as above. Leave `required` out if the widget is no use without pub/sub.
- Opened on its own, outside a host page, a widget's messages go nowhere and none arrive.

> [!WARNING]
> A widget doesn't know which page hosts it, so whatever it publishes reaches any page that embeds it. Don't publish
> secrets.

### Declaring topics

A widget can say which topics it publishes and subscribes to, with `<param>`s on the feature:

```xml
<feature name="http://widgt.com/pubsub">
  <param name="publishes" value="life.state"/>
  <param name="subscribes" value="life.command host.theme"/>
</feature>
```

- Each value is a space-separated list of patterns, and several `<param>`s with the same name add up.
- A pattern is an exact topic, `prefix.*`, or `*`.
  - `prefix.*` matches any topic that starts with `prefix.`, dot included, so `life.*` matches `life.state` but not
    `lifestyle` or `life`.
  - `*` matches everything. A widget subscribes to `"*"` only if it declares `*` in `subscribes`.
- Anything else, such as `**` or `life.*.x`, is ignored, and the deploy warns about it.

A widget that declares neither is **unrestricted**: it can publish and subscribe to anything, as before. Once it
declares either one, the host page enforces both, and a direction it leaves out means none. Requests to the host
([below](#asking-the-host)) aren't topics, and declarations don't affect them.

The API lists each widget's declarations as `pubSub` (`publishes`, `subscribes` and `restricted`), or `null` when the
widget doesn't use pub/sub. `<widgt-widget>` enforces them for you. With the bare broker, pass them in with the
`declarations` option (see the next section).

When the broker refuses a publish or a subscription, it logs it once to the host page's console. The widget isn't told:
its message just doesn't arrive.

## In the host page

Load the broker from your Widgt server, and create it **before** adding any widget iframes, so it hears each
widget's subscriptions as the widget loads:

```html
<script src="https://widgets.example.com/widgt/_host/pubsub.js"></script>
<script>
  const broker = WidgtPubSub.createBroker();
</script>
```

The script is at `{Widgt:WidgetPathPrefix}/_host/pubsub.js`, which is `/widgt/_host/pubsub.js` by default. It's a
plain script, so a page on any origin can load it without CORS.

Every iframe in the page takes part. `createBroker` takes these options, all optional:

| Option | |
| --- | --- |
| `root` | Only iframes inside this element take part. Defaults to the whole document. |
| `name(frame)` | The name a widget's messages carry as `from`. Defaults to the frame's `data-widgt` attribute, then its `title`, then its URL. |
| `declarations(widget, frame)` | The topics the widget declares, as the API gives them in `pubSub`, or `null`. The broker refuses what they don't cover, before asking `allow`. Take them from your server's API, never from the widget. `<widgt-widget>` supplies them itself. |
| `allow({ action, topic, method, widget, frame })` | Return `false` to refuse. `action` is `"publish"`, `"subscribe"` or `"request"` (with `method` set). Defaults to allowing everything. |
| `onMessage({ topic, data, from })` | Called for every message, for example to log them. |

The page can take part too:

```js
broker.publish("theme", "dark");                       // from is "host"
const stop = broker.subscribe("calendar.day", (data, message) => { /* ... */ });
broker.dispose();                                       // stop brokering
```

### Deciding who can say what

Declared topics are enforced without any code from you. `allow` is for rules of the host's own. For example, to let only the calendar publish `calendar.*` topics:

```js
WidgtPubSub.createBroker({
  allow: ({ action, topic, widget }) =>
    action !== "publish" || !topic.startsWith("calendar.") || widget === "example-com-calendar",
});
```

The broker only accepts messages from iframes in the page. It checks that each message comes from the origin the
frame was loaded from, and posts messages to that origin. A widget in a sandbox without `allow-same-origin` has no
origin of its own, so the broker posts to it with `"*"`.

## Asking the host

A widget can also ask the page that hosts it for something, and get an answer. The page decides: nothing happens
unless it has a handler for what was asked.

```js
// In a widget with the http://widgt.com/pubsub feature
const size = await widgt.host.resize({ height: 400 });  // { width, height }: the size the host applied
await widgt.host.openLink("https://example.com/");      // opens in a new tab
const theme = await widgt.host.theme();                 // { scheme: "light" | "dark", accent? }
widgt.pubsub.subscribe("host.theme", (theme) => { /* the host's theme changed */ });

const answer = await widgt.host.request("calendar.today", { zone: "UTC" });  // anything the page handles
```

Each call returns a promise. It rejects with the host's error message, or with `The host did not answer resize.`
after 10 seconds (an old host page, or one with no broker), or at once with `This widget is not on a Widgt host page.`
when the widget is opened on its own. Call `openLink` from a click: browsers only let a page open a tab soon after the
person did something.

### Built-in answers

[`<widgt-widget>`](host-component.md) answers the three built-in requests:

| Request | What the element does |
| --- | --- |
| `resize` | Sets its size, kept between its `min-width`/`min-height` (50 unless set) and `max-width`/`max-height` attributes (the window's size unless set), in whole pixels, then fires `widgt-resize`. A dimension left out keeps its size. Many requests at once are applied once per animation frame, and each is answered with the size applied. |
| `openLink` | Opens `http:` and `https:` links in a new tab, with `noopener` and `noreferrer`. Anything else, including relative links, is refused: `Only http and https links can be opened.` The widget must have focus (the person clicked in it), and its `sandbox` must include `allow-popups`, as the default does. |
| `theme` | `scheme` is the first element's `theme` attribute (`light` or `dark`), else the browser's colour scheme. `accent` is its `accent` attribute, when it has one. Changes are published on `host.theme`. |

A plain page with its own broker answers nothing until it registers handlers. A widget's size request changes the
element's own size; if the page's CSS sizes the element (as the dashboard sizes its tiles), the page's CSS wins.

Topics starting with `host.` belong to the page: the broker drops widgets' messages on them, so a widget can trust that
`host.theme` came from the page.

### Answering requests yourself

```js
const stop = broker.handle("calendar.today", (params, { widget, frame }) => {
  return { date: new Date().toISOString().slice(0, 10) };   // or a promise
});
```

The handler's result, or what its promise resolves to, is the answer; a throw or a rejection is sent back as the error.
There is one handler per method: registering another replaces it, so a page using `<widgt-widget>` can replace the
built-in ones through `WidgtHost.broker.handle(...)`. `allow` is asked first, with `action: "request"`.

## Try it

The [dashboard sample](embedding.md#the-dashboard-sample) runs the broker. Pin **Game of Life** and **Messages**:

- Messages lists every message on the board. Game of Life publishes `life.state` when it starts, stops or clears,
  and every 50 generations.
- Send `pause`, `play`, `step`, `random` or `clear` to `life.command` from Messages, and Game of Life obeys.

## The protocol

You only need this to write your own broker or widget script. Every message is a plain object with
`protocol: "widgt.pubsub"` and `version: 1`, plus:

| From | `type` | Other fields |
| --- | --- | --- |
| Widget to host | `hello` | None. Sent when a page loads; the host forgets the frame's earlier subscriptions. |
| Widget to host | `subscribe`, `unsubscribe` | `topic` |
| Widget to host | `publish` | `topic`, `data` |
| Host to widget | `message` | `topic`, `data`, `from` |
| Widget to host | `request` | `id` (a string the widget chooses), `method`, `params` |
| Host to widget | `response` | `id`, and `result` or `error: { message }` |
