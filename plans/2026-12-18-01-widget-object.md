# The W3C `widget` Object and Preferences Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every deployed widget gets the W3C [Widget Interface](https://www.w3.org/TR/widgets-apis/) `window.widget` object: its metadata and a `preferences` storage area seeded from the `<preference>` elements in `config.xml`, remembered between visits.

**Architecture:** At deploy time `FeatureInjector` already rewrites every start file (and its localized copies). It will also insert, at the very top of `<head>`, a non-executable `<script type="application/json" id="widgt-widget">` holding that copy's localized metadata and preference defaults, followed by `<script src="{WidgetPathPrefix}/_runtime/widget.js">`. The runtime script, an embedded resource in `Widgt.AspNetCore`, reads the JSON and defines `window.widget`. Preferences persist in `localStorage` under `widgt:{slug}:preferences`, falling back to memory when storage is unavailable (opaque-origin sandboxes).

**Tech Stack:** HtmlAgilityPack (already used), embedded resources, plain JS.

**Spec:** [README](README.md); W3C Widget Interface (`widget.author`, `description`, `name`, `shortName`, `version`, `id`, `authorEmail`, `authorHref`, `preferences`, `height`, `width`).

## Global Constraints

- See [README](README.md#decisions-that-apply-to-every-plan).
- Always on: no feature request needed (the spec says every widget has the object). Existing widgets get it on their next deploy or rollback.
- The JSON block must be inert under any CSP (it is `type="application/json"`); the runtime script is same-origin, so `script-src 'self'` allows it.
- Read-only preferences: `setItem`/`removeItem` on them throws `DOMException` named `NoModificationAllowedError`; `clear()` keeps them.

## Review Focus

- A widget whose own script defines `window.widget` before ours runs: ours must run first (top of `<head>`), and a widget overwriting it afterwards is its own business.
- `localStorage` throwing (sandbox without `allow-same-origin`, private mode, quota): preferences still work for the page's lifetime.
- Preference names or values containing `<`, `</script>`, quotes or non-ASCII: the JSON block must not break out of its script element (escape `<` as `\u003c`).
- A localized start page (`locales/fr/index.html`) gets French names; the root page gets the default locale's.
- Rollback restores an older version: its start files get the block too (rollback re-runs injection only if it is missing — see Task 2).

---

### Task 1: Inject the metadata block and runtime script

**Files:**
- Create: `src/Widgt.Core/Features/WidgetRuntimeInjector.cs`
- Modify: `src/Widgt.Core/Features/FeatureInjector.cs` (call the runtime injector for each start file it already visits)
- Modify: `src/Widgt.Contracts/Contracts.cs` (`WidgtProtocol.WidgetRuntimeScript = "_runtime/widget.js"`)
- Test: `tests/Widgt.Core.Tests/Features/WidgetRuntimeInjectorTests.cs`

**Interfaces:**
- Produces: `public static class WidgetRuntimeInjector` with
  - `public const string MetadataElementId = "widgt-widget";`
  - `public static WidgetRuntimeMetadata Describe(Widget localized, string slug)` — `localized` is the widget already passed through `WidgetLocalization.LocalizedTo(...)` for that start file's locale.
  - `public static void Inject(HtmlDocument document, WidgetRuntimeMetadata metadata, string widgetPathPrefix)` — idempotent: replaces an existing block with the same id.
- Produces: `public sealed record WidgetRuntimeMetadata(string Slug, string Id, string Version, string Name, string ShortName, string Description, string Author, string AuthorEmail, string AuthorHref, int? Width, int? Height, IReadOnlyList<WidgetPreferenceDto> Preferences);` and `public sealed record WidgetPreferenceDto(string Name, string Value, bool ReadOnly);` (JSON camelCase via `JsonSerializerDefaults.Web`).

- [ ] **Step 1: Write failing tests**
  - `Inserts_the_metadata_block_and_script_first_in_head` — after `Inject`, `head.ChildNodes` (elements only) start with `script#widgt-widget[type=application/json]` then `script[src="/widgt/_runtime/widget.js"]`.
  - `Escapes_markup_inside_values` — a preference value `</script><b>` serialises with `\u003c`, and the document still parses with exactly one `#widgt-widget`.
  - `Injecting_twice_keeps_one_block`.
  - `Describe_uses_the_localized_name` — `ConfigFiles.Parse("ElementLocalizationName").LocalizedTo("fr")` → `Name` is the French one.
  - `Feature_injection_adds_the_runtime_to_every_start_file` (in `FeatureInjectorTests`): a widget with `locales/fr/index.html` gets the block in both files, each with its own locale's name.
- [ ] **Step 2: Run** `dotnet test --solution Widgt.slnx` — FAIL.
- [ ] **Step 3: Implement.** Serialise with `JsonSerializer.Serialize(metadata, JsonSerializerOptions.Web)` then `.Replace("<", "\\u003c")`. Insert with `head.PrependChild` (script first, then block, so the block ends up first).
- [ ] **Step 4: Run** — PASS. All existing injector tests still pass (their expected `<head>` contents now include the two runtime nodes; update those assertions to look past them rather than deleting them).
- [ ] **Step 5: Commit** `feat: give every widget page its W3C metadata`

### Task 2: Rollback keeps the runtime

**Files:**
- Modify: `src/Widgt.Core/Deployment/WidgetDeployer.cs` (`RollbackAsync`: after `CopyDirectory`, run `featureInjector.Inject(widget, staging)` so versions archived before this plan gain the block; injection is idempotent)
- Test: `tests/Widgt.Core.Tests/Deployment/WidgetDeployerTests.cs`

- [ ] **Step 1: Failing test** `Rollback_adds_the_runtime_to_an_old_version` — write a version directory by hand without the block, roll back, assert the live `index.html` contains `id="widgt-widget"`.
- [ ] **Step 2–4:** run (FAIL), implement, run (PASS).
- [ ] **Step 5: Commit** `fix: rolled back widgets get the runtime too`

### Task 3: Serve and write the runtime script

**Files:**
- Create: `src/Widgt.AspNetCore/Content/widget-runtime.js` (embedded as `Widgt.AspNetCore.widget-runtime.js`)
- Modify: `src/Widgt.AspNetCore/Content/HostScripts.cs` (add `public static IResult WidgetRuntime(HttpContext context)`, same headers as `PubSub`), `src/Widgt.AspNetCore/WidgtEndpointRouteBuilderExtensions.cs` (map `{prefix}/_runtime/widget.js`), `src/Widgt.AspNetCore/Widgt.AspNetCore.csproj`
- Test: `tests/Widgt.Server.Tests/WidgetRuntimeTests.cs`, `tests/Widgt.Browser.Tests/WidgetObjectBrowserTests.cs`

**Interfaces:**
- Produces (JS): `window.widget` with read-only `id, version, name, shortName, description, author, authorEmail, authorHref`; `width`/`height` getters returning `window.innerWidth`/`innerHeight`; `preferences` implementing `length`, `key(i)`, `getItem(name)`, `setItem(name, value)`, `removeItem(name)`, `clear()`. Values are strings (`String(value)`), as in Web Storage.
- Storage key: `widgt:{slug}:preferences`, value a JSON object of overrides only (defaults always come from the block, so a redeploy with new defaults shows them unless the user changed that preference).
- Fires `window.dispatchEvent(new StorageEvent("storage", { key, oldValue, newValue }))`-style notification? **No** — YAGNI; not in this plan.

- [ ] **Step 1: Failing server test** `Serves_the_widget_runtime` — 200, `text/javascript`, body contains `"widgt-widget"`, has an ETag.
- [ ] **Step 2: Failing browser tests** (deploy a test package whose `config.xml` has `<preference name="city" value="London"/>` and `<preference name="mode" value="fixed" readonly="true"/>`):
  - `Exposes_the_manifest` — `widget.name`, `widget.version`, `widget.preferences.getItem("city") === "London"`.
  - `Remembers_a_changed_preference_after_reload` — `setItem("city","Paris")`, reload, `getItem("city") === "Paris"`.
  - `Refuses_to_change_a_read_only_preference` — `setItem("mode","x")` throws `NoModificationAllowedError`; `clear()` leaves `mode` and resets `city` to `London`.
  - `Works_without_local_storage` — frame sandboxed `allow-scripts` only: `setItem` then `getItem` returns the new value, no exception.
- [ ] **Step 3: Run** — FAIL. **Step 4: Implement** `widget-runtime.js` (IIFE, `"use strict"`, wrap every `localStorage` access in try/catch). **Step 5: Run** — PASS.
- [ ] **Step 6: Use it in a sample:** World clocks reads its city list from `widget.preferences.getItem("cities")` (declare `<preference name="cities" value="London,New York,Tokyo,Sydney"/>`), repack with `pack.cs`.
- [ ] **Step 7: Docs:** `docs/guide/widget-object.md` ("The widget object and preferences"), linked from `writing-widgets.md` and `toc.yml`.
- [ ] **Step 8: Commit** `feat: the W3C widget object, with preferences that persist`
