# Features

A **feature** is something the server provides and widgets ask for by name: a JavaScript library, a stylesheet, or an
API answered by a script on the server. Each widget gets the version installed on the server, so it doesn't have to
bundle its own, and the people running the server choose what is available.

## Asking for a feature

A widget names the features it uses in its manifest:

```xml
<feature name="charts"/>
<feature name="http://widgt.com/live-reload" required="false"/>
<feature name="echo">
  <param name="greeting" value="hello"/>
</feature>
```

A feature is required unless it says `required="false"`. As the W3C specification says, a widget that requires a
feature the server doesn't have is refused when it's deployed. A missing optional feature is a warning.

`param` elements pass settings to the feature's [server side scripts](server-features.md).

## Installing a feature

A feature is a folder in the server's feature directory (`Widgt:FeatureDirectory`, `features` by default), with a
`feature.xml` in it:

```text
features/
  charts/
    feature.xml
    charts.js
    charts.css
```

```xml
<feature>
  <name>charts</name>
  <script src="charts.js"/>
  <stylesheet src="charts.css"/>
</feature>
```

| Element | |
| --- | --- |
| `name` | The name widgets use. Matched without regard to case. A URL makes a good name, because it won't clash. |
| `script` | A JavaScript file in the folder. |
| `stylesheet` | A CSS file in the folder. |
| `middleware` | A server side script and the path it answers. See [Server side features](server-features.md). |

Widgt checks the feature directory for changes every few seconds, so features can be added, changed or removed without
a restart. Scripts and stylesheets are added to a widget's pages when it's deployed, so redeploy a widget to pick up a
feature that was added since.

## What a widget gets

When a widget that asks for `charts` is deployed, Widgt adds the feature's files to the top of the `<head>` of each of
its start pages, localized copies included. They go in the order the widget lists its features, and each feature's
files in the order `feature.xml` lists them, so the widget's own scripts can use them:

```html
<head>
  <script src="/features?featureId=charts&amp;file=charts.js"></script>
  <link rel="stylesheet" href="/features?featureId=charts&amp;file=charts.css">
  ...
</head>
```

The files are served from `/features` (`Widgt:FeaturePathPrefix`). Only files inside the feature's folder can be
requested, and `.smolt` scripts are never served.

## Features in the box

The server comes with:

| Name | |
| --- | --- |
| `http://widgt.com/live-reload` | Reloads a widget's page when it is redeployed. See [Embedding](embedding.md#widgets-that-reload-themselves). |
| `http://widgt.com/pubsub` | Lets widgets on the same page send each other messages. See [Widgets talking to each other](pubsub.md). |
| `echo` | A server side example that echoes the request. Needs Smolt scripting. |
| `proverbs` | The server side half of the Proverbs sample widget. Needs Smolt scripting. |
