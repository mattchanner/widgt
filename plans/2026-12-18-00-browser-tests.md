# Browser Test Harness Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A test project that runs the real server on a real port and drives Chrome, so the browser-side scripts (pub/sub today; the widget object, host component, host requests and admin page later) are tested end to end.

**Architecture:** `tests/Widgt.Browser.Tests` hosts `Program` with Kestrel on `127.0.0.1:0` (WebApplicationFactory's TestServer has no real socket, so browsers can't reach it), serves a tiny host page from a temp directory, and drives Chromium through Microsoft.Playwright. Tests skip, not fail, when no browser is installed, so `dotnet test` keeps working on a fresh clone; CI installs Chromium and runs them.

**Tech Stack:** xUnit v3, Microsoft.Playwright 1.66.1, ASP.NET Core 10.

**Spec:** [README](README.md) and the user's request "plan them all".

## Global Constraints

- See [README: decisions that apply to every plan](README.md#decisions-that-apply-to-every-plan).
- Playwright is a test-only dependency: only `tests/Widgt.Browser.Tests` references it.
- Tests must not need Node.js.

## Review Focus

- A machine without Chromium: every browser test reports **skipped** with a message naming the install command; none fail.
- Port collisions: two test runs at once must not clash (always bind port 0 and read the bound address back).
- A leaked server or browser after a failed test (the fixture disposes both even when a test throws).
- Windows and Linux paths for the host page directory (use `Path.Combine`, no hard-coded separators).
- CI time: Chromium only, installed once per job.

---

### Task 1: Live server fixture

**Files:**
- Create: `tests/Widgt.Browser.Tests/Widgt.Browser.Tests.csproj` (same shape as `Widgt.Server.Tests.csproj`: `OutputType` Exe, xunit.v3, Microsoft.Testing.Extensions.CodeCoverage, `Microsoft.Playwright`, references `src/Widgt.Server` and `tests/Shared/*.cs`)
- Create: `tests/Widgt.Browser.Tests/LiveServer.cs`
- Create: `tests/Widgt.Browser.Tests/LiveServerTests.cs`
- Modify: `Directory.Packages.props` (add `Microsoft.Playwright` 1.66.1), `Widgt.slnx` (add the project)

**Interfaces:**
- Produces: `public sealed class LiveServer : IAsyncLifetime` with
  - `Uri BaseAddress` (e.g. `http://127.0.0.1:53211/`)
  - `string HostPagesDirectory` (served at `/test-host/`, files written by tests)
  - `Task<string> DeployAsync(string packagePath)` → returns the slug
  - `void WriteHostPage(string name, string html)` → page reachable at `BaseAddress + "test-host/" + name`
  - Constructor configures: temp `DeployDirectory`, `FeatureDirectory` = the server's shipped `features` copied to output, `AllowAnonymousManagement=true`, in-memory repository (no `AddWidgtSqlite`: set `ConnectionStrings:Widgt` to a temp SQLite file).

- [ ] **Step 1: Write the failing test**

```csharp
public class LiveServerTests(LiveServer server) : IClassFixture<LiveServer>
{
    [Fact]
    public async Task Serves_the_broker_script_on_a_real_port()
    {
        using var http = new HttpClient { BaseAddress = server.BaseAddress };
        var script = await http.GetStringAsync("/widgt/_host/pubsub.js");
        Assert.Contains("WidgtPubSub", script);
        Assert.NotEqual(0, server.BaseAddress.Port);
    }
}
```

- [ ] **Step 2: Run** `dotnet test --solution Widgt.slnx --filter-class *LiveServerTests` — expect a build failure (`LiveServer` missing).
- [ ] **Step 3: Implement `LiveServer`** with `WebApplicationFactory<Program>` overriding `CreateHost` to call `builder.ConfigureWebHost(w => w.UseKestrel().UseUrls("http://127.0.0.1:0"))`, start the real host, and read the address from `IServerAddressesFeature`. Map `/test-host/{**file}` with `app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(HostPagesDirectory), RequestPath = "/test-host" })` through an `IStartupFilter`.
- [ ] **Step 4: Run the test** — PASS.
- [ ] **Step 5: Commit** `test: add a live server fixture for browser tests`

### Task 2: Browser fixture and the first pub/sub test

**Files:**
- Create: `tests/Widgt.Browser.Tests/Browser.cs`
- Create: `tests/Widgt.Browser.Tests/PubSubBrowserTests.cs`
- Modify: `.github/workflows/ci.yml` (after Build: `pwsh tests/Widgt.Browser.Tests/bin/Release/net10.0/playwright.ps1 install --with-deps chromium` on ubuntu; `install chromium` on windows)

**Interfaces:**
- Consumes: `LiveServer` (Task 1).
- Produces: `public sealed class Browser : IAsyncLifetime` with `Task<IPage> NewPageAsync()`; when `Playwright.CreateAsync()` or `LaunchAsync` throws because the browser is missing, `NewPageAsync` calls `Assert.Skip("Chromium is not installed: pwsh tests/Widgt.Browser.Tests/bin/<config>/net10.0/playwright.ps1 install chromium")`.
- Produces: `[CollectionDefinition("browser")] public sealed class BrowserCollection : ICollectionFixture<LiveServer>, ICollectionFixture<Browser>`; every browser test class is `[Collection("browser")]`.

- [ ] **Step 1: Write the failing test** — host page with two iframes of `samples/widgets/life.wgt` and `messages.wgt`, broker created first:

```csharp
[Fact]
public async Task A_widget_receives_another_widgets_message()
{
    var life = await server.DeployAsync(Samples.Path("life"));
    var messages = await server.DeployAsync(Samples.Path("messages"));
    server.WriteHostPage("pubsub.html", HostPages.TwoFrames(life, messages)); // loads /widgt/_host/pubsub.js, then createBroker(), then adds frames
    var page = await browser.NewPageAsync();
    await page.GotoAsync(new Uri(server.BaseAddress, "test-host/pubsub.html").ToString());

    var log = page.FrameLocator($"iframe[data-widgt='{messages}']").Locator("#log li");
    await page.FrameLocator($"iframe[data-widgt='{life}']").Locator("#random").ClickAsync();
    await Assertions.Expect(log.Last).ToContainTextAsync("life.state");
}
```

- [ ] **Step 2: Run** — FAIL (no `Browser`, `HostPages`, `Samples`).
- [ ] **Step 3: Implement** `Browser`, `HostPages.TwoFrames(string slugA, string slugB): string` (fixed HTML; frames get `data-widgt` and `sandbox="allow-scripts allow-same-origin"`), and `Samples.Path(string name): string` (walks up from `AppContext.BaseDirectory` to the folder holding `Widgt.slnx`, as `SmoltScriptingTests.RepositoryRoot` does; move that helper to `tests/Shared/Repository.cs` and use it from both).
- [ ] **Step 4: Run locally with Chromium installed** — PASS; **without** — the test shows as skipped.
- [ ] **Step 5: Add a second test** `A_command_from_one_widget_controls_another`: send `pause` to `life.command` from Messages; expect Life's `#play` to read `Play`.
- [ ] **Step 6: Commit** `test: drive pub/sub in Chrome`; push and confirm both CI jobs show the browser tests **passed**, not skipped.
