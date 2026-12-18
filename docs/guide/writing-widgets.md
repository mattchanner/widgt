# Writing widgets

Widgt hosts widgets in the format of the W3C [Packaged Web Apps (Widgets)](https://www.w3.org/TR/widgets/)
specification. A widget is an ordinary web page, made of HTML, CSS, JavaScript and images, zipped together with a
manifest that says what it is called, how big it wants to be and which file to open first.

## The package

A package is a zip file, normally with the extension `.wgt`, laid out like this:

```text
config.xml          the manifest (required)
index.html          the start file
icon.svg
app.js
style.css
locales/
  fr/
    strings.js      French copies of any file (see Localization)
```

Any build tool's output can be a widget. Put `config.xml` next to the built files and zip the folder's contents, not the
folder itself: `config.xml` must be at the root of the zip.

Load your files by relative URL (`app.js`, `./img/logo.png`). Widgt serves each widget under its own path,
`/widgt/{slug}/`, so absolute URLs such as `/app.js` would point at the server root instead. For Vite, set `base: "./"`;
for Create React App, set `"homepage": "."`.

## The manifest

```xml
<?xml version="1.0" encoding="utf-8"?>
<widget xmlns="http://www.w3.org/ns/widgets"
        id="https://example.org/widgets/world-clocks"
        version="1.2"
        width="340"
        height="250"
        defaultlocale="en">
  <name short="Clocks">World clocks</name>
  <name xml:lang="fr">Horloges du monde</name>
  <description>The time in four cities.</description>
  <description xml:lang="fr">L'heure dans quatre villes.</description>
  <author href="https://example.org" email="widgets@example.org">Example Ltd</author>
  <license href="https://opensource.org/license/mit">MIT</license>
  <icon src="icon.svg" width="64" height="64"/>
  <content src="index.html"/>
  <feature name="charts"/>
  <preference name="city" value="London"/>
</widget>
```

The root element must be `widget` in the `http://www.w3.org/ns/widgets` namespace.

| Element or attribute | Meaning |
| --- | --- |
| `id` | Required. An absolute IRI that identifies the widget, such as `https://example.org/widgets/clock`. Deploying a package with the same id replaces the widget. |
| `version` | Free text, shown in the API and kept with each archived version. |
| `width`, `height` | The size, in CSS pixels, that the widget would like to be shown at. Hosts such as the [dashboard](embedding.md) use it to size the frame. |
| `defaultlocale` | The language of elements that have no `xml:lang`. See [Localization](localization.md). |
| `name`, `description` | Shown in widget lists. Give one per language with `xml:lang`. |
| `author`, `license` | Stored with the widget. |
| `icon` | An image in the package. There can be several, and they can be localized. |
| `content` | The start file. When there's none, Widgt uses the first of `index.htm`, `index.html`, `index.svg`, `index.xhtml` and `index.xht` that exists at the root. |
| `feature` | A [feature](features.md) the widget needs. `required="false"` makes it optional. |
| `preference` | A setting the widget reads and changes through [`widget.preferences`](widget-object.md). |
| `access` | An outside origin the widget uses, such as `https://api.example.com`. Declare every one: servers that [limit where widgets connect](hosting-untrusted-widgets.md#limit-where-widgets-connect) block the rest. |

The manifest may not use a DTD, and it may be at most 1 MiB.

## Ids and slugs

Widgt turns each id into a **slug** made of lower case letters, digits and dashes. The slug names the widget in API
routes and URLs:

| Id | Slug |
| --- | --- |
| `https://example.org/widgets/World-Clocks` | `example-org-widgets-world-clocks` |
| `urn:example:clock` | `urn-example-clock` |

Very long ids are shortened and given a hash suffix, so slugs stay unique. If two different ids would get the same
slug, the second deployment is refused with `409 Conflict`.

## What deployment checks

Widgt unpacks each upload into a staging folder and checks it before anything that is already deployed is touched.

These problems are **errors**. The package is refused with `422 Unprocessable Entity` and an `errors` array that lists
all of them:

- the zip or `config.xml` is missing or malformed,
- the id is missing or isn't an absolute IRI,
- there's no start file, or the one named in `content` isn't in the package,
- the widget requires a feature the server doesn't have,
- an entry's path would land outside the widget's folder, or the same path appears twice.

These problems are **warnings**. The widget is deployed, and the warnings are returned in the response:

- an icon named in the manifest isn't in the package,
- `defaultlocale` isn't a well formed language tag,
- an optional feature isn't on the server.

A package that is too big is refused with `413`. The limits, which you can change in
[configuration](configuration.md), are 50 MiB for the package, 250 MiB unpacked and 10,000 entries.

## Saving state

For settings, use [`widget.preferences`](widget-object.md): they start from the manifest and are remembered between
visits. Beyond that, widgets are web pages, so they can use `localStorage`, `IndexedDB` and cookies. Each widget lives under its own path,
but every widget on a server shares that server's origin, and so shares its storage. Prefix your keys with something
of your own, as the sample Bubble Blast game does. [Hosting untrusted widgets](hosting-untrusted-widgets.md) explains
why the host decides how far apart widgets are kept.

## Reproducible packages

`samples/widgets/pack.cs` packs every folder under `samples/widgets/src` the same way each time: entries in a fixed
order, with fixed timestamps. If you keep your widgets in source control, do the same, so a package only changes
when its files do. [`widgt pack`](cli.md#pack-a-widget) packs any widget folder the same way, and
[`widgt validate`](cli.md#check-a-widget) runs the checks above before you deploy. See
[Sample widgets](sample-widgets.md).
