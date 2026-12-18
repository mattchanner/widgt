# API reference

The public types of Widgt's libraries:

| Namespace | Package | |
| --- | --- | --- |
| <xref:Widgt.Core> and below | `Widgt.Core` | Manifests, packaging, localization, features and deployment |
| <xref:Widgt.AspNetCore> and below | `Widgt.AspNetCore` | Endpoints, the API, the hub and API key auth. `AddWidgt` and `MapWidgt` are in the `Microsoft.*` namespaces, as ASP.NET Core extensions are. |
| <xref:Widgt.Data> | `Widgt.Data` | Entity Framework Core storage |
| <xref:Widgt.Scripting.Smolt> | `Widgt.Scripting.Smolt` | Sandboxed server side Smolt scripts |
| <xref:Widgt.Contracts> | `Widgt.Contracts` | The API's data types and well known names |
| <xref:Widgt.Client> | `Widgt.Client` | A .NET client for the API and hub |

Start with <xref:Microsoft.Extensions.DependencyInjection.WidgtServiceCollectionExtensions.AddWidgt*> and
<xref:Microsoft.AspNetCore.Builder.WidgtEndpointRouteBuilderExtensions.MapWidgt*>, or read
[Adding Widgt to your app](../guide/hosting.md).
