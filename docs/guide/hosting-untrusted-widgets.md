# Hosting untrusted widgets

A widget is HTML and JavaScript written by someone else and served **from your server's origin**. Anything a script on
your own pages can do, a widget's script can do too, unless you take the steps below.

## What Widgt already does

- Packages are unpacked in a staging area. Paths are checked, and size, entry count and uncompressed size are limited.
  Nothing outside the deploy directory can be written, read or deleted.
- Widget ids are validated, and files live under a derived slug, never under a path taken from the manifest.
- Only API key holders can deploy, remove or roll back widgets (unless `AllowAnonymousManagement` is on).
- Every widget and feature file is sent with `X-Content-Type-Options: nosniff` and a correct content type.
- Server side scripting is off by default, runs sandboxed when on, and script sources are never served.

## What you should decide

### 1. Isolate widgets from your application's origin

The strongest protection is to serve widgets from a **separate origin** (for example `widgets.example.com`) from your
application (`app.example.com`). Cookies, `localStorage` and same origin APIs of your application are then out of a
widget's reach. Run a dedicated Widgt instance on that host name and embed widgets with `<iframe>`.

### 2. Sandbox the frames

Embed widgets with the `sandbox` attribute:

```html
<iframe src="https://widgets.example.com/widgt/{slug}/index.html"
        sandbox="allow-scripts allow-forms allow-popups"
        referrerpolicy="same-origin"></iframe>
```

Do **not** add `allow-same-origin` together with `allow-scripts` when the widget shares your origin: the widget could
then remove its own sandbox.

Without `allow-same-origin` a widget has an opaque origin: it cannot use `localStorage` or cookies, and widgets built
with modern tooling (which load `type="module"` scripts, fetched with CORS) will not start. When widgets are served
from a **different origin** from your application, as in step 1, adding `allow-same-origin` is safe: the widget gets
the widget host's origin, never yours. The [dashboard sample](embedding.md#the-dashboard-sample) does this.

To show a widget in a particular language rather than the browser's, put `locales/{lang}/` after the slug:
`/widgt/{slug}/locales/fr/index.html`. Files the page loads by relative URL keep the prefix, and each falls back to
the next best language when there is no French copy.

### 3. Add a Content Security Policy

`Widgt:Security:WidgetContentSecurityPolicy` adds a CSP header to every widget file. For example:

```json
"WidgetContentSecurityPolicy": "sandbox allow-scripts allow-forms; frame-ancestors https://app.example.com"
```

- `sandbox …` sandboxes the widget even when it is opened directly rather than in your frame.
- `frame-ancestors` limits which sites may frame widgets.

Note that a sandboxed widget has an opaque origin, so its requests to Widgt (including the live reload hub) are cross
origin. Add the widget host to `Widgt:Security:CorsOrigins`, or omit the live reload feature for sandboxed widgets.

### Limit where widgets connect

Widgets declare the outside origins they use in their manifest, as the W3C
[access request policy](https://www.w3.org/TR/widgets-access/) describes:

```xml
<access origin="https://api.example.com"/>
<access origin="https://example.com" subdomains="true"/>
```

Set `Widgt:Security:EnforceAccessRequests` to `true` and Widgt holds each widget to those declarations, with a
second Content-Security-Policy header on its files. A widget can then load scripts, styles, images, fonts and media
from, connect to, frame and post forms to only its own Widgt server and the origins it declared. `subdomains="true"`
also allows any subdomain of the origin. Inline scripts and styles keep working.

- A widget declaring `<access origin="*"/>` asks for everything and is not limited.
- An `origin` that isn't a `scheme://host[:port]` origin, such as `example.com`, is ignored, and deploying the
  widget reports a warning naming it.
- The header is sent alongside `WidgetContentSecurityPolicy`, if you set one; the browser applies both.

It is off by default, so existing widgets that never declared their origins keep working. Turn it on once your
widgets declare what they use, so a careless or compromised widget can't quietly load code from, or post data to,
servers it never declared.

It is one layer, not a wall. Every widget shares the Widgt server's origin, so an unsandboxed widget can frame another
page from that server and run script there under that page's rules, not its own. Against widgets you don't trust,
combine it with a sandbox in `WidgetContentSecurityPolicy` (such as `sandbox allow-scripts`). Even then, CSP doesn't
govern navigation: a widget can still send data away by navigating to, or opening, another site.

### 4. Keep management keys secret

Store `Widgt:Security:ApiKeys` in a secret store or environment variables, never in `appsettings.json` in source
control. Rotate a key by adding the new one, updating clients, then removing the old one.

### 5. Decide on server side scripting

`Widgt:Scripting:Smolt` runs feature scripts in Smolt's sandbox: no files, environment, network, processes or imports,
and per request limits on time, steps and memory (`Widgt:Scripting:SmoltLimits`). Widgets can never supply scripts;
they can only request features installed on the server.

The sandbox runs in the server process, so a fault in the script runtime itself would not be contained. Smolt's own
guidance is to run code you do not trust in a separate process: keep the feature directory writable only by people you
trust.
