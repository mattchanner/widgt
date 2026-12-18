# Sample widgets

The server deploys these at start up in Development (`Widgt:SeedDirectory`). Each one shows off a different part of
Widgt.

| Package | What it shows |
| --- | --- |
| `bubble-blast.wgt` | A real app: [Bubble Blast](https://github.com/mattchanner/bubble-blast-clone), a React + Vite game, built and packaged unchanged. Saves progress in `localStorage`. |
| `world-clocks.wgt` | Localization. `config.xml` has French and German names and descriptions, and `strings.js` has copies in `locales/fr/` and `locales/de/`, so the cities and text change with the language. |
| `life.wgt` | Live updates. Change a colour in `src/life/life.css`, repack, and redeploy: a pinned tile on the dashboard reloads by itself. With pub/sub it publishes `life.state` and obeys `life.command`. |
| `messages.wgt` | Pub/sub between widgets. It lists every message the widgets on the page send each other, and sends your own (try `random` to `life.command`). |
| `proverbs.wgt` | Server side features. It requires the `proverbs` feature, whose Smolt script (`src/Widgt.Server/features/proverbs`) answers `api/proverb`. |

## Changing a widget

Each folder in `src/` is a widget as it is deployed, with `config.xml` at its root. After editing one, repack it:

```bash
dotnet run samples/widgets/pack.cs            # every widget
dotnet run samples/widgets/pack.cs life       # just one
```

[`widgt pack`](../../docs/guide/cli.md#pack-a-widget) packs a single folder the same way, and `widgt watch` redeploys
one on every save while you work on it.

Packing is reproducible: the same sources always give the same `.wgt`. A test fails if a committed package is older
than its sources.

`src/bubble-blast/build.json` builds Bubble Blast from its own repository at a pinned commit (this needs git and
Node.js), then lays `config.xml` and `icon.svg` over the build. To take a newer version of the game, change the commit
there and repack.
