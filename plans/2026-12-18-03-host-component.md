# `<widgt-widget>` Host Component Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Embedding a widget becomes one tag: `<widgt-widget server="https://widgets.example.com" slug="example-org-widgt-life"></widgt-widget>`. The tag sizes the frame from the manifest, picks the language, sandboxes it, reloads it when it is redeployed, and joins the page's pub/sub broker.

**Architecture:** A custom element in a classic script served at `{WidgetPathPrefix}/_host/widgt-widget.js` (an embedded resource in `Widgt.AspNetCore`, like `pubsub.js`). Elements share one per-document runtime per server: one `GET /api/widgt/{slug}` per element, one SignalR hub connection per server, one pub/sub broker per document (created before the first frame). The SignalR browser client is served too, at `{prefix}/_host/signalr.min.js`, so the component needs nothing else. The dashboard sample is rewritten on top of it, which proves it in a real host.

**Tech Stack:** Custom Elements v1, the SignalR JS client (copied from `src/Widgt.Server/features/livereload/signalr.min.js`), plain JS.

**Spec:** [README](README.md).

## Global Constraints

- See [README](README.md#decisions-that-apply-to-every-plan).
- Attributes (all strings): `server` (required, absolute URL), `slug` (required), `lang` (optional; adds the `locales/{lang}/` prefix, as the dashboard does today), `sandbox` (optional; default `allow-scripts allow-same-origin allow-forms allow-popups`), `live` (boolean; default **on**, `live="false"` turns reloads off), `width`/`height` (optional numbers; override the manifest).
- Default size when neither the manifest nor the attributes give one: 300 × 200, as in the dashboard.
- Events (bubbling, `CustomEvent` with `detail.widget` = the `WidgetDto`): `widgt-load` (frame loaded), `widgt-updated` (redeployed and reloaded), `widgt-removed` (undeployed; the element shows a "This widget was removed" note), `widgt-error` (`detail.message`: API unreachable, unknown slug).
- Cross-origin hosts need the host's origin in `Widgt:Security:CorsOrigins` (for the API and hub), the same requirement the dashboard has today; the scripts themselves load cross-origin without CORS.
- Shadow DOM with `:host { display: inline-block }`, the iframe filling it, so host CSS can size and position the element without reaching inside.

## Review Focus

- `slug` changed after the element is connected: the frame navigates to the new widget; the old one's hub subscription is dropped.
- Element removed from the page: its hub listener is removed; the shared connection stops when the last element for that server is gone.
- The API answers 404 (unknown slug) or is unreachable (CORS not configured): `widgt-error` with a message naming `Widgt:Security:CorsOrigins` for the CORS case; the element renders a short inline note, not a blank box.
- Two elements for the same widget on one page: both reload on redeploy; pub/sub treats them as two frames (`from` is the slug for both).
- The broker must exist before any frame loads, even when the first `<widgt-widget>` is in the initial HTML (create it synchronously when the script runs, inside `customElements.define`'s module scope).

---

### Task 1: Serve the scripts

**Files:**
- Create: `src/Widgt.AspNetCore/Content/widgt-widget.js` (stub that defines the element and logs nothing yet)
- Create: `src/Widgt.AspNetCore/Content/signalr.min.js` (copy of the feature's file; add it to `THIRD-PARTY-NOTICES.md` under Widgt.AspNetCore)
- Modify: `src/Widgt.AspNetCore/Content/HostScripts.cs` (generalise: `public static IResult Script(string resourceName)` returning the cached bytes + ETag; keep `PubSub` as a call to it)
- Modify: `src/Widgt.AspNetCore/WidgtEndpointRouteBuilderExtensions.cs` (map `_host/widgt-widget.js` and `_host/signalr.min.js`)
- Modify: `src/Widgt.Contracts/Contracts.cs` (`WidgtProtocol.HostComponentScript = "_host/widgt-widget.js"`, `WidgtProtocol.SignalRScript = "_host/signalr.min.js"`)
- Test: `tests/Widgt.Server.Tests/PubSubTests.cs` → rename to `HostScriptTests.cs`; add `[Theory]` rows for the two new paths (200, `text/javascript`, ETag, 304 on revalidation).

- [ ] Steps: failing theory → implement → pass → commit `feat: serve the host component and SignalR client`.

### Task 2: The element: size, language, sandbox

**Files:**
- Modify: `src/Widgt.AspNetCore/Content/widgt-widget.js`
- Test: `tests/Widgt.Browser.Tests/HostComponentTests.cs`

**Interfaces:**
- Produces (JS): `customElements.define("widgt-widget", WidgtWidget)`; `WidgtWidget` exposes read-only `widget` (the `WidgetDto` or `null`) and `frame` (the `HTMLIFrameElement`), and `reload()`.
- Frame URL: `new URL(dto.startFilePath, server)`, with `locales/{lang}/` inserted after `/{slug}/` when `lang` is set (same algorithm as `frameUrl` in `samples/Widgt.Dashboard/wwwroot/app.js`).

- [ ] **Step 1: Failing browser tests** (host page served by `LiveServer`, server configured with `CorsOrigins` = the live server's own origin):
  - `Sizes_the_frame_from_the_manifest` — Life: the iframe's bounding box is 320 × 360.
  - `Attributes_override_the_size` — `width="400" height="300"` → 400 × 300.
  - `Inserts_the_language_into_the_url` — `lang="fr"` → frame `src` contains `/locales/fr/`.
  - `Sandboxes_the_frame_by_default` — `frame.getAttribute("sandbox")` is the default string.
  - `Reports_an_unknown_slug` — `widgt-error` fires; the element's shadow root contains the text `No widget called`.
- [ ] **Step 2–4:** run (FAIL), implement `connectedCallback`, `attributeChangedCallback` (`observedAttributes`: `server`, `slug`, `lang`, `sandbox`, `width`, `height`), run (PASS).
- [ ] **Step 5: Commit** `feat: <widgt-widget> sizes, localises and sandboxes a widget`

### Task 3: Live reload and pub/sub

**Files:**
- Modify: `src/Widgt.AspNetCore/Content/widgt-widget.js`
- Test: `tests/Widgt.Browser.Tests/HostComponentTests.cs`

**Interfaces:**
- Consumes: `WidgtPubSub.createBroker` (`/widgt/_host/pubsub.js`), `window.signalR` (loaded from `_host/signalr.min.js` if absent).
- Produces: `window.WidgtHost = { broker }` — the shared broker, so the page can `WidgtHost.broker.publish(...)`.

- [ ] **Step 1: Failing tests:**
  - `Reloads_when_the_widget_is_redeployed` — redeploy via the API; `widgt-updated` fires and the frame's `src` gains a new `v=` query.
  - `Shows_a_note_when_the_widget_is_removed` — undeploy; `widgt-removed` fires; the note is visible and the frame is gone.
  - `Live_false_does_not_reload`.
  - `Widgets_in_components_can_message_each_other` — Life and Messages as two `<widgt-widget>` elements; same assertion as the pub/sub harness test.
- [ ] **Step 2–4:** run (FAIL), implement (one `HubConnection` per `server`, reference-counted by connected elements; broker created at script load; frames get `data-widgt=slug`), run (PASS).
- [ ] **Step 5: Commit** `feat: <widgt-widget> reloads on redeploy and joins pub/sub`

### Task 4: Rebuild the dashboard on the component, and document it

**Files:**
- Modify: `samples/Widgt.Dashboard/wwwroot/app.js`, `index.html`, `app.css` (tiles contain `<widgt-widget>`; delete the dashboard's own frame-URL, hub-reload and broker code; keep the catalogue, pinning, language picker and activity log, driven by the element's events)
- Create: `docs/guide/host-component.md` ("Embedding with one tag"), linked from `embedding.md` (new first section pointing to it) and `toc.yml`
- Modify: `README.md` (one line under Features)

- [ ] **Step 1:** rewrite; `app.js` should shrink by roughly the code the component now owns (`frameUrl`, `reloadTile`, `loadScript`, broker creation, the per-tile hub handling).
- [ ] **Step 2:** run the dashboard browser smoke test from plan 0 (add one if missing: pin Life, see the frame) — PASS.
- [ ] **Step 3: Commit** `feat: the dashboard uses <widgt-widget>; document it`
