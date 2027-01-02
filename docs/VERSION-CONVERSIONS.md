# 🔄 Koalesce - Version Conversions

Sources can use 2.0 or any 3.0.x, 3.1.x and 3.2.x version, and **Koalesce** converts them to the `OpenApiVersion` of the [configuration](CONFIGURATION.md).

| Source | `OpenApiVersion` | Result |
|--------|--------|--------|
| 2.0 | 2.0 or 3.x | Merged |
| 3.x | 3.x | Merged |
| 3.x | 2.0 | Stops the merge, unless `AllowMajorVersionDowngrade` is `true` |

An older version cannot describe every feature of a newer one. The log, the merge report (`conversionLosses`) and the CLI output show what each source changed or lost. Nothing is lost when a source is converted to a newer version. The main cases are below, and the library that writes the document describes [the other ones](https://learn.microsoft.com/en-us/openapi/openapi.net/earlier-version-serialization).

---

## From 3.2 to 3.1 or 3.0

| Feature in the source | In the merged document |
|-----------------------|------------------------|
| `querystring` parameters | Written as `query` parameters |
| Other features of 3.2, such as `QUERY` methods | Written as extensions, such as `x-oai-additionalOperations`, or simplified |

---

## From 3.1 or 3.2 to 3.0

| Feature in the source | In the merged document |
|-----------------------|------------------------|
| New schema keywords, such as `if` and `prefixItems` | Written as extensions, such as `x-jsonschema-if` |
| Schemas with several types | Written as `anyOf` |
| `webhooks` | Written as `x-webhooks` |
| Operations without responses | Receive a response with the description `Undocumented response.` |
| Mutual TLS | Written as an `http` scheme named `mutualTLS` |

---

## From 3.x to 2.0

| Feature in the source | In the merged document |
|---------|-----------------------------|
| `oneOf` and `anyOf` | Only the first option is written |
| `not`, `callbacks`, `links`, discriminator `mapping` and cookie parameters | Removed |
| `webhooks` | Written as `x-webhooks` |
| Schemas with several types | Written without a type |
| Parameters with objects | Written as text |
| Different content for each format | Only one is described. JSON is preferred, unless a form has a file |
| OpenID Connect and mutual TLS | Written without details |
| Several OAuth flows | Only one is written |
| Servers with different addresses | Only the first is written. Use `ApiGatewayBaseUrl` to replace it |
| Server variables | Replaced with their default values |

---

## Sources with errors

Koalesce corrects these errors, writes a warning in the log and continues:

| In the source | In the merged document |
|---------------|------------------------|
| Invalid characters in a component name | Renamed, such as `Page[Order]` to `Page_Order`. Not needed in 2.0 |
| Undefined or invalid security scheme | Written as an API key, so the operation does not look public |
| Invalid value, such as `maxLength: "64kb"` | Removed |
| Path without the first slash | The slash is added |
| Reference to a missing component | The component is added without details. A missing parameter is removed |

---

## Not converted

- Fields next to a `$ref` in a 2.0 or 3.0 source are ignored, as these versions require.
- Extensions (`x-...`) are copied. Only their references are updated.
- A `$ref` inside an example is data, so it is not followed.
