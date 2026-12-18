# Sample widgets

The repository has five widgets in `samples/widgets`. The server deploys them at start up in Development, and three
of them run on the [home page](https://mattchanner.github.io/widgt/) of this site. Each shows off a different part of
Widgt.

| Widget | What it shows |
| --- | --- |
| Bubble Blast | A real app. [Bubble Blast](https://github.com/mattchanner/bubble-blast-clone) is a React and Vite game, built from its own repository and packaged unchanged. It saves progress in `localStorage`. |
| World clocks | [Localization](localization.md). Its manifest has French and German names and descriptions, and `strings.js` has copies in `locales/fr/` and `locales/de/`, so the cities change with the language. Set its `cities` [preference](widget-object.md) to show other cities. |
| Game of Life | [Live updates](embedding.md#live-updates). Change a colour in `src/life/life.css`, repack and redeploy, and a pinned tile on the dashboard reloads by itself. It also publishes `life.state` and obeys `life.command` through [pub/sub](pubsub.md), and follows the host's [theme](pubsub.md#asking-the-host). |
| Messages | [Widgets talking to each other](pubsub.md). It shows every message the widgets on the page send, and sends your own. It [asks the host](pubsub.md#asking-the-host) to grow it as its log fills, up to 480 pixels. |
| Proverbs | [Server side features](server-features.md). It requires the `proverbs` feature, whose Smolt script answers `api/proverb`. |

## Changing a sample

Each folder in `samples/widgets/src` is a widget as it's deployed, with `config.xml` at its root. After editing one,
repack it with the .NET 10 SDK:

```bash
dotnet run samples/widgets/pack.cs            # every widget
dotnet run samples/widgets/pack.cs life       # just one
```

Packing is reproducible: the same files always give the same `.wgt`. A test fails if a committed package is older
than its sources.

Bubble Blast's folder has no game in it, only a `build.json` that names the game's repository, a commit and the
commands that build it. `pack.cs` clones and builds it (this needs git and Node.js), then lays `config.xml` and
`icon.svg` over the build. To take a newer version of the game, change the commit and repack.
