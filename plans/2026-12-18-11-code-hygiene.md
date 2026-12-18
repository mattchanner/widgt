# Code Hygiene: Warnings as Errors, CSharpier, Husky.Net Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every project fails its build on any warning, the C# code has one consistent format from CSharpier, and a Husky.Net pre-commit hook formats staged C# files so badly formatted code never gets committed. CI checks both.

**Architecture:** `TreatWarningsAsErrors` already lives in `Directory.Build.props`, which every project inherits; this plan widens it to MSBuild and NuGet warnings and adds a CI guard so a project can't quietly opt out. CSharpier and Husky.Net are local dotnet tools in `.config/dotnet-tools.json`, so no Node.js is needed. The reformat lands as one commit listed in `.git-blame-ignore-revs`.

**Tech Stack:** CSharpier 1.4.3 (`csharpier` tool), Husky.Net 0.9.1 (`husky` tool).

**Spec:** the user's request: "ensure all projects treat warnings as errors, and run csharpier to format the codebase consistently. Run csharpier as a git pre commit hook using husky also".

## Global Constraints

- See [README](README.md#decisions-that-apply-to-every-plan).
- Run this plan **first**: the reformat touches nearly every `.cs` file, so doing it before the other plans keeps their diffs clean and avoids conflicts.
- Line width 120, matching the code today.
- The hook must work on Windows and Linux, and a fresh clone must get it with no manual steps beyond `dotnet restore` or `dotnet build`.
- CI and Docker builds must not install git hooks (`HUSKY=0`).

## Review Focus

- A partially staged file (some hunks staged, some not): the hook formats and re-stages the whole file, which commits the unstaged hunks too. Document it; Husky.Net has no partial-staging support.
- A commit with no `.cs` files: the hook must do nothing and not fail (`include` filter means the task is skipped).
- The Docker build (`src/Widgt.Server/Dockerfile`) and CI restore: the auto-install target must not try to run `git` there (`HUSKY=0`, and skip when `.git` is missing).
- Generated EF migrations: formatting them is fine, but `dotnet ef migrations add` output in later plans must be formatted before commit (the hook does it).
- NuGet vulnerability warnings (NU1901–NU1904) turned into errors would break every build the day an advisory is published, with no code change. Keep them warnings (`WarningsNotAsErrors`) and let Dependabot handle them.

---

### Task 1: Warnings as errors everywhere, enforced

**Files:**
- Modify: `Directory.Build.props`
- Create: `build/check-warnings-as-errors.ps1`
- Modify: `.github/workflows/ci.yml` (new step after Restore: `pwsh build/check-warnings-as-errors.ps1`)

- [ ] **Step 1: Write the check script.** For each project in `dotnet sln Widgt.slnx list`, run `dotnet msbuild <project> -getProperty:TreatWarningsAsErrors -getProperty:MSBuildTreatWarningsAsErrors`; fail (exit 1, listing the projects) unless both are `true`.
- [ ] **Step 2: Run it** — FAIL: `MSBuildTreatWarningsAsErrors` is not set anywhere yet.
- [ ] **Step 3: In `Directory.Build.props`** add `<MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>` and `<WarningsNotAsErrors>$(WarningsNotAsErrors);NU1901;NU1902;NU1903;NU1904</WarningsNotAsErrors>` next to `TreatWarningsAsErrors`.
- [ ] **Step 4: Run the script** — PASS. Run `dotnet build Widgt.slnx -c Release` — `0 Warning(s)`, `0 Error(s)`. Build `samples/widgets/pack.cs` too (`dotnet build samples/widgets/pack.cs`): file-based apps import `Directory.Build.props`, so it must also be clean.
- [ ] **Step 5: Commit** `build: treat MSBuild warnings as errors and check every project in CI`

### Task 2: CSharpier, and one formatting commit

**Files:**
- Modify: `.config/dotnet-tools.json` (add `"csharpier": { "version": "1.4.3", "commands": ["csharpier"], "rollForward": false }`)
- Create: `.csharpierrc.yaml` (`printWidth: 120`)
- Create: `.csharpierignore` (`**/bin/`, `**/obj/`, `docs/_site/`, `docs/api/`, `src/Widgt.Server/data/`)
- Create: `.git-blame-ignore-revs`
- Modify: `.github/workflows/ci.yml` (step after Restore: `dotnet tool restore && dotnet csharpier check .`)

- [ ] **Step 1:** add the tool and config files; run `dotnet tool restore`.
- [ ] **Step 2: Run** `dotnet csharpier check .` — FAIL, listing the files that would change (expected: most of them).
- [ ] **Step 3: Commit the tool and config alone** `build: add CSharpier`.
- [ ] **Step 4: Run** `dotnet csharpier format .`, then `dotnet build Widgt.slnx -c Release` (0 warnings) and `dotnet test --solution Widgt.slnx` (all pass): formatting must not change behaviour.
- [ ] **Step 5: Commit the reformat alone** `style: format the codebase with CSharpier` (no other changes in it).
- [ ] **Step 6:** put that commit's full hash in `.git-blame-ignore-revs` with a comment line `# CSharpier reformat`; add to `README.md` → Development: `git config blame.ignoreRevsFile .git-blame-ignore-revs`. Commit `build: hide the reformat from git blame`.
- [ ] **Step 7: Run** `dotnet csharpier check .` — PASS.

### Task 3: Husky.Net pre-commit hook

**Files:**
- Modify: `.config/dotnet-tools.json` (add `"husky": { "version": "0.9.1", "commands": ["husky"], "rollForward": false }`)
- Create: `.husky/pre-commit` (made by `dotnet husky add pre-commit -c "dotnet husky run --group pre-commit"`)
- Create: `.husky/task-runner.json`
- Create: `Directory.Build.targets`
- Modify: `.github/workflows/ci.yml`, `.github/workflows/pages.yml` (job-level `env: HUSKY: 0`), `src/Widgt.Server/Dockerfile` (`ENV HUSKY=0` in the build stage)

`.husky/task-runner.json`, exact content:

```json
{
  "tasks": [
    {
      "name": "csharpier",
      "group": "pre-commit",
      "command": "dotnet",
      "args": ["csharpier", "format", "${staged}"],
      "include": ["**/*.cs"]
    },
    {
      "name": "restage",
      "group": "pre-commit",
      "command": "git",
      "args": ["add", "${staged}"],
      "include": ["**/*.cs"]
    }
  ]
}
```

`Directory.Build.targets` installs the hook on a developer's first build, once per clone, and never in CI or Docker:

```xml
<Project>
  <Target Name="InstallHusky" BeforeTargets="Restore;CollectPackageReferences"
          Condition="'$(HUSKY)' != '0' and '$(MSBuildProjectName)' == 'Widgt.Core' and Exists('$(MSBuildThisFileDirectory).git') and !Exists('$(MSBuildThisFileDirectory).husky/_/husky.sh')">
    <Exec Command="dotnet tool restore" WorkingDirectory="$(MSBuildThisFileDirectory)" StandardOutputImportance="Low" />
    <Exec Command="dotnet husky install" WorkingDirectory="$(MSBuildThisFileDirectory)" StandardOutputImportance="Low" />
  </Target>
</Project>
```

- [ ] **Step 1:** add the tool, run `dotnet tool restore && dotnet husky install && dotnet husky add pre-commit -c "dotnet husky run --group pre-commit"`, write `task-runner.json` and `Directory.Build.targets`.
- [ ] **Step 2: Verify the hook formats.** Make a scratch branch, mangle the indentation of one `.cs` file, `git add` it, `git commit -m test`. Expect: the commit succeeds and `git show --stat HEAD` plus `dotnet csharpier check <file>` show the committed file is formatted. Reset the scratch branch.
- [ ] **Step 3: Verify the no-C# case.** Stage only a `.md` change and commit: the hook prints that both tasks were skipped, and the commit succeeds.
- [ ] **Step 4: Verify a fresh clone.** `git clone` into a temp folder, `dotnet build Widgt.slnx`: `.husky/_/husky.sh` now exists and `git config core.hooksPath` is `.husky`. With `HUSKY=0` set, a second fresh clone builds without installing it.
- [ ] **Step 5: Verify Docker and CI.** `docker build -f src/Widgt.Server/Dockerfile .` succeeds (no `.git` in the build context, so the target is skipped anyway). Push and confirm CI is green, with the new `csharpier check` and warnings steps.
- [ ] **Step 6: Docs.** `README.md` → Development: the hook formats staged C# on commit; `dotnet csharpier format .` formats everything; set `HUSKY=0` to skip installing it; partially staged files are re-staged whole. Same note in `docs/guide/hosting.md`'s contributor section if it has one, otherwise only the README.
- [ ] **Step 7: Commit** `build: format staged C# with CSharpier on commit (Husky.Net)`
