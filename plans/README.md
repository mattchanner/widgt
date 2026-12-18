# Widgt improvement plans

One plan per improvement. Each produces working, tested software on its own and lands as its own pull request.
They live here rather than under `docs/` because DocFX publishes every Markdown file in `docs/`.

| # | Plan | Depends on | Size |
| --- | --- | --- | --- |
| 0 | [Browser test harness](2026-12-18-00-browser-tests.md) | — | S |
| 1 | [The W3C `widget` object and preferences](2026-12-18-01-widget-object.md) | 0 | M |
| 2 | [Enforce `<access origin>` with a per-widget CSP](2026-12-18-02-access-policy.md) | — | S |
| 3 | [`<widgt-widget>` host component](2026-12-18-03-host-component.md) | 0 | M |
| 4 | [Widgets asking the host: resize, open link, theme](2026-12-18-04-host-requests.md) | 0, 3 | M |
| 5 | [Declared pub/sub topics](2026-12-18-05-declared-topics.md) | 0, 3 | S |
| 6 | [`widgt` command line tool](2026-12-18-06-cli.md) | — | M |
| 7 | [Scale-out: blob storage, Redis, PostgreSQL (opt-in extensions)](2026-12-18-07-scale-out.md) | — | L |
| 8 | [OpenTelemetry](2026-12-18-08-telemetry.md) | — | S |
| 9 | [Admin page](2026-12-18-09-admin-page.md) | 0 | M |
| 10 | [Aspire environment: a real system locally](2026-12-18-10-aspire.md) | 7, 8 | M |
| 11 | [Code hygiene: warnings as errors, CSharpier, Husky.Net hook](2026-12-18-11-code-hygiene.md) | — | S |

Suggested order: 11, 0, 2, 8, 1, 3, 4, 5, 9, 6, 7, 10.

- Code hygiene first: its reformat touches nearly every file and would otherwise conflict with everything else.
- Then the browser test harness, which plans 1, 3, 4, 5 and 9 test with.
- Then the small security and observability wins (access policy, telemetry).
- Then the widget object, and the host component before the features that build on it.
- The CLI and scale-out are the largest and touch the least, so they come late; the Aspire environment needs both
  (and telemetry), so it comes last.

## Decisions that apply to every plan

- .NET 10, C# latest, central package management (`Directory.Packages.props`), `TreatWarningsAsErrors`, xUnit v3 on
  Microsoft.Testing.Platform (`dotnet test --solution Widgt.slnx`).
- Every source file starts with the two SPDX/copyright lines the repository already uses.
- The core libraries (`Widgt.Core`, `Widgt.AspNetCore`, `Widgt.Contracts`, `Widgt.Client`, `Widgt.Data`) gain **no**
  new third-party dependencies. Anything that needs one (Azure, Redis, PostgreSQL, OpenTelemetry exporters,
  System.CommandLine, Playwright, Aspire) goes in its own project that an app opts into.
- Browser-side scripts are plain ES2020 with no build step, served by Widgt from embedded resources under
  `{WidgetPathPrefix}/_host/` (for host pages) or `{WidgetPathPrefix}/_runtime/` (for widget pages). No slug can
  start with `_`, so these paths never reach a widget.
- New user-facing behaviour gets a guide page in `docs/guide/` (added to `docs/guide/toc.yml`), and the DocFX build
  (`dotnet docfx docs/docfx.json --warningsAsErrors`) stays clean.
- Copy follows the docs' existing voice: plain verbs, sentence case, no marketing.
