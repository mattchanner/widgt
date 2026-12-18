# Widgets Asking the Host: Resize, Open Link, Theme Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A widget can ask the page hosting it to resize its frame, open a link, or tell it the host's theme, and gets an answer. The host decides; nothing happens without its handler.

**Architecture:** Request/response on the existing pub/sub channel (`protocol: "widgt.pubsub"`, version stays 1, two new message types). The widget-side script (`features/pubsub/pubsub.js`) gains `widgt.host.request(method, params)` and three helpers. The broker gains `handle(method, handler)` and answers unknown methods with an error. `<widgt-widget>` (plan 3) registers the three built-in handlers and publishes `host.theme` when its `theme` attribute changes.

**Tech Stack:** Plain JS; no server changes beyond the scripts.

**Spec:** [README](README.md); plan 3's component.

## Global Constraints

- See [README](README.md#decisions-that-apply-to-every-plan).
- New messages: widget → host `{ type: "request", id, method, params }`; host → widget `{ type: "response", id, result }` or `{ type: "response", id, error: { message } }`. `id` is a string the widget chooses (counter + random suffix).
- Widget API, exactly:
  - `widgt.host.request(method: string, params?: any): Promise<any>` — rejects with `Error(message)` on an error response, and with `Error("The host did not answer " + method + ".")` after **10 seconds**, or immediately with `Error("This widget is not on a Widgt host page.")` when not framed.
  - `widgt.host.resize({ width?, height? }): Promise<{ width, height }>` → method `"resize"`; resolves with the size actually applied.
  - `widgt.host.openLink(url: string): Promise<void>` → method `"openLink"`.
  - `widgt.host.theme(): Promise<{ scheme: "light" | "dark", accent?: string }>` → method `"theme"`; plus topic `host.theme` carrying the same object whenever it changes (subscribe with `widgt.pubsub.subscribe("host.theme", …)`).
- Broker API: `broker.handle(method, (params, { widget, frame }) => result | Promise<result>)` returns an unregister function; one handler per method (registering again replaces). `allow` (from the pub/sub broker) is asked with `action: "request"` before the handler runs.
- `<widgt-widget>` built-ins:
  - `resize`: clamps to `min-width`/`min-height` (default 50) and `max-width`/`max-height` attributes (default: none), integers only; sets the frame size; returns the applied size. Fires `widgt-resize` (`detail: { width, height }`).
  - `openLink`: only `http:`/`https:` URLs; `window.open(url, "_blank", "noopener,noreferrer")`; anything else → error `"Only http and https links can be opened."`.
  - `theme`: from the element's `theme` attribute (`light`/`dark`) else `matchMedia("(prefers-color-scheme: dark)")`; `accent` from the `accent` attribute if present.

## Review Focus

- A widget firing hundreds of `resize` requests (a layout loop): the component applies at most one per animation frame, answering every request with the size actually applied.
- A request from a frame that navigated to another origin: dropped by the broker's existing origin check (test it).
- `openLink` with `javascript:`, `data:`, relative URLs, or `" https://x"` with leading spaces: refused (`new URL(url)` must parse and the protocol must be in the allow-list).
- Two broker handlers for one method (two components on a page): the component registers the shared handler once per document, then dispatches by `frame` to the right element.
- A host page with the old broker (no `handle`) and a new widget: the widget's request times out with the 10-second message rather than hanging forever.

---

### Task 1: Requests through the broker

**Files:**
- Modify: `src/Widgt.AspNetCore/Content/pubsub-host.js`
- Modify: `src/Widgt.Server/features/pubsub/pubsub.js`
- Test: `tests/Widgt.Browser.Tests/HostRequestTests.cs` (plain host page with `WidgtPubSub.createBroker()` and a test widget whose page calls `widgt.host.request` and writes the outcome into `document.body.dataset.result`)

- [ ] **Step 1: Failing tests:**
  - `A_handled_request_gets_its_result` — host registers `broker.handle("echo", p => p)`; widget requests `("echo", {a: 1})` → result `{"a":1}`.
  - `An_unknown_method_is_an_error` → rejection message `No handler for "nope".`.
  - `A_throwing_handler_is_an_error` → rejection message is the thrown error's message.
  - `A_refused_request_is_an_error` — `allow` returns false for `action: "request"` → `The host refused "echo".`.
  - `Requests_time_out` — broker without a handler for the method and `handle` not supported (simulate by loading a broker stub that ignores requests) → the 10-second message. Use a test-only `widgt.host.timeoutMs = 200` override to keep the test fast; document it as for tests only.
- [ ] **Step 2–4:** run (FAIL), implement, run (PASS).
- [ ] **Step 5: Commit** `feat: widgets can make requests the host answers`

### Task 2: Built-in handlers in `<widgt-widget>`

**Files:**
- Modify: `src/Widgt.AspNetCore/Content/widgt-widget.js` (new attributes `min-width`, `min-height`, `max-width`, `max-height`, `theme`, `accent`; when `theme` or `accent` changes, publish `host.theme` to every frame on the page, because the theme is page-wide; the page's theme is the first connected element's, as documented)
- Test: `tests/Widgt.Browser.Tests/HostRequestTests.cs`

- [ ] **Step 1: Failing tests:** `Resize_changes_the_frame` (request 500×200 → frame is 500×200, `widgt-resize` fired); `Resize_is_clamped` (`max-height="300"`, request 1000 → 300); `Open_link_opens_a_tab` (Playwright `context.WaitForPageAsync` sees the URL); `Open_link_refuses_javascript_urls`; `Theme_follows_the_attribute` (set `theme="dark"` → widget subscribed to `host.theme` receives `{scheme:"dark"}` and `theme()` resolves the same).
- [ ] **Step 2–4:** run, implement, run.
- [ ] **Step 5: Use it:** Messages sample calls `widgt.host.resize({ height: … })` to grow with its log up to 480px; Life reads `theme()` and switches its colours. Repack both with `pack.cs`.
- [ ] **Step 6: Docs:** extend `docs/guide/pubsub.md` with "Asking the host" (API, built-ins, writing your own handler with `broker.handle`, the protocol table rows), and the attributes in `docs/guide/host-component.md`.
- [ ] **Step 7: Commit** `feat: resize, open links and theme for widgets in <widgt-widget>`
