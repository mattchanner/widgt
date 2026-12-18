---
_disableToc: true
---
# Widgt documentation

Widgt hosts [W3C packaged web apps](https://www.w3.org/TR/widgets/), or "widgets", on ASP.NET Core. Upload a `.wgt`
file and Widgt checks it, unpacks it and serves it in the visitor's language, adds the libraries it asks for, and tells
every page showing it that it has changed.

```bash
curl -H "X-Api-Key: $KEY" -F "widget=@clock.wgt" https://widgets.example.com/api/widgt
```

```html
<iframe src="https://widgets.example.com/widgt/example-org-widgets-clock/" width="340" height="250"
        sandbox="allow-scripts allow-same-origin"></iframe>
```

## Start here

- [Getting started](guide/getting-started.md): run the server, deploy a widget and see it in a page.
- [Packages and manifests](guide/writing-widgets.md): what goes in a `.wgt` and what `config.xml` can say.
- [Embedding widgets](guide/embedding.md): show widgets in your own app and reload them when they change.

## Go further

- [Localization](guide/localization.md): translated names, translated files, and choosing the language in the URL.
- [Managing widgets](guide/managing-widgets.md): the REST API, API keys, versions, rollback and the .NET client.
- [Features](guide/features.md): libraries installed once on the server and added to the widgets that ask for them.
- [Widgets talking to each other](guide/pubsub.md): publish and subscribe between widgets on the same page.
- [Server side features](guide/server-features.md): sandboxed [Smolt](https://smolt-lang.org/) scripts that answer
  widgets' requests.
- [Sample widgets](guide/sample-widgets.md): a game, world clocks, Conway's Life, a pub/sub monitor and a proverb
  from the server.

## Run it

- [Configuration](guide/configuration.md): every setting and its default.
- [Running in production](guide/deployment.md): Docker, storage, health checks and a checklist.
- [Hosting untrusted widgets](guide/hosting-untrusted-widgets.md): what Widgt protects, and what you decide.
- [Adding Widgt to your app](guide/hosting.md): `AddWidgt` and `MapWidgt`, storage, and your own hooks.

## Reference

- [API reference](api/index.md): the public types of every library.
- [Migrating from 1.x](guide/migrating-from-1.x.md).
