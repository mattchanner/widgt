# Enforce `<access origin>` with a Per-widget CSP Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** When enabled, a widget can only load from and connect to its own server plus the origins it declares with `<access origin="…" subdomains="…"/>` (W3C [WARP](https://www.w3.org/TR/widgets-access/)), enforced by a Content-Security-Policy header Widgt builds per widget.

**Architecture:** A pure function turns a widget's `AccessRequests` into a CSP string. `WidgetContentHandler` combines it with the existing `Widgt:Security:WidgetContentSecurityPolicy` and sends both on every widget file (browsers enforce every CSP header they receive, so two headers are the intersection, which is what we want). Off by default, so existing widgets keep working; the hosting guide recommends turning it on. Deploy reports a warning for unusable `origin` values.

**Tech Stack:** ASP.NET Core; no new dependencies.

**Spec:** [README](README.md); WARP: `<access origin="*"/>` grants everything; `subdomains="true"` also allows subdomains.

## Global Constraints

- See [README](README.md#decisions-that-apply-to-every-plan).
- Setting: `Widgt:Security:EnforceAccessRequests` (bool, default `false`).
- The policy, exactly (with `{o}` the space-separated allowed sources, empty when none):
  `default-src 'self'; script-src 'self' 'unsafe-inline' 'unsafe-eval' {o}; style-src 'self' 'unsafe-inline' {o}; img-src 'self' data: blob: {o}; font-src 'self' data: {o}; media-src 'self' data: blob: {o}; connect-src 'self' {o}; frame-src 'self' {o}; worker-src 'self' blob:; object-src 'none'; base-uri 'self'; form-action 'self' {o}`
  (`'unsafe-inline'`/`'unsafe-eval'` stay because widgets are existing web apps; this policy is about *where* they talk, not script hygiene.)
- An origin with `subdomains="true"` adds both `https://example.com` and `https://*.example.com`.
- Any `origin="*"` → no access policy at all (the operator's `WidgetContentSecurityPolicy`, if any, still applies).

## Review Focus

- `origin` values that aren't origins (`https://example.com/path`, `example.com`, `javascript:alert(1)`, `https://a.com; script-src *`): never reach the header. Paths are trimmed to the origin; anything else is dropped with a deploy warning. A `;` or space inside a value must be impossible in the output.
- Server-side features (Smolt middleware) answer under the widget's own path, so `'self'` covers them; feature files come from `/features` on the same origin, also `'self'`.
- A widget under a sandbox CSP (`WidgetContentSecurityPolicy = "sandbox allow-scripts"`): `'self'` in the access policy still matches the widget server's URL origin.
- Default ports: `https://example.com:443` normalises to `https://example.com`; `http://localhost:9000` keeps its port.
- Toggling the setting at runtime (`IOptionsMonitor`) takes effect on the next request, with no redeploy.

---

### Task 1: Build the policy

**Files:**
- Create: `src/Widgt.AspNetCore/Security/AccessPolicy.cs`
- Test: `tests/Widgt.Server.Tests/AccessPolicyTests.cs` (the class is `internal`; the project has `InternalsVisibleTo`)

**Interfaces:**
- Produces: `internal static class AccessPolicy` with
  - `public static string? Build(IEnumerable<AccessRequest> requests)` → null when any request is `*`, else the policy above.
  - `public static bool TryNormalizeOrigin(string value, out string origin)` → `scheme://host[:port]` for `http`/`https`/`ws`/`wss` absolute URIs, lowercased host, default port dropped; false otherwise.

- [ ] **Step 1: Failing tests** (`[Theory]` where noted):
  - `No_requests_allows_only_self` → `connect-src 'self';` with nothing after `'self'` (assert the exact full string once, here).
  - `Adds_declared_origins` → `https://api.example.com` appears in `connect-src`, `img-src`, `script-src`.
  - `Subdomains_add_a_wildcard` → both `https://example.com` and `https://*.example.com`.
  - `Wildcard_access_means_no_policy` → `null`.
  - `TryNormalizeOrigin` theory: `https://example.com/path?q` → `https://example.com`; `HTTPS://Example.COM:443` → `https://example.com`; `http://localhost:9000` → itself; `example.com`, `javascript:alert(1)`, `https://a.com; script-src *`, `ftp://x` → false.
  - `Drops_unusable_origins` → policy for `["https://ok.com", "not an origin"]` contains `https://ok.com` and no `not`.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement** with `Uri.TryCreate(value, UriKind.Absolute, out var uri)` and `uri.GetLeftPart(UriPartial.Authority)`; reject any value containing whitespace or `;` before parsing. **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** `feat: build a CSP from a widget's access requests`

### Task 2: Send it, behind a setting

**Files:**
- Modify: `src/Widgt.AspNetCore/WidgtSecurityOptions.cs` (`public bool EnforceAccessRequests { get; set; }` with a doc comment linking the guide)
- Modify: `src/Widgt.AspNetCore/Content/StaticFileResults.cs` (`File(...)` takes `IReadOnlyList<string> contentSecurityPolicies` instead of one string; appends each non-empty one with `headers.Append(HeaderNames.ContentSecurityPolicy, …)`)
- Modify: `src/Widgt.AspNetCore/Content/WidgetContentHandler.cs`, `src/Widgt.AspNetCore/Content/FeatureFileHandler.cs` (pass a one-item list)
- Test: `tests/Widgt.Server.Tests/ServerTests.cs`

- [ ] **Step 1: Failing tests** (deploy a package whose manifest has `<access origin="https://api.example.com"/>`):
  - `Access_requests_are_not_enforced_by_default` → no CSP header containing `connect-src`.
  - `Enforces_access_requests_when_enabled` (server built with `Widgt:Security:EnforceAccessRequests=true`) → a CSP header contains `connect-src 'self' https://api.example.com`.
  - `Keeps_the_operator_policy_alongside` (both settings) → two CSP header values, one `sandbox allow-scripts`, one the access policy.
- [ ] **Step 2–4:** run (FAIL), implement, run (PASS); all existing CSP tests still pass.
- [ ] **Step 5: Commit** `feat: enforce access requests when Widgt:Security:EnforceAccessRequests is on`

### Task 3: Warn about unusable origins at deploy

**Files:**
- Modify: `src/Widgt.Core/Packaging/WidgetValidator.cs` (warning `"<access origin=\"{value}\"> is not an origin (scheme://host[:port]) and is ignored."`)
- Test: `tests/Widgt.Core.Tests/Packaging/WidgetValidatorTests.cs` (create if missing)

Validation lives in Core but normalisation in AspNetCore: move `TryNormalizeOrigin` to `src/Widgt.Core/Packaging/OriginNormalizer.cs` (public static) and have `AccessPolicy` call it.

- [ ] **Step 1: Failing test** `Warns_about_an_access_origin_that_is_not_an_origin` → `report.Warnings` contains the exact message for `example.com`; `report.IsValid` stays true.
- [ ] **Step 2–4:** run, implement, run.
- [ ] **Step 5: Docs.** `docs/guide/hosting-untrusted-widgets.md`: new section "Limit where widgets connect" (the setting, what the policy allows, `*`, `subdomains`, that it's off by default and why to turn it on); `docs/guide/configuration.md`: the setting's row; `docs/guide/writing-widgets.md`: declare `<access>` for every outside origin a widget uses.
- [ ] **Step 6: Commit** `feat: warn about access origins Widgt can't use`
