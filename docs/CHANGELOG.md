# Changelog [Koalesce]

All notable changes to **Koalesce** will be documented in this file.

> This changelog follows [Keep a Changelog](https://keepachangelog.com/en/1.0.0/) and [Semantic Versioning](https://semver.org/).

---

## [1.0.0-beta.13] - Unreleased

### Added

- **Losses between minor versions**: The log and the merge report now also show what each source loses in 3.0 and 3.1 output. See [version conversions](VERSION-CONVERSIONS.md).
- **OpenAPI versions**: Any `3.0.x`, `3.1.x` and `3.2.x` version is accepted in `OpenApiVersion` and in the sources, such as `3.2.1`. The last number is optional.

### Fixed

- **3.x output**: Schema keywords, descriptions next to a `$ref` and nested definitions are no longer lost without a warning, and invalid component names are renamed.
- **Swagger 2.0**: The output no longer has invalid headers, forms, parameters or servers. Bodies declared for a whole path are now read.
- **Sources with errors**: Invalid values, incomplete paths and URLs with variables no longer prevent a source from loading. See [sources with errors](VERSION-CONVERSIONS.md#sources-with-errors).
- **References**: References to other documents, nested definitions, extensions and missing components no longer break or use the component of another source.
- **Security**: An operation with an undefined security scheme no longer looks public, and callbacks receive the security of their document.
- **Webhooks**: `webhooks` and `x-webhooks` of sources before 3.1 are now merged.
- **Exact values**: OAuth, contact and license URLs are written as in the source, and YAML texts such as `0x1F` are no longer read as numbers.
- **Load failures**: The log and the report show the reason in more cases.

---

## [1.0.0-beta.12] - 2027-01-01

### Added

- **Webhooks**: `webhooks` are now merged. Versions without them receive `x-webhooks`.
- **Equivalent paths**: Paths of different sources that differ only in parameter names, such as `/users/{id}` and `/users/{userId}`, are now merged.
- **References to other files**: A `$ref` to another file is now read when the file is at the address or in the folder of its source.
- **Losses in Swagger 2.0 output**: The log and the merge report now show the features of each source that Swagger 2.0 cannot describe.

### Fixed

- **Servers**: All servers of a source are now kept, with their `variables`. Relative URLs are completed with the address of the source.
- **Paths shared by sources**: Only the same path and method is now a conflict. Previously, the whole path of the later source was skipped.
- **Lost values**: `nullable` in OpenAPI 3.1, empty examples and defaults, and the root fields of a single source are now kept.
- **Skipped sources**: Valid sources are no longer skipped because of `exclusiveMinimum: 0`, `true` or `false` schemas, long texts or control characters.
- **Security**: A requirement written in YAML without scopes is no longer lost. Previously, the operation looked public.
- **Swagger 2.0 sources**: Parameter limits, list formats, shared forms, `schemes` and responses without content are now kept. Several sources with OAuth no longer fail at random.
- **Swagger 2.0 output**: Base paths, tokens, file uploads and bodies that also accept a form are now written correctly.
- **References**: A `$ref` inside an extension, or to a part of a path or response, is no longer broken by the merge.
- **Tags**: Untagged operations no longer receive every tag of their source.
- **YAML output**: Texts such as `Null`, `no` and `16_9` are now written with quotes, so they are not read as another type.
- **Settings**: `ExcludePaths` accepts a wildcard next to text, such as `/api/admin*`. `HttpTimeoutSeconds` is now used when it is set in code.
- **Cache**: A document merged while a source was unavailable is now cached only for the new `Cache.SourceLoadErrorExpirationSeconds` *(30 seconds by default)*.

### Changed

#### ⚠️ Breaking Changes

If an old name is still in your configuration, the application stops at startup and the message shows what to use.

| Before | Now |
|--------|-----|
| `SkipIdenticalPaths: true` | `PathConflictStrategy: "KeepFirst"` *(default)* |
| `SkipIdenticalPaths: false` | `PathConflictStrategy: "Fail"` |
| `FailOnServiceLoadError` | `FailOnSourceLoadError` |
| `Cache.MinExpirationSeconds` | Removed. The other cache settings accept any value greater than zero |

- **Major versions**: A source in OpenAPI 3.x now stops a merge to Swagger 2.0. Set `AllowMajorVersionDowngrade` to `true` to accept the losses.
- **Startup validation**: A misspelled setting or a missing `MergedEndpoint` now stops the application at startup.
- **Internal classes**: Constants and helper methods are no longer public.

#### Other changes

- **`OpenApiVersion`**: Short versions, such as `3.1`, are now accepted.
- **Merge report**: Skipped paths show their `method`, and sources that fail to load show the reason.

---

## [1.0.0-beta.11] - 2026-12-26

### Security

- Updated `Microsoft.OpenApi` to `3.11.1`. Versions up to `3.5.3` could crash while parsing circular schemas ([GHSA-v5pm-xwqc-g5wc](https://github.com/advisories/GHSA-v5pm-xwqc-g5wc)).

### Fixed

- **Wrong schema after deduplication**: Schemas with equal text that reference different schemas are no longer deduplicated. Previously, an operation could silently point to a schema of another API.
- **Lost components**: `parameters`, `responses`, `requestBodies`, `headers`, `examples`, `links`, `callbacks`, `pathItems` and `mediaTypes` are now merged, and renamed when they conflict. Previously, their references were left unresolved.
- **Schemas removed while in use**: Schemas referenced only in headers, callbacks or `not` are now kept.
- **Discriminators**: `discriminator.mapping` now follows renamed schemas. When a mapping is missing, it is added, so the original values remain valid after a rename.
- **Derived schemas removed**: Schemas that extend a base schema with a discriminator are now kept, even when nothing else references them.
- **Links**: `links` now follow the operations of a source with a `VirtualPrefix`, including renamed ids.
- **Duplicate operation ids**: Sources without a `VirtualPrefix` that repeat an `operationId` no longer produce an invalid document. The later one receives the API title as prefix.
- **Public operations marked as protected**: An operation that declares `security: []` no longer inherits the global security of its source.
- **OAuth flows**: Security schemes with different `flows` are no longer deduplicated.
- **OpenAPI 3.1 and 3.2 output**: The document now uses the syntax of the configured version. Previously, it was written as 3.0 with a different version number. Nullable references become a choice between the schema and `null`.
- **Servers**: Operations now keep their server when another source declares the same URL, and keep the servers they declare themselves.
- **Content type**: YAML documents are served as `application/yaml`.
- OpenAPI `3.1.2` sources are now accepted.
- **.NET 8 configuration**: A source with `"PrefixTagsWith": null` no longer fails at startup. Blank source settings are now treated as not set.

### Changed

#### ⚠️ Breaking Changes

- **Default version**: The default `OpenApiVersion` is now `3.1.0`. Set it to `3.0.1` if your tools do not support OpenAPI 3.1.
- **No source available**: The merge now fails when no source can be loaded. Previously, it returned an empty document.
- **Generated names**: When three or more sources conflict, all sources with a `VirtualPrefix` are renamed. Previously, the third one kept the original name. Regenerate your clients after updating.
- **Merge report**: Each renamed component has its own entry, with a `component` field. The `resolution` field was removed. Components other than schemas and security schemes are listed under `others`.

---

## [1.0.0-beta.10] - 2026-02-24

### Fixed

- **ExcludePaths not excluding tags**: Paths matched by `ExcludePaths` were correctly excluded from the merged paths list, but their tags were still being added to the merged document. Tags from excluded paths are now skipped during tag merging. Additionally, document-level tags that have no remaining operations referencing them after exclusion are automatically removed (orphaned tag cleanup), consistent with the existing orphaned schema and security scheme cleanup.

---

## [1.0.0-beta.9] - 2026-02-21

### Added

- **Identical schema deduplication**: When multiple sources define schemas with the same name and identical structure, Koalesce now deduplicates them instead of renaming. Only one copy is kept in the merged document and all references from both sources point to it. This is consistent with the existing behavior for security schemes, and particularly beneficial when merging .NET microservices that all expose framework-generated types like `ProblemDetails` and `ValidationProblemDetails`. When schemas with the same name genuinely differ in content, the existing conflict resolution rules (VirtualPrefix-based renaming) continue to apply unchanged.
- **Schema deduplication in Merge Report**: Deduplicated schemas are now tracked in the merge report under `Deduplication.Schemas`, with a `SchemasDeduplicated` count in the summary. The HTML report includes a new Schemas subsection under Deduplications.

---

## [1.0.0-beta.8] - 2026-02-15

### Added

- **Merge Report**: Structured report summarizing everything that happened during a merge — source load results, schema and security scheme conflict resolutions, deduplications, excluded/skipped paths, and summary counts. Exposed via `--report <path>` in the CLI and `MergeReportEndpoint` in the middleware. The file extension determines the output format: `.json` for JSON, `.html` for a user-friendly HTML page.

### Fixed

- **Security scheme conflicts silently dropped during merge**: When multiple APIs defined security schemes with the same key (e.g., `"bearerAuth"`) but different configurations, only the first one was kept. Identical schemes are now deduplicated, while conflicting schemes are renamed using the same `VirtualPrefix`-based rules applied to schema conflicts. This ensures correct behavior with Swagger UI, SDK generators (Kiota, NSwag), and API Gateways.
- **Orphaned security schemes left in merged document**: Security schemes that were no longer referenced by any security requirement (e.g., after paths were skipped by `SkipIdenticalPaths` or excluded by `ExcludePaths`) remained in the merged output. They are now removed during finalization, consistent with the existing orphaned schema cleanup.

### Changed

- **Tag behavior in single-source (sanitization) mode**: Previously, Koalesce always auto-generated tags for operations even when using a single source. Now, single-source mode preserves the original tag structure — if the source has no tags, no tags are generated. Merge mode (2+ sources) continues to ensure all operations are tagged for proper grouping.

---

## [1.0.0-beta.7] - 2026-02-13

### Fixed

- Refactored internal serialization to prevent potential thread pool starvation and deadlocks when writing OpenAPI specifications.
- Improved performance of frequently accessed fields using thread-safe caching.

---

## [1.0.0-beta.6] - 2026-02-13

### Added
- **PrefixTagsWith** option for per-source tag prefixing: Allows prefixing all tags from a source with a custom label (e.g., "Payments" → "Payments - Users"), improving Swagger UI
grouping when merging multiple APIs.

### Fixed

- **Schemas were left orpham in the merged definition when paths were excluded by ExcludePaths**: Added CollectReferencedSchemas to walk all path references transitively and remove unreferenced schemas after the merge.

### Changed

#### ⚠️ Breaking Change
- Moved **Title** into a new **Info** settings section, of type [OpenApiInfo](https://learn.microsoft.com/en-us/dotnet/api/microsoft.openapi.openapiinfo). This object fully complies with Microsoft.OpenApi.
  ```json
  {
    "Koalesce": {    
      "Info": {
        "Title": "My Koalesced API",
        "Description": "Unified API aggregating multiple services"
        ...
      },
  ```

---

## [1.0.0-beta.5] - 2026-02-07

### Fixed

- **Leading wildcard patterns in ExcludePaths**: Fixed `*/segment/*` patterns not matching paths correctly. Patterns like `*/admin/*` now properly match paths containing `/admin/` anywhere (e.g., `/api/admin/users`, `/v1/admin/settings`).

---

## [1.0.0-beta.4] - 2026-02-05

### Added

- **Input version validation**: Validates OpenAPI versions from source documents before parsing. Unsupported versions are rejected with clear error messages.
- **Extended version support**: Added support for `3.0.2`, `3.0.3`, `3.1.1`, and `3.2.0`.

### Changed

- **Microsoft.OpenApi upgrade**: Updated from `2.0.0` to `3.3.1`, enabling support for OpenAPI 3.1.x and 3.2.x specifications.
- **Centralized version constants**: `SupportedOpenApiVersions` moved to `KoalesceConstants` for consistency between input and output validation.
- **Central package management**: Migrated to `Directory.Packages.props` for centralized NuGet package versions.

---

## [1.0.0-beta.3] - 2026-02-02

### Added

- **HttpClient customization**: Added `configureHttpClient` parameter to `AddKoalesce()` allowing consumers to customize the HttpClient used for fetching API specs (SSL/TLS, authentication handlers, retry policies, etc.).
- **Flexible wildcard patterns**: `ExcludePaths` now supports wildcards (`*`) anywhere in the pattern (e.g., `/api/*`, `/*/health`, `/api/*/details`).

### Changed

#### ⚠️ Breaking Change

- **Removed built-in SSL bypass**: Use configureHttpClient parameter instead.
-  Koalesce no longer bypasses SSL certificate validation by default. Consumers who need this behavior can configure it via the new `configureHttpClient` parameter.

  - **Migration:** If you were relying on the implicit SSL bypass for self-signed certificates:

    ```csharp
    services.AddKoalesce(configuration, configureHttpClient: builder =>
        builder.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (msg, cert, chain, errors) => true
        }));
    ```

### Improved

- **Improved error responses**: Middleware now returns structured JSON error responses instead of exposing raw exception messages.

---

## [1.0.0-beta.2] - 2026-02-01

### Fixed

- **URL-based sources now prefer servers from source document**: When fetching OpenAPI specs via URL (e.g., internal Docker hostnames), Koalesce now uses the `servers` declared in the source document instead of extracting the base URL from the fetch URL. This fixes Swagger UI "Failed to fetch" errors when APIs declare public URLs different from their internal fetch URLs. Falls back to previous behavior if no servers are declared.
- **Nullable warning in `KoalesceMiddleware`**: Fixed CS8618 warning for `_mergedEndpoint` field.

---

## [1.0.0-beta.1] - 2026-02-01

First **beta release** of `Koalesce` - a library for merging multiple OpenAPI specifications into a single unified definition.

### Features

- **OpenAPI 3.1.0 Support**: Full compatibility with `OpenAPI 3.0` and `3.1` specifications via `Microsoft.OpenApi 2.0`.
- **Multiple Source Types**
  - HTTP/HTTPS URLs for live API endpoints.
  - Local file paths (JSON/YAML) for offline specifications.
- **Smart Schema Conflict Resolution**: Automatic renaming of conflicting schemas using configurable patterns.
- **Virtual Prefix Routing**: Namespace paths per source to avoid route collisions (e.g., `/inventory/products`, `/orders/products`).
- **Path Exclusion**: Filter out specific paths per source using exact matches or wildcards.
- **Caching**: Built-in response caching with configurable expiration.
- **ASP.NET Core Integration**: Middleware for serving merged specs at a configurable endpoint.
- **Resilient Loading**: Configurable behavior for unreachable sources (skip or fail-fast).
- **Security Preservation**: Maintains downstream API security schemes in merged output.

### Targets

- .NET 8.0 (LTS)
- .NET 10.0 (LTS)

### Migration from Alpha

If upgrading from `Koalesce.OpenAPI (now Deprecated)` alpha versions:

- Package renamed from `Koalesce.OpenAPI` to `Koalesce`.
- `Koalesce.Core` is now bundled internally (no separate package needed).
- Configuration structure unchanged - `appsettings.json` files remain compatible.

#### ⚠️ Breaking Changes

- `SchemaConflictPattern` default value is now `{Prefix}{SchemaName}`.
- `MergedDocumentPath` is now `MergedEndpoint`.
