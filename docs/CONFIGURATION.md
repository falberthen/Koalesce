# ⚙️ Koalesce - Configuration Reference

Full configuration reference for **Koalesce**. For a quick overview, see the [main README](https://github.com/falberthen/Koalesce#readme).

---

## Required Settings

| Setting | Type | Required | Description |
|---------|------|----------|-------------|
| `Sources` | `array` | 🔺(*Middleware / CLI*) | List of API sources (see below) |
| `MergedEndpoint` | `string` | 🔺(*Middleware*) | HTTP endpoint for merged spec |

---

## Source Configuration

Each source must have **either** `Url` **or** `FilePath`:
```json
{
  "Sources": [
    { "Url": "https://api.com/swagger.json" },
    { "FilePath": "./specs/local.yaml" }
  ]
}
```

| Setting          | Type     | Required | Description |
|------------------|----------|----------|-------------|
| `Url`            | `string` |🔺 Either this or `FilePath` | Remote OpenAPI spec URL |
| `FilePath`       | `string` | 🔺 Either this or `Url` | Local file path. Relative paths start at the application folder, or at the configuration file folder in the CLI |
| `VirtualPrefix`  | `string` | No | Prefix all paths *(enables better [conflict resolution](CONFLICT-RESOLUTION.md))* |
| `ExcludePaths`   | `array`  | No | Paths to skip *(supports wildcards!)*  |
| `PrefixTagsWith` | `string` | No | Prefix all tags from this source *(e.g., `"Payments"` → `"Payments - Users"`)* |

- A relative server URL, such as `/api`, is completed with the `Url` of its source. A source read from `FilePath` has no address, so the URL stays relative. Use `ApiGatewayBaseUrl` to replace it.
- `externalDocs` and the extensions (`x-...`) at the root of a document are only kept when there is a single source, because they would also describe the other APIs.
- A `$ref` to another file is read only when the file is at the same address as the `Url`, or in the folder of the `FilePath`. Others are kept as they are, and a warning is logged.
- In a Swagger 2.0 source, a body declared for a whole path is not read, and a shared response uses the `produces` of the document. Declare them in the operation.

#### Wildcards in `ExcludePaths`

| Pattern | Excludes |
|---------|----------|
| `/admin/*` | `/admin` and everything under it |
| `/api/admin*` | Every path that starts with `/api/admin`, including `/api/administrators` |
| `*/admin/*` | `/admin` at any level, and everything under it |
| `/api/*/details` | `/api/users/details`, but not `/api/users/1/details` |

---

## Optional Settings

| Setting          | Type     | Default | Description |
|------------------|----------|----------|-------------|
| `Info` | [OpenApiInfo](https://learn.microsoft.com/en-us/dotnet/api/microsoft.openapi.openapiinfo) | `object` | Open API Info Object, it provides the metadata about the Open API 
| `OpenApiVersion` | `string` | `"3.1.0"` | Target version *(2.0, 3.0.x, 3.1.x, 3.2.x)*. The last number is optional, as in `"3.1"` |
| `AllowMajorVersionDowngrade` | `boolean` | `false` | If `true`, a source with a newer major version than `OpenApiVersion` is converted, and the losses are reported. Otherwise, it stops the merge. See [major versions](#major-versions) |
| `ApiGatewayBaseUrl` |  `string` | `null` | Gateway URL *(⚠️ rewrites server URLs in spec)* |
| `PathConflictStrategy` |  `string`  | `"KeepFirst"` | What to do when two sources define the same path and method. `"KeepFirst"` keeps the operation of the first source, and `"Fail"` stops the merge |
| `SchemaConflictPattern` |  `string`  | `"{Prefix}{SchemaName}"` | Name given to a schema, or other component, when sources define different ones with the same name |
| `FailOnSourceLoadError` |  `boolean` | `false` | If `true`, the merge fails when any source cannot be loaded. It always fails when no source can be loaded |
| `HttpTimeoutSeconds` |  `int`  | `15` | Timeout for fetching remote specs |

> 💡 A setting that does not exist, such as a misspelled name, stops the application at startup with a message that shows it.

#### Major Versions

| Source | `OpenApiVersion` | Result |
|--------|------------------|--------|
| 2.0 | 2.0 or 3.x | Merged |
| 3.x | 3.x | Merged |
| 3.x | 2.0 | Stops the merge, unless `AllowMajorVersionDowngrade` is `true` |

This rule is about the version of the sources. It does not depend on `FailOnSourceLoadError`, which is about sources that cannot be loaded.

Swagger 2.0 has no equivalent for some features. When the output is 2.0, the log, the merge report (`conversionLosses`) and the CLI output show which of these each source uses:

| Feature | In the Swagger 2.0 document |
|---------|-----------------------------|
| `oneOf` and `anyOf` | Only the first option is written |
| `not`, `callbacks` and `links` | Removed |
| `webhooks` | Written as `x-webhooks` |
| Schemas with several types | Written without a type |
| Parameters in cookies | Removed |
| Parameters with objects | Written as text |
| Different content for each format | Only one of them is described. A body that accepts JSON and a form keeps the JSON, unless the form has a file |
| OpenID Connect and mutual TLS | Written without details |
| Several OAuth flows | Only one is written |
| Server variables | Replaced with their default values |
| Servers with another address | Only the first address is written. Use `ApiGatewayBaseUrl` when the sources have different hosts |

Less common features are also simplified, such as `if` and `writeOnly`. See the [complete list](https://learn.microsoft.com/en-us/openapi/openapi.net/earlier-version-serialization) of the library that writes the document, which also covers 3.0.

#### Merge Report *(Middleware Only)*

| Setting               | Type     | Default | Description                                                                                   |
|-----------------------|----------|---------|-----------------------------------------------------------------------------------------------|
| `MergeReportEndpoint` | `string` | `null`  | Endpoint to serve the merge report. Use `.json` for JSON or `.html` for a formatted HTML page |

> **How the report works:** The report is a **read-only byproduct** of the main merge. Accessing `MergeReportEndpoint` never triggers a new merge — it serves the cached report produced by the last merge on `MergedEndpoint`. If no merge has occurred yet, it returns empty content (`{}` for JSON, or a placeholder page for HTML).

#### Cache Settings *(Middleware Only)*

| Setting          | Type       | Default | Description |
|------------------|------------|----------|-------------|
| `DisableCache`   |  `boolean` |`false`| Recomputes spec on every request |
| `AbsoluteExpirationSeconds`   | `int` | `86400` *(24h)* | Maximum duration, even when the document is in use |
| `SlidingExpirationSeconds`    | `int` | `300` *(5min)* | Duration without requests. Each request restarts it |
| `SourceLoadErrorExpirationSeconds` | `int` | `30` *(30sec)* | Duration when a source could not be loaded, so the next merge tries it again soon |

---

## 📝 Configuration Examples

### Advanced configuration

```json
{
  "Koalesce": {
    "OpenApiVersion": "3.1.0",
    "Info": {
      "Title": "My 🐨Koalesced API",
      "Description": "Unified API aggregating multiple services"
    },
    "Sources": [
      {
        "Url": "https://localhost:8001/swagger/v1/swagger.json",
        "VirtualPrefix": "/customers",
        "PrefixTagsWith": "Customers"
      },
      {
        "Url": "https://localhost:8002/swagger/v1/swagger.json",
        "VirtualPrefix": "/inventory",
        "PrefixTagsWith": "Inventory"
      },
      { "FilePath": "./specs/external-api.json" }
    ],
    "MergedEndpoint": "/swagger/v1/apigateway.json",
    "MergeReportEndpoint": "/koalesce/report.html",
    "ApiGatewayBaseUrl": "https://localhost:5000",
    "HttpTimeoutSeconds": 30,
    "SchemaConflictPattern": "{Prefix}_{SchemaName}",
    "Cache": {
      "AbsoluteExpirationSeconds": 86400,
      "SlidingExpirationSeconds": 300
    }
  }
}
```

### Strict configuration

```json
{
  "Koalesce": {
    ...
    "FailOnSourceLoadError": true,
    "PathConflictStrategy": "Fail"
  }
}
```

---

### Using Koalesce with a Single Source

Koalesce doesn't require multiple sources. When a single source is provided, the same processing pipeline runs — `ExcludePaths`, `PrefixTagsWith`, `OpenApiVersion`, `Info`, and all other options work exactly the same way. The only difference is that no merge or conflict resolution takes place.

This makes Koalesce a practical choice for sanitizing an API spec before publishing it externally, converting it to a different OpenAPI version, or simply cleaning up endpoints and tags — without needing any additional tooling.

> **Tag behavior in sanitization mode:** When using a single source, Koalesce preserves the original tag structure as-is. If the source has no tags, no tags are generated. This differs from merge mode (2+ sources), where Koalesce always ensures operations are tagged for proper grouping in Swagger UI.

```json
{
  "Koalesce": {
    "OpenApiVersion": "3.1.0",
    "Info": {
      "Title": "My Public API",
      "Description": "Clean, public-facing specification"
    },
    "Sources": [
      {
        "Url": "https://localhost:8002/swagger/v1/swagger.json",
        "ExcludePaths": ["/internal/*", "*/admin/*", "/debug/*"],
        "PrefixTagsWith": "v2"
      }
    ],
    "MergedEndpoint": "/swagger/v1/public-api.yaml"
  }
}
```
---

### HttpClient Customization *(Middleware only)*

For custom SSL/TLS, authentication, or retry policies:
```csharp
builder.Services.AddKoalesce(
    configuration,
    configureHttpClient: builder =>
    {
        // Self-signed certificates (dev only!)
        builder.ConfigurePrimaryHttpMessageHandler(() =>
            new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback =
                    (msg, cert, chain, errors) => true
            });

        // Retry policy with Polly
        builder.AddPolicyHandler(GetRetryPolicy());
    });
```
