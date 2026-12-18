# Declared Pub/Sub Topics Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A widget declares in `config.xml` which topics it publishes and subscribes to; the broker enforces it without the host writing an `allow` function, and the API and dashboard show which widgets work together.

**Architecture:** Declarations are `<param>` elements on the existing feature request (no new manifest elements). The server parses them into the widget's feature parameters (already stored), and `WidgetDto` gains a `PubSub` property. The broker can't trust anything a widget's own page says, so it gets declarations from the server: `<widgt-widget>` passes the `WidgetDto` it already fetched; other hosts pass a `declarations` callback.

**Tech Stack:** Existing parser and DTOs; plain JS.

**Spec:** [README](README.md); plan 3 for the component.

## Global Constraints

- See [README](README.md#decisions-that-apply-to-every-plan).
- Manifest, exactly:
  ```xml
  <feature name="http://widgt.com/pubsub">
    <param name="publishes" value="life.state"/>
    <param name="subscribes" value="life.command host.theme"/>
  </feature>
  ```
  Values are space-separated patterns; several `<param>`s with the same name add up. A pattern is an exact topic, `prefix.*` (any topic starting with `prefix.`), or `*` (anything).
- No `publishes`/`subscribes` params at all → the widget is **unrestricted** (today's behaviour, so existing widgets keep working). Any param present → both directions are enforced, and a missing direction means none.
- Subscribing to `*` needs a declared `*` in `subscribes`.
- Host replies (plan 4 requests) aren't topics and aren't affected.
- `WidgetDto.PubSub` is `PubSubDeclarationDto? ` = `null` when the widget doesn't request the feature, else `{ Publishes: string[], Subscribes: string[], Restricted: bool }`.

## Review Focus

- Patterns with odd characters (`a b` is two patterns; `**`, `.*` alone, `life.*.x`): only the three pattern forms are valid; others are ignored with a deploy warning, never treated as wildcards.
- A widget that declares `subscribes="life.*"` and subscribes to `life.state`: allowed; subscribing to `lifestyle`: refused (prefix match is on `life.`, with the dot).
- Declarations change on redeploy: the component refetches the DTO on `WidgetDeployed`, so the broker uses the new rules after the reload.
- A host using the bare broker without `declarations`: unchanged behaviour (everything allowed unless its own `allow` says otherwise).
- A refused publish or subscribe is silent to the widget today; log it once per widget and topic to the host page's console so authors can see why messages don't arrive.

---

### Task 1: Parse and expose declarations

**Files:**
- Create: `src/Widgt.Core/Features/PubSubDeclaration.cs`
- Modify: `src/Widgt.Contracts/Contracts.cs` (`PubSubDeclarationDto`, new trailing `WidgetDto` parameter `PubSubDeclarationDto? PubSub = null` so existing callers compile)
- Modify: `src/Widgt.AspNetCore/WidgtApi.cs` (fill it)
- Modify: `src/Widgt.Core/Packaging/WidgetValidator.cs` (warnings for invalid patterns)
- Test: `tests/Widgt.Core.Tests/Features/PubSubDeclarationTests.cs`, `tests/Widgt.Server.Tests/ServerTests.cs`

**Interfaces:**
- Produces: `public sealed record PubSubDeclaration(IReadOnlyList<string> Publishes, IReadOnlyList<string> Subscribes, bool Restricted)` with
  - `public static PubSubDeclaration? From(Widget widget)` (null when the feature isn't requested)
  - `public static bool IsValidPattern(string pattern)`
  - `public bool CanPublish(string topic)`, `public bool CanSubscribe(string topic)` (the matching rules above; C# twin of the JS, used by tests to pin semantics)

- [ ] **Step 1: Failing tests:** `Undeclared_widgets_are_unrestricted`; `Declared_widgets_are_restricted_both_ways` (only `publishes` given → `CanSubscribe("x")` false); `Prefix_patterns_match_on_the_dot` (`life.*` matches `life.state`, not `lifestyle`, not `life`); `Star_matches_everything`; `Invalid_patterns_are_ignored_and_warned` (`**`, `.*`, `life.*.x`); API test `Lists_pubsub_declarations` (deploy a widget with the manifest above → `pubSub.publishes == ["life.state"]`, `restricted == true`).
- [ ] **Step 2–4:** run, implement, run.
- [ ] **Step 5: Commit** `feat: parse and expose declared pub/sub topics`

### Task 2: Enforce in the broker and component

**Files:**
- Modify: `src/Widgt.AspNetCore/Content/pubsub-host.js` (option `declarations(widgetName) → { publishes, subscribes, restricted } | null`; checked before `allow`)
- Modify: `src/Widgt.AspNetCore/Content/widgt-widget.js` (supplies declarations from each element's `WidgetDto`, keyed by slug)
- Test: `tests/Widgt.Browser.Tests/DeclaredTopicsTests.cs`

- [ ] **Step 1: Failing tests** (two test widgets, one declaring `publishes="a.*"`, one declaring `subscribes="a.x"`): `Declared_messages_flow` (publish `a.x` arrives); `Undeclared_publish_is_dropped` (publish `b.x` doesn't arrive at a `*` subscriber); `Undeclared_subscribe_is_refused`; `Refusals_are_logged_once` (console message `Widgt pub/sub: example-… may not publish "b.x" (not declared in config.xml).` appears exactly once after two attempts).
- [ ] **Step 2–4:** run, implement, run.
- [ ] **Step 5: Samples:** Life declares `publishes="life.state"` `subscribes="life.command host.theme"`; Messages declares `publishes="*"` `subscribes="*"`. Repack. The dashboard's details panel lists "Publishes" and "Subscribes" when `pubSub` is present.
- [ ] **Step 6: Docs:** `docs/guide/pubsub.md` → "Declaring topics" (manifest, patterns, unrestricted vs restricted, the `declarations` option); remove the hand-written `allow` example's claim that it's the only way.
- [ ] **Step 7: Commit** `feat: the broker enforces declared topics`
