# Getting started

This page runs the Widgt server on your machine, deploys a widget to it and shows the widget in a page. You need the
[.NET 10 SDK](https://dotnet.microsoft.com/download) and a clone of the
[repository](https://github.com/mattchanner/widgt).

## Run the server

```bash
git clone https://github.com/mattchanner/widgt
cd widgt
dotnet run --project src/Widgt.Server --launch-profile http
```

The server listens on <http://localhost:9000>. In Development it:

- deploys the four [sample widgets](sample-widgets.md) from `samples/widgets` at start up,
- lets anyone deploy and remove widgets, without an API key,
- runs server side [Smolt features](server-features.md).

List what's deployed:

```bash
curl http://localhost:9000/api/widgt
```

```json
[
  {
    "id": "https://example.org/widgt/life",
    "slug": "example-org-widgt-life",
    "name": "Game of Life",
    "width": 320,
    "height": 360,
    "startFilePath": "/widgt/example-org-widgt-life/index.html",
    "iconPath": "/widgt/example-org-widgt-life/icon.svg",
    "...": "..."
  }
]
```

Open <http://localhost:9000/widgt/example-org-widgt-life/> to see the widget on its own. The server redirects to the
start file named in the widget's manifest.

## Deploy a widget

The quickest way: open <http://localhost:9000> and drop a `.wgt` package on the page. To build one of your own:

A widget is a zip file with a `.wgt` extension and a `config.xml` at its root. Make one:

```bash
mkdir hello && cd hello
cat > config.xml <<'EOF'
<widget xmlns="http://www.w3.org/ns/widgets" id="https://example.com/widgets/hello" version="1.0" width="300" height="120">
  <name>Hello</name>
  <name xml:lang="fr">Bonjour</name>
</widget>
EOF
echo '<!doctype html><title>Hello</title><h1>Hello from a widget</h1>' > index.html
zip ../hello.wgt config.xml index.html && cd ..
```

Upload it:

```bash
curl -F "widget=@hello.wgt" http://localhost:9000/api/widgt
```

The response is `201 Created` with the widget, its slug (`example-com-widgets-hello`) and any warnings. The widget is
now at <http://localhost:9000/widgt/example-com-widgets-hello/>. Change `index.html`, zip it again and upload it again:
the new version replaces the old one, and the old one is kept so you can [roll back](managing-widgets.md#versions-and-rollback).

The [`widgt` command line tool](cli.md) does the same in fewer steps, and can redeploy on every save:

```bash
widgt new hello --id https://example.com/widgets/hello
widgt watch hello --server http://localhost:9000
```

[Writing widgets](writing-widgets.md) covers everything `config.xml` can say.

## Show widgets in a page

The repository has a small dashboard that lists the deployed widgets and pins them to a board. Run it next to the
server:

```bash
dotnet run --project samples/Widgt.Dashboard --launch-profile http
```

Open <http://localhost:9010>, pick widgets from the catalogue and change the language in the header. Redeploy a widget
while it's pinned and its tile reloads by itself. [Embedding widgets](embedding.md) explains how it works, so you can do
the same in your own app.

## Run it for real

Outside Development, deploying and removing widgets needs an API key:

```bash
export Widgt__Security__ApiKeys__0="$(openssl rand -hex 32)"
dotnet run --project src/Widgt.Server --no-launch-profile --urls http://localhost:9000

curl -H "X-Api-Key: $Widgt__Security__ApiKeys__0" -F "widget=@hello.wgt" http://localhost:9000/api/widgt
```

[Running in production](deployment.md) covers Docker, storage and health checks. Before you let other people upload
widgets, read [Hosting untrusted widgets](hosting-untrusted-widgets.md).
