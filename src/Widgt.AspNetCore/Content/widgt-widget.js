// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer
//
// <widgt-widget server="https://widgets.example.com" slug="example-org-widgt-life"></widgt-widget>
//
// Embeds a deployed widget in any page: sizes its frame from the manifest, picks the language, sandboxes it, reloads it
// when it is redeployed, and joins the page's pub/sub broker. Load it with
// <script src="https://widgets.example.com/widgt/_host/widgt-widget.js"></script>.
//
// Attributes: server and slug (required), lang, sandbox, width, height, live ("false" turns reloading off),
// min-width, min-height, max-width, max-height (limits for widgets resizing themselves), theme ("light" or "dark")
// and accent (a colour), which widgets read with widgt.host.theme().
// Events (bubbling, detail.widget is the widget as the API describes it): widgt-load, widgt-updated, widgt-removed,
// widgt-error (detail.message says what went wrong), widgt-resize (detail: { width, height }, after a widget resized).
//
// Widgets in these elements can ask the page to resize their frame, open a link in a new tab, or tell them the theme.
// The page can answer differently by registering its own handler: WidgtHost.broker.handle("openLink", ...).
(function () {
  "use strict";

  if (customElements.get("widgt-widget")) return;

  const defaultSandbox = "allow-scripts allow-same-origin allow-forms allow-popups";
  const defaultSize = { width: 300, height: 200 };
  const defaultMinimum = 50;

  const styles = `
    :host { display: inline-block; vertical-align: top; }
    :host([hidden]) { display: none; }
    iframe { display: block; width: 100%; height: 100%; border: 0; }
    .note {
      box-sizing: border-box; width: 100%; height: 100%; margin: 0; padding: 0.75em;
      font: 0.9em/1.4 system-ui, sans-serif; color: #5c5850; background: #f4f3ef;
      border: 1px dashed #c9c5bc; overflow: auto;
    }`;

  // The server's base URL, always ending in "/", so API and widget paths resolve under it.
  function baseOf(server) {
    const url = new URL(server, document.baseURI);
    if (!url.pathname.endsWith("/")) url.pathname += "/";
    url.search = "";
    url.hash = "";
    return url;
  }

  // The widget's start page, with locales/{lang}/ after /{slug}/ when a language is chosen.
  function frameUrl(widget, base, lang) {
    const url = new URL(widget.startFilePath, base);
    if (lang) {
      const marker = `/${widget.slug}/`;
      const at = url.pathname.indexOf(marker);
      if (at >= 0) {
        const end = at + marker.length;
        url.pathname = `${url.pathname.slice(0, end)}locales/${encodeURIComponent(lang)}/${url.pathname.slice(end)}`;
      }
    }
    return url;
  }

  // The scripts this file came from: the SignalR client is served next to it.
  const scriptUrl = document.currentScript && document.currentScript.src;

  // Connected elements, so the broker can reach frames inside their shadow roots.
  const elements = new Set();

  // One broker per document, created now, before any widget frame can load. The page can use it too.
  const broker = window.WidgtPubSub
    ? window.WidgtPubSub.createBroker({
        frames: () => [
          ...document.querySelectorAll("iframe"),
          ...Array.from(elements, (element) => element.frame).filter(Boolean),
        ],
        // A widget's declared topics come from the server's description of it, never from the widget itself.
        declarations: (name, frame) => elementOf(frame)?.widget?.pubSub ?? null,
      })
    : null;
  window.WidgtHost = Object.freeze({ broker });

  const resizeRequest = Symbol("resizeRequest");

  // The element whose frame made a request. Handlers are registered once per document, then find their element.
  function elementOf(frame) {
    for (const element of elements) if (element.frame === frame) return element;
    return null;
  }

  // The page's theme: the first connected element's theme and accent attributes, else the browser's colour scheme.
  const darkScheme = window.matchMedia ? window.matchMedia("(prefers-color-scheme: dark)") : null;
  function currentTheme() {
    const owner = elements.values().next().value;
    const attribute = owner?.getAttribute("theme");
    const scheme = attribute === "light" || attribute === "dark" ? attribute : darkScheme?.matches ? "dark" : "light";
    const theme = { scheme };
    const accent = owner?.getAttribute("accent");
    if (accent) theme.accent = accent;
    return theme;
  }

  let lastTheme = null;
  function publishTheme() {
    if (!broker || elements.size === 0) return;
    const theme = currentTheme();
    const text = JSON.stringify(theme);
    if (text === lastTheme) return;
    lastTheme = text;
    broker.publish("host.theme", theme);
  }
  darkScheme?.addEventListener?.("change", publishTheme);

  if (broker) {
    broker.handle("resize", (params, { frame }) => {
      const element = elementOf(frame);
      if (!element) throw new Error("Only a widget in a <widgt-widget> element can be resized.");
      return element[resizeRequest](params || {});
    });
    broker.handle("openLink", (params, { frame }) => {
      const url = params && params.url;
      let parsed = null;
      try {
        // No base URL: a relative link is refused, not resolved against this page. Spaces around it are refused too.
        if (typeof url === "string" && url === url.trim()) parsed = new URL(url);
      } catch {
        parsed = null;
      }
      if (!parsed || (parsed.protocol !== "http:" && parsed.protocol !== "https:")) {
        throw new Error("Only http and https links can be opened.");
      }
      const element = elementOf(frame);
      if (!element) throw new Error("Only a widget in a <widgt-widget> element can open links.");
      // The page opens the tab, so it applies what the widget's own sandbox would have allowed.
      const sandbox = frame.getAttribute("sandbox");
      if (sandbox !== null && !/(^|\s)allow-popups(\s|$)/.test(sandbox)) {
        throw new Error("This widget's sandbox does not allow it to open links.");
      }
      // A click anywhere on the page lets the page open a tab; only a click in this widget should let it.
      if (document.activeElement !== element) throw new Error("A widget can only open a link while it has focus.");
      window.open(parsed.href, "_blank", "noopener,noreferrer");
    });
    broker.handle("theme", () => currentTheme());
  }

  const deployed = Symbol("deployed");
  const undeployed = Symbol("undeployed");
  const connected = Symbol("connected");
  const lost = Symbol("lost");

  let signalRLoading = null;
  function loadSignalR(base) {
    if (window.signalR) return Promise.resolve();
    if (!signalRLoading) {
      signalRLoading = new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = scriptUrl ? new URL("signalr.min.js", scriptUrl).toString() : new URL("widgt/_host/signalr.min.js", base).toString();
        script.onload = () => resolve();
        script.onerror = () => {
          signalRLoading = null;
          reject(new Error("The SignalR client could not be loaded."));
        };
        document.head.append(script);
      });
    }
    return signalRLoading;
  }

  // One hub connection per server, shared by its elements and stopped when the last one leaves. It never gives up:
  // a long-lived page outlasts a server restart, and catches up on what it missed when it reconnects.
  const hubs = new Map();
  const retryDelays = [0, 1000, 2000, 5000];
  const retryPolicy = { nextRetryDelayInMilliseconds: (context) => retryDelays[context.previousRetryCount] ?? 10000 };
  const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

  function join(element, base) {
    const key = base.href;
    let hub = hubs.get(key);
    if (!hub) {
      hub = { elements: new Set(), connection: null, live: false };
      hubs.set(key, hub);
      start(hub, key, base);
    }
    hub.elements.add(element);
    if (hub.live) element[connected](false);
    return key;
  }

  async function start(hub, key, base) {
    const current = () => hubs.get(key) === hub && hub.elements.size > 0;
    for (let attempt = 0; hubs.get(key) === hub; attempt++) {
      try {
        await loadSignalR(base);
        if (!hub.connection) hub.connection = connect(hub, key, base);
        await hub.connection.start();
        if (!current()) {
          hub.connection.stop();
          return;
        }
        hub.live = true;
        // Anything after the first attempt may have missed deployments while the server was away.
        hub.elements.forEach((e) => e[connected](attempt > 0));
        return;
      } catch {
        await wait(retryPolicy.nextRetryDelayInMilliseconds({ previousRetryCount: attempt + 1 }));
      }
    }
  }

  function connect(hub, key, base) {
    const connection = new window.signalR.HubConnectionBuilder()
      .withUrl(new URL("hubs/widgt", base).toString(), {
        // WebSockets straight away: negotiating first needs sticky sessions behind a load balancer.
        skipNegotiation: true,
        transport: window.signalR.HttpTransportType.WebSockets,
        withCredentials: false,
      })
      .withAutomaticReconnect(retryPolicy)
      .build();
    connection.on("WidgetDeployed", (widgetId, slug) => hub.elements.forEach((e) => e[deployed](slug)));
    connection.on("WidgetUndeployed", (widgetId, slug) => hub.elements.forEach((e) => e[undeployed](slug)));
    connection.onreconnecting(() => {
      hub.live = false;
      hub.elements.forEach((e) => e[lost]());
    });
    connection.onreconnected(() => {
      hub.live = true;
      hub.elements.forEach((e) => e[connected](true));
    });
    connection.onclose(() => {
      hub.live = false;
      hub.elements.forEach((e) => e[lost]());
      // Closed by leave() when the last element went; otherwise start again.
      if (hubs.get(key) === hub && hub.elements.size > 0) start(hub, key, base);
    });
    return connection;
  }

  function leave(element, key) {
    const hub = key && hubs.get(key);
    if (!hub) return;
    hub.elements.delete(element);
    if (hub.elements.size === 0) {
      hubs.delete(key);
      hub.connection?.stop();
    }
  }

  function positive(value) {
    const number = Number(value);
    return value != null && value !== "" && Number.isFinite(number) && number > 0 ? number : null;
  }

  function finite(value) {
    return typeof value === "number" && Number.isFinite(value) ? value : null;
  }

  class WidgtWidget extends HTMLElement {
    static get observedAttributes() {
      return [
        "server", "slug", "lang", "sandbox", "width", "height", "live",
        "min-width", "min-height", "max-width", "max-height", "theme", "accent",
      ];
    }

    #root;
    #size;
    #frame = null;
    #widget = null;
    // Bumped on every load and disconnect, so a slow answer for an old slug or server is ignored.
    #generation = 0;
    #hub = null;
    #live = false;
    // The size the widget asked for, which wins over the width and height attributes until they change.
    #requested = { width: null, height: null };
    // Resize requests waiting for the next animation frame: the last one wins, and every one is answered.
    #resizes = null;

    constructor() {
      super();
      this.#root = this.attachShadow({ mode: "open" });
      const style = document.createElement("style");
      style.textContent = styles;
      // :host rules lose to the page's own CSS, so a page can still size the element itself.
      this.#size = document.createElement("style");
      this.#root.append(style, this.#size);
      this.#applySize();
    }

    /** The widget as the API describes it, or null until it has loaded. */
    get widget() {
      return this.#widget;
    }

    /** The widget's frame, or null when there is none. */
    get frame() {
      return this.#frame;
    }

    /** True once the element is listening for redeployments. */
    get liveConnected() {
      return this.#live;
    }

    connectedCallback() {
      elements.add(this);
      this.#load();
      publishTheme();
    }

    disconnectedCallback() {
      this.#generation++;
      elements.delete(this);
      this.#leave();
      publishTheme();
    }

    [resizeRequest](params) {
      const width = finite(params.width);
      const height = finite(params.height);
      if (width === null && height === null) throw new Error("resize needs a width or a height in pixels.");
      return new Promise((resolve) => {
        if (!this.#resizes) {
          this.#resizes = { width: null, height: null, answers: [] };
          // Animation frames stop in a hidden tab; the widget still gets its answer.
          if (document.hidden) setTimeout(() => this.#applyResizes(), 0);
          else requestAnimationFrame(() => this.#applyResizes());
        }
        if (width !== null) this.#resizes.width = width;
        if (height !== null) this.#resizes.height = height;
        this.#resizes.answers.push(resolve);
      });
    }

    #applyResizes() {
      if (!this.#resizes) return;
      const { width, height, answers } = this.#resizes;
      this.#resizes = null;
      const current = this.#currentSize();
      const size = {
        width: this.#clamp(width ?? current.width, "width"),
        height: this.#clamp(height ?? current.height, "height"),
      };
      // Only the dimensions asked for are kept: the other still follows the attribute or the manifest.
      if (width !== null) this.#requested.width = size.width;
      if (height !== null) this.#requested.height = size.height;
      this.#applySize();
      answers.forEach((answer) => answer(size));
      this.#emit("widgt-resize", { width: size.width, height: size.height });
    }

    #forgetResizes() {
      this.#requested = { width: null, height: null };
      if (this.#resizes) {
        const answers = this.#resizes.answers;
        this.#resizes = null;
        const size = this.#currentSize();
        answers.forEach((answer) => answer(size));
      }
    }

    #clamp(value, dimension) {
      const minimum = positive(this.getAttribute(`min-${dimension}`)) ?? defaultMinimum;
      // Without a limit of its own, a widget may grow to the window's size and no further.
      const maximum =
        positive(this.getAttribute(`max-${dimension}`)) ?? (dimension === "width" ? window.innerWidth : window.innerHeight);
      return Math.round(Math.min(Math.max(value, minimum), Math.max(minimum, maximum)));
    }

    #leave() {
      leave(this, this.#hub);
      this.#hub = null;
      this.#live = false;
    }

    [connected](catchUp) {
      this.#live = true;
      // Deployments while disconnected weren't announced: look again, and reload only if something changed.
      if (catchUp) this.#load(true, true);
    }

    [lost]() {
      this.#live = false;
    }

    // Matched on the slug asked for, so a widget that was removed, or wasn't deployed yet, appears when it is.
    [deployed](slug) {
      if (this.getAttribute("slug") === slug) this.#load(true);
    }

    [undeployed](slug) {
      if (this.getAttribute("slug") !== slug || !this.#widget) return;
      const widget = this.#widget;
      this.#generation++;
      this.#widget = null;
      this.#showNote("This widget was removed.");
      this.#emit("widgt-removed", { widget });
    }

    attributeChangedCallback(name, oldValue, newValue) {
      if (!this.isConnected || oldValue === newValue) return;
      if (name === "width" || name === "height") {
        this.#requested[name] = null;
        this.#applySize();
      } else if (name === "theme" || name === "accent") {
        publishTheme();
      } else if (name.startsWith("min-") || name.startsWith("max-")) {
        // Limits apply to the widget's next resize.
      } else if (name === "sandbox") {
        if (this.#frame) this.#load();
      } else {
        this.#load();
      }
    }

    /** Fetches the widget again and reloads its frame. */
    reload() {
      return this.#load();
    }

    #currentSize() {
      const widget = this.#widget || {};
      return {
        width: this.#requested.width ?? positive(this.getAttribute("width")) ?? positive(widget.width) ?? defaultSize.width,
        height: this.#requested.height ?? positive(this.getAttribute("height")) ?? positive(widget.height) ?? defaultSize.height,
      };
    }

    #applySize() {
      const { width, height } = this.#currentSize();
      this.#size.textContent = `:host { width: ${width}px; height: ${height}px; }`;
    }

    #emit(type, detail) {
      this.dispatchEvent(new CustomEvent(type, { bubbles: true, composed: true, detail }));
    }

    #showNote(text) {
      this.#frame?.remove();
      this.#frame = null;
      this.#root.querySelector(".note")?.remove();
      const note = document.createElement("p");
      note.className = "note";
      note.setAttribute("role", "status");
      note.textContent = text;
      this.#root.append(note);
    }

    #fail(message) {
      this.#widget = null;
      this.#showNote(message);
      this.#emit("widgt-error", { widget: null, message });
    }

    async #load(updated = false, onlyIfChanged = false) {
      const generation = ++this.#generation;
      const server = this.getAttribute("server");
      const slug = this.getAttribute("slug");
      if (!server || !slug) {
        this.#fail("<widgt-widget> needs both a server and a slug attribute.");
        return;
      }

      let base;
      try {
        base = baseOf(server);
      } catch {
        this.#fail(`"${server}" is not a server address.`);
        return;
      }
      // Listening starts now, before the widget is found, so one that isn't deployed yet appears when it is.
      this.#listen(base);

      let response;
      try {
        response = await fetch(new URL(`api/widgt/${encodeURIComponent(slug)}`, base), {
          headers: { Accept: "application/json" },
        });
      } catch {
        if (generation !== this.#generation) return;
        this.#fail(
          `Could not reach ${base.origin}. If this page is on another origin, add it to Widgt:Security:CorsOrigins on that server.`
        );
        return;
      }
      if (generation !== this.#generation) return;

      if (response.status === 404) {
        if (onlyIfChanged && !this.#widget) return;
        if (onlyIfChanged && this.#widget) {
          const widget = this.#widget;
          this.#widget = null;
          this.#showNote("This widget was removed.");
          this.#emit("widgt-removed", { widget });
          return;
        }
        this.#fail(`No widget called "${slug}" is deployed on ${base.origin}.`);
        return;
      }
      if (!response.ok) {
        this.#fail(`${base.origin} answered ${response.status} when asked for "${slug}".`);
        return;
      }

      const widget = await response.json();
      if (generation !== this.#generation) return;
      if (onlyIfChanged && this.#widget && this.#widget.deployedAt === widget.deployedAt) return;
      this.#show(widget, base, updated);
    }

    // Joins the server's hub, unless live="false", leaving any other server's.
    #listen(base) {
      const wanted = this.getAttribute("live") !== "false" ? base.href : null;
      if (wanted === this.#hub) return;
      this.#leave();
      if (wanted) this.#hub = join(this, base);
    }

    #show(widget, base, updated) {
      // A different widget starts from its own size, not the one the last widget asked for.
      if (this.#widget?.slug !== widget.slug) this.#forgetResizes();
      this.#widget = widget;
      this.#applySize();
      this.#root.querySelector(".note")?.remove();
      if (!widget.startFilePath) {
        this.#showNote(`${widget.name || widget.slug} has no start page.`);
        return;
      }

      // A new frame for each load: changing a sandbox only applies to the frame's next navigation.
      const frame = document.createElement("iframe");
      frame.title = widget.name || widget.slug;
      frame.dataset.widgt = widget.slug;
      frame.setAttribute("sandbox", this.getAttribute("sandbox") ?? defaultSandbox);
      frame.setAttribute("referrerpolicy", "strict-origin-when-cross-origin");
      let first = true;
      frame.addEventListener("load", () => {
        this.#emit(updated && first ? "widgt-updated" : "widgt-load", { widget: this.#widget });
        first = false;
      });
      const url = frameUrl(widget, base, this.getAttribute("lang"));
      // A new query after a redeploy, so the browser fetches the new files rather than cached ones.
      if (updated) url.searchParams.set("v", widget.deployedAt || String(Date.now()));
      frame.src = url.toString();

      this.#frame?.remove();
      this.#frame = frame;
      this.#root.append(frame);
    }
  }

  customElements.define("widgt-widget", WidgtWidget);
})();
