// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer
//
// <widgt-widget server="https://widgets.example.com" slug="example-org-widgt-life"></widgt-widget>
//
// Embeds a deployed widget in any page: sizes its frame from the manifest, picks the language, sandboxes it, reloads it
// when it is redeployed, and joins the page's pub/sub broker. Load it with
// <script src="https://widgets.example.com/widgt/_host/widgt-widget.js"></script>.
//
// Attributes: server and slug (required), lang, sandbox, width, height, live ("false" turns reloading off).
// Events (bubbling, detail.widget is the widget as the API describes it): widgt-load, widgt-updated, widgt-removed,
// widgt-error (detail.message says what went wrong).
(function () {
  "use strict";

  if (customElements.get("widgt-widget")) return;

  const defaultSandbox = "allow-scripts allow-same-origin allow-forms allow-popups";
  const defaultSize = { width: 300, height: 200 };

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

  function positive(value) {
    const number = Number(value);
    return value != null && value !== "" && Number.isFinite(number) && number > 0 ? number : null;
  }

  class WidgtWidget extends HTMLElement {
    static get observedAttributes() {
      return ["server", "slug", "lang", "sandbox", "width", "height", "live"];
    }

    #root;
    #size;
    #frame = null;
    #widget = null;
    // Bumped on every load and disconnect, so a slow answer for an old slug or server is ignored.
    #generation = 0;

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

    connectedCallback() {
      this.#load();
    }

    disconnectedCallback() {
      this.#generation++;
    }

    attributeChangedCallback(name, oldValue, newValue) {
      if (!this.isConnected || oldValue === newValue) return;
      if (name === "width" || name === "height") {
        this.#applySize();
      } else if (name === "sandbox") {
        if (this.#frame) this.#load();
      } else if (name !== "live") {
        this.#load();
      }
    }

    /** Fetches the widget again and reloads its frame. */
    reload() {
      return this.#load();
    }

    #applySize() {
      const widget = this.#widget || {};
      const width = positive(this.getAttribute("width")) ?? positive(widget.width) ?? defaultSize.width;
      const height = positive(this.getAttribute("height")) ?? positive(widget.height) ?? defaultSize.height;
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

    async #load() {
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
        this.#fail(`No widget called "${slug}" is deployed on ${base.origin}.`);
        return;
      }
      if (!response.ok) {
        this.#fail(`${base.origin} answered ${response.status} when asked for "${slug}".`);
        return;
      }

      const widget = await response.json();
      if (generation !== this.#generation) return;
      this.#show(widget, base);
    }

    #show(widget, base) {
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
      frame.addEventListener("load", () => this.#emit("widgt-load", { widget: this.#widget }));
      frame.src = frameUrl(widget, base, this.getAttribute("lang")).toString();

      this.#frame?.remove();
      this.#frame = frame;
      this.#root.append(frame);
    }
  }

  customElements.define("widgt-widget", WidgtWidget);
})();
