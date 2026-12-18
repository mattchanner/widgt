# The widget object and preferences

Every widget page gets the W3C [widget object](https://www.w3.org/TR/widgets-apis/), `window.widget`, before any of
its own scripts run. It tells the page about its manifest and gives it `preferences`, settings that start from
`config.xml` and are remembered between visits. Nothing needs to be requested: Widgt adds it to each start page when
the widget is deployed.

```js
document.title = widget.name;                        // "World clocks"
const cities = widget.preferences.getItem("cities"); // the manifest's value, or the one saved last
widget.preferences.setItem("cities", "Lima=America/Lima");
```

## What it holds

| Property | |
| --- | --- |
| `id`, `version` | The widget's `id` and `version` attributes. |
| `name`, `shortName`, `description` | From `<name>`, its `short` attribute, and `<description>`, in the page's language. |
| `author`, `authorEmail`, `authorHref` | From `<author>`. |
| `width`, `height` | The size of the page's viewport now. |
| `preferences` | The widget's preferences; see below. |

The text properties are empty strings when the manifest leaves them out. The language is that of the start page: the
copy in `locales/fr/` gets the French name, and the root copy gets the `defaultlocale`'s (English when there is none).

## Preferences

Declare preferences in `config.xml`. Give a language its own value with `xml:lang`, and stop a preference being changed
with `readonly="true"`:

```xml
<preference name="cities" value="London=Europe/London;Tokyo=Asia/Tokyo"/>
<preference name="cities" xml:lang="fr" value="Paris=Europe/Paris;Tokyo=Asia/Tokyo"/>
<preference name="units" value="metric" readonly="true"/>
```

A language's values reach a page only through a start page in that language: the copy in `locales/fr/index.html` gets
the French values, and the root `index.html` gets the default locale's, whatever the visitor's language. A widget that
localizes only its scripts and styles, as the World clocks sample does, should keep language-specific defaults there.

`widget.preferences` works like `localStorage`, and holds strings:

| | |
| --- | --- |
| `getItem(name)` | The saved value, else the manifest's, else `null`. |
| `setItem(name, value)` | Saves a value. Throws a `NoModificationAllowedError` `DOMException` for a read only preference. |
| `removeItem(name)` | Goes back to the manifest's value, or removes a preference the manifest doesn't declare. Throws for a read only preference. |
| `clear()` | Goes back to the manifest's values for everything. |

`removeItem` and `clear` differ from the W3C specification, where they delete preferences outright: here a preference
the manifest declares always has a value.
| `length`, `key(index)` | The number of preferences and their names. |

Saved values live in the browser's `localStorage`, under `widgt:{slug}:preferences`, so every copy of a widget in the
same browser shares them: a change made in one frame or tab shows in the others. Only values that differ from the
manifest are saved, so when you deploy a version with a new default, anyone who never changed that preference sees it.
Where storage isn't available, as in a frame sandboxed without `allow-same-origin`, preferences still work but last
only as long as the page.

Every widget on a server shares its origin, and so its `localStorage`: another widget on the same server could read
or change these values. Don't keep secrets in preferences. [Hosting untrusted widgets](hosting-untrusted-widgets.md)
explains how to keep widgets apart.

## How it gets there

When a widget is deployed or rolled back, Widgt puts two elements first in the `<head>` of each start page and its
localized copies:

```html
<script type="application/json" id="widgt-widget">{"slug":"…","id":"…","preferences":[…]}</script>
<script src="/widgt/_runtime/widget.js"></script>
```

The first holds that page's metadata and does nothing by itself; the second turns it into `window.widget`. Both come
from the Widgt server, so a Content-Security-Policy that allows `'self'` scripts allows them. Widgets deployed before
this existed get it the next time they are deployed or rolled back.
