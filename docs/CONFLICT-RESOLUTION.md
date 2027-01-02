# 🔀 Conflict Resolution

When merging multiple OpenAPI specs, conflicts are inevitable. Koalesce handles **path conflicts** and **schema conflicts** with explicit strategies — no silent data loss.

---

## 🟰 Identical Paths

When two services define the same path and method (e.g., `GET /api/health`), there's no perfect solution. Different methods of the same path are not a conflict, and all of them are kept. Paths that differ only in the names of their parameters, such as `/users/{id}` and `/users/{userId}`, are the same path, with the names of the first source. Koalesce gives you three strategies — each with clear trade-offs:

### Strategy 1️⃣: VirtualPrefix (Preserve All Paths) ⭐ Recommended
```json
{
  "Sources": [
    { "Url": "https://inventory-api/swagger.json", "VirtualPrefix": "/inventory" },
    { "Url": "https://catalog-api/swagger.json", "VirtualPrefix": "/catalog" }
  ]
}
```

**Result:**
```
Original paths:          Merged spec:
/api/health       →      /inventory/api/health
/api/health       →      /catalog/api/health
```

**✅ Pros:**
- All endpoints preserved.
- No data loss.
- Explicit service boundaries in merged spec.

**⚠️ Cons:**
- **Requires Gateway URL rewrite** (Ocelot, YARP, Kong, etc.).
- Gateway must strip prefix before routing to actual service.
- More configuration needed.

**Use when:** You have a Gateway and want complete API coverage.


### Strategy 2️⃣: First Source Wins (Default)

```json
{
  "Sources": [
    { "Url": "https://inventory-api/swagger.json" },
    { "Url": "https://catalog-api/swagger.json" }
  ]
}
```

**Result:**
```
Source            Operation         Merged spec
Inventory API  →  GET /api/health → ✅ Included
Catalog API    →  GET /api/health → ⚠️ Skipped (warning logged)
```

**✅ Pros:**
- Zero Gateway configuration.
- Predictable behavior.
- Works out-of-the-box.

**⚠️ Cons:**
- **Later sources lose conflicting operations**.
- Not suitable if you need all endpoints.
- Health checks, status endpoints often duplicated.

**Use when:** You're okay with losing duplicate paths, or paths are naturally unique


### Strategy 3️⃣: Fail-Fast (Strict Mode)
```json
{
  "Sources": [
    { "Url": "https://inventory-api/swagger.json" },
    { "Url": "https://catalog-api/swagger.json" }
  ],
  "PathConflictStrategy": "Fail"
}
```

**Result:**
```
❌ KoalesceIdenticalPathFoundException
   Duplicate path detected: /api/health
   Sources: inventory-api, catalog-api
```

**✅ Pros:**
- Forces you to resolve conflicts explicitly.
- Perfect for CI/CD validation.
- No silent data loss.

**⚠️ Cons:**
- Requires upfront path design coordination
- Fails on common paths like `/health`, `/ready`

**Use when:** You want strict contract enforcement or are validating service designs

---

## 🟰 Identical Schemas

When multiple APIs define schemas with the same name, Koalesce first checks whether the schemas are **structurally identical**, including every schema they reference. Identical schemas are **deduplicated** — only one copy is kept and all references from both sources point to it. This is particularly common with framework-generated types like ASP.NET Core's `ProblemDetails` and `ValidationProblemDetails`, which appear identically across every microservice.

When schemas with the same name have **different content**, Koalesce automatically renames them using the pattern `{Prefix}{SchemaName}`, which you can change with `SchemaConflictPattern`.

**Conflict Behavior (when schemas are structurally different):**

| Scenario | Result |
| --- | --- |
| All sources have `VirtualPrefix` | **All** schemas are renamed (e.g., `InventoryProduct`, `CatalogProduct`) |
| Some sources have `VirtualPrefix` | The prefixed sources' schemas are renamed |
| Neither source has `VirtualPrefix` | First schema keeps original name. Second uses **Sanitized API Title** as prefix. |

💡**Notes:** 
- When falling back to the API Title, Koalesce sanitizes the string (PascalCase, alphanumeric only) to ensure valid C# identifiers. For example, `"Sales API v2"` becomes `SalesApiV2`.
- The same rules apply to all other components, such as `parameters`, `responses` and `requestBodies`.

**Prefix Priority:**

1. **VirtualPrefix** (if configured): `/inventory` → `InventoryProduct`
2. **API Name** (sanitized): `Koalesce.Samples.InventoryAPI` → `KoalesceSamplesInventoryAPIProduct`

---

## 🔐 Identical Security Schemes

When multiple APIs define security schemes with the same key (e.g., `"bearerAuth"`), Koalesce compares their functional properties (`type`, `scheme`, `name`, `in`, `bearerFormat`, `openIdConnectUrl`, `flows`). Identical schemes are **deduplicated**; conflicting schemes are **renamed** using the same rules as schema conflicts.

**Conflict Behavior:**

| Scenario | Result |
| --- | --- |
| Schemes are semantically identical | **Deduplicated** — only one copy is kept |
| Both sources have `VirtualPrefix` | **Both** schemes are renamed (e.g., `InventorybearerAuth`, `CatalogbearerAuth`) |
| Only one source has `VirtualPrefix` | Only the prefixed source's scheme is renamed |
| Neither source has `VirtualPrefix` | First scheme keeps original name. Second uses **Sanitized API Title** as prefix. |

> 💡 **Note:** Security references in both document-level and operation-level `security` requirements are automatically rewritten to match the renamed scheme keys.

---

## 🆔 Operation Ids

An `operationId` must be unique in the merged document.

| Scenario | Result |
| --- | --- |
| Source has `VirtualPrefix` | Always prefixed (e.g., `inventory_GetProducts`) |
| Source has no `VirtualPrefix` | Kept, unless an earlier source already uses it. Then it uses **Sanitized API Title** as prefix. |

> 💡 **Note:** `links` are updated to match the new ids and paths.

A `webhook` whose name another source already uses also receives the prefix. A `VirtualPrefix` does not change the names of webhooks.

---

## 🤔 Which strategy is the best for you?

Conflicts are an **architectural decision**, not a technical problem. Koalesce makes the trade-offs explicit and lets you choose the strategy that fits your architecture.

**Recommendation:**
  - Use `VirtualPrefix` with a Gateway for production.
  - Use `First Wins` for simple scenarios or development.
  - Use `Fail-Fast` in CI/CD to enforce path uniqueness.
