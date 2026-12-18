# Localization

A widget can be translated in two ways, and most use both: the **manifest** gives a name and description per
language, and **locale folders** hold translated copies of any file. Widgt picks the language from the request.

## Choosing the language

For API calls, Widgt uses the request's `Accept-Language` header, which browsers send for you:

```bash
curl -H "Accept-Language: fr-CA, fr;q=0.9, en;q=0.5" http://localhost:9000/api/widgt
```

For a widget's own files, a host can also put the language in the URL, after the slug:

```text
/widgt/example-org-widgt-world-clocks/locales/fr/index.html
```

A language in the URL wins over `Accept-Language`. Pages load their other files by relative URL, so `strings.js`
in that page resolves to `…/locales/fr/strings.js` and keeps the language. Opening `…/locales/fr/` on its own
redirects to the start file and keeps the prefix. This is how the [dashboard](embedding.md) shows a widget in a
language the user chose, rather than the browser's.

## In the manifest

Give `name`, `description`, `icon`, `content`, `license`, `preference` and `feature` elements an `xml:lang` attribute,
one per language:

```xml
<widget xmlns="http://www.w3.org/ns/widgets" id="https://example.org/widgets/clock" defaultlocale="en">
  <name>World clocks</name>
  <name xml:lang="fr">Horloges du monde</name>
  <name xml:lang="de">Weltuhren</name>
</widget>
```

For each kind of element, Widgt takes the first exact match (`fr-CA` for `fr-CA`), then the first that matches the
language alone (`fr` for `fr-CA`), then the first with no `xml:lang`. `defaultlocale` says what language the
elements with no `xml:lang` are in.

## Locale folders

Any file in a package can have translated copies under `locales/{language}/`, at the same relative path:

```text
index.html
strings.js
locales/
  fr/
    strings.js
  de/
    strings.js
  fr-ca/
    strings.js
```

When a widget's file is requested, Widgt looks for it in each acceptable language's folder in turn, then at the root.
Each file is looked up on its own: a French request for `index.html` gets the root copy here, because there's no
French one, and its `strings.js` gets `locales/fr/strings.js`. With `Accept-Language`, the languages are tried in
the header's order. With `locales/fr-ca/` in the URL, Widgt tries `locales/fr-ca/`, then `locales/fr/`, then the
header's languages, then the root.

Folder names are lower case language tags. Put only the files that differ in them: text, images with words, number
formats. The rest is shared.

The sample `world-clocks` widget keeps every string in `strings.js` and has French and German copies, so the same page
shows Paris, Montréal and Nouméa in French and Berlin and Peking in German.

## Start files and features

A localized start file, such as `locales/fr/index.html`, is used for French requests in place of `index.html`. Features
that a widget asks for are added to every start file, localized copies included.
