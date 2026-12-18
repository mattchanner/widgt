# Configuration

Widgt reads its settings from the `Widgt` section of ASP.NET Core configuration: `appsettings.json`, environment
variables, command line arguments or any other source. In environment variables, replace each `:` with `__`, and give
list items an index: `Widgt__Security__ApiKeys__0`.

```json
{
  "ConnectionStrings": {
    "Widgt": "Data Source=data/widgt.db"
  },
  "Widgt": {
    "DeployDirectory": "data/widgets",
    "FeatureDirectory": "features",
    "WidgetPathPrefix": "/widgt",
    "FeaturePathPrefix": "/features",
    "MaxRetainedVersions": 3,
    "SeedDirectory": "",
    "Limits": {
      "MaxPackageBytes": 52428800,
      "MaxUncompressedBytes": 262144000,
      "MaxEntries": 10000,
      "MaxManifestBytes": 1048576
    },
    "Security": {
      "ApiKeys": [],
      "AllowAnonymousManagement": false,
      "CorsOrigins": [],
      "WidgetContentSecurityPolicy": ""
    },
    "Scripting": {
      "Smolt": false,
      "SmoltLimits": {
        "Timeout": "00:00:02",
        "MaxSteps": 1000000,
        "MaxMemoryBytes": 67108864,
        "MaxRequestBodyBytes": 1048576,
        "MaxResponseChars": 4194304
      }
    }
  }
}
```

The values above are the defaults. Settings are checked at start up, and the server won't start with an invalid
one.

## Storage

| Setting | Default | |
| --- | --- | --- |
| `ConnectionStrings:Widgt` | `Data Source=data/widgt.db` | The SQLite database that records what's deployed. |
| `DeployDirectory` | `data/widgets` | Where packages are unpacked, and where archived versions are kept. |
| `FeatureDirectory` | `features` | Where [features](features.md) are installed. |
| `MaxRetainedVersions` | `3` | Archived versions kept for each widget. `0` keeps none. |
| `SeedDirectory` | | A folder of `.wgt` files to deploy at start up, skipping widgets already deployed. Meant for development. |

Relative paths are relative to the app's content root, which is the folder the server runs from.

## URLs

| Setting | Default | |
| --- | --- | --- |
| `WidgetPathPrefix` | `/widgt` | Widget files are served at `{prefix}/{slug}/…`. |
| `FeaturePathPrefix` | `/features` | Feature files are served here. |

Each prefix must start with `/` and not end with one, and the two must differ.

## Limits

| Setting | Default | |
| --- | --- | --- |
| `Limits:MaxPackageBytes` | 50 MiB | The size of an uploaded package. |
| `Limits:MaxUncompressedBytes` | 250 MiB | The size of a package once unpacked. |
| `Limits:MaxEntries` | 10,000 | Files and folders in a package. |
| `Limits:MaxManifestBytes` | 1 MiB | The size of `config.xml`. |

A package over a limit is refused with `413`. Unpacked sizes are counted as the package is unpacked, so a small zip
that expands to something huge is stopped early.

## Security

| Setting | Default | |
| --- | --- | --- |
| `Security:ApiKeys` | none | Keys accepted in the `X-Api-Key` header for deploying, removing and rolling back. With none, nobody can. |
| `Security:AllowAnonymousManagement` | `false` | Lets anyone manage widgets without a key. On in Development only. |
| `Security:CorsOrigins` | none | Browser origins that may call the API and hub, such as `https://app.example.com`. `*` allows any. |
| `Security:WidgetContentSecurityPolicy` | none | A `Content-Security-Policy` header for every widget file. |
| `Security:EnforceAccessRequests` | `false` | Limits each widget to its own server and the origins in its `<access>` elements. |

Keep API keys out of source control: use environment variables, user secrets in development, or your platform's
secret store. [Hosting untrusted widgets](hosting-untrusted-widgets.md) explains both CSP settings.

## Scripting

| Setting | Default | |
| --- | --- | --- |
| `Scripting:Smolt` | `false` | Runs [server side features](server-features.md). |
| `Scripting:SmoltLimits:Timeout` | 2 seconds | The longest one request's script may run. |
| `Scripting:SmoltLimits:MaxSteps` | 1,000,000 | Loop passes and calls in one request. |
| `Scripting:SmoltLimits:MaxMemoryBytes` | 64 MiB | Memory one request's script may allocate. |
| `Scripting:SmoltLimits:MaxRequestBodyBytes` | 1 MiB | The largest request body passed to a script. |
| `Scripting:SmoltLimits:MaxResponseChars` | 4,194,304 | Characters a script may write to the response. |

## Development settings

`appsettings.Development.json` in `src/Widgt.Server` turns on anonymous management and Smolt scripting, deploys the
[sample widgets](sample-widgets.md), and allows the dashboard sample's origin, `http://localhost:9010`.
