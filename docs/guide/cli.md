# The widgt command line

`widgt` is a .NET tool for working on widgets: it creates a widget to start from, checks it the way the server will,
packs it, and deploys it, once or on every save.

## Install it

From a clone of this repository:

```bash
dotnet pack src/Widgt.Cli -c Release -o nupkg
dotnet tool install -g Widgt.Cli --add-source nupkg
```

Each CI build also uploads the package as the `widgt-cli` artifact. Once a release is on NuGet, this is enough:

```bash
dotnet tool install -g Widgt.Cli
```

## Create a widget

```bash
widgt new hello --id https://example.com/widgets/hello
```

This writes `hello/` with a `config.xml`, `index.html`, `style.css`, `app.js` and `icon.svg`. The folder's name is the
widget's name. The id is an IRI you own; it defaults to `https://example.org/widgets/{name}`, which you should change
before you share the widget. `new` refuses a folder that already has files in it, unless you pass `--force`. With
`--force` it writes the template's files and leaves the others alone.

## Check a widget

```bash
widgt validate hello
widgt validate hello.wgt --json
```

`validate` takes a folder or a `.wgt`, and runs the same checks the server runs when a widget is deployed (see
[What deployment checks](writing-widgets.md#what-deployment-checks)). A folder is packed first, so it is checked
exactly as it would be uploaded. It also warns about features the widget asks for that are not built into every
server. `--json` prints `{ valid, id, slug, version, errors, warnings }`.

## Pack a widget

```bash
widgt pack hello              # writes hello.wgt in the current folder
widgt pack hello -o dist      # writes dist/hello.wgt
```

Packing is reproducible: entries are sorted, paths use `/`, and timestamps are fixed, so the same files always give the
same bytes. Files and folders whose names start with a dot, such as `.git`, are left out, and so are `build.json` and
`.wgt` files at the top of the folder (so `widgt pack .` can write into the widget's own folder). A widget that fails
`validate` is not packed.

## Deploy a widget

```bash
export WIDGT_SERVER=http://localhost:9000
export WIDGT_API_KEY=...        # a management key; not needed by a server that allows anonymous management
widgt deploy hello
```

`--server` and `--api-key` (`-s` and `-k`) override the environment variables. Prefer the variables, especially in
CI: a key on the command line shows in process lists and shell history. The tool never prints the key.

`deploy` checks the widget first and sends nothing if it is invalid. Then it uploads it, prints any warnings from the
server, and prints the slug it was deployed as:

```text
Deployed hello as example-com-widgets-hello
```

`--json` prints `{ deployed, id, slug, version, warnings, errors }` instead, for scripts.

Give several folders or packages, or a pattern such as `samples/widgets/*.wgt` (the tool expands it, so it works in
any shell), to deploy each in turn. One that fails doesn't stop the rest, and the exit code is non-zero if any failed.
A pattern that matches nothing is an error. With `--json`, each result is a line of its own.

`--skip-existing` leaves a widget alone when the server already has the same version of it, printing
`Skipped life (1.0 is already deployed)`. Use it to seed a server without redeploying what is already there.

`deploy` doesn't follow redirects, because following one would send the key to wherever it points. If the server
answers with one, `deploy` prints where it points and stops; use that address if it is the Widgt server.

## Deploy on every save

```bash
widgt watch hello
```

`watch` deploys the folder, then deploys it again each time a file in it changes. It waits until nothing has changed
for 300 ms, so an editor that saves by writing a temporary file and renaming it causes one deploy, not several. Files
saved while a deploy is running cause one more deploy after it. If a save leaves the widget invalid, `watch` prints the
errors and keeps going; the server keeps the last good version until the next valid save. Other failures, such as the
server being down, are printed too, and `watch` tries again on the next save. Press Ctrl+C to stop.

Pages that show the widget with live updates on (the default for [`<widgt-widget>`](host-component.md)) reload it after
each deploy.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | It worked. |
| 1 | A widget is invalid, the server refused it (including a wrong API key), a folder was not usable, or a pattern matched nothing. |
| 2 | The command line was wrong: an unknown command or option, or a missing argument. |
| 3 | The server could not be reached. |

`widgt --help` and `widgt <command> --help` list every option.
