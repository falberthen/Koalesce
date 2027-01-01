# Koalesce

![Koalesce](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/koalesce_small.png)

**Koalesce** is an open-source .NET library for merging and sanitizing OpenAPI specifications.

<br/>

![.NET](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet) ![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet) [![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT) [![Donate](https://img.shields.io/badge/Donate-PayPal-blue.svg)](https://www.paypal.com/donate?business=CFZAMDPCTKZY6&item_name=Koalesce&currency_code=CAD)

![Tests](https://github.com/falberthen/Koalesce/actions/workflows/tests.yml/badge.svg) ![GitHub Issues](https://img.shields.io/github/issues/falberthen/Koalesce)

⭐ **If you find Koalesce useful, please consider giving it a star!** It helps others discover the project.  

[![GitHub stars](https://img.shields.io/github/stars/falberthen/Koalesce?style=social)](https://github.com/falberthen/Koalesce/stargazers)

---

## 🧩 The Problem

Working with OpenAPI specifications? You're probably dealing with:

**Multiple APIs (Microservices)**
- 🔀 Frontend teams juggling **multiple Swagger UIs** across services.
- 📚 Scattered API documentation with no **unified view for consumers**.
- 🛠️ Client SDK generation from **scattered, disconnected specs**.

**Even a single API**
- 🧹 Specs exposing **internal or admin endpoints** that shouldn't be public.
- 🔄 Legacy specs stuck on **older OpenAPI versions** needing conversion.
- 🏷️ Tags and paths that need **reorganization** before publishing.

---

## 💡 The Solution

**Koalesce adapts to what you need:**

![Koalesce](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/koalesce_diagram.png)

---

## 📦 Quick Start

### 1️⃣ Install

Install it based on how you want to use Koalesce.

[![NuGet](https://img.shields.io/nuget/vpre/Koalesce.svg?style=flat&label=Koalesce)](https://www.nuget.org/packages/Koalesce)

```sh
# Koalesce as an ASP.NET Core Middleware (for applications)
dotnet add package Koalesce --prerelease
```

[![NuGet](https://img.shields.io/nuget/vpre/Koalesce.CLI.svg?style=flat&label=Koalesce.CLI)](https://www.nuget.org/packages/Koalesce.CLI)

```bash
# Koalesce as a CLI standalone tool
dotnet tool install --global Koalesce.CLI --prerelease
```

### 2️⃣ Configure

#### Multiple APIs *(merge specs from URLs or files)*
```json
// appsettings.json
{
  "Koalesce": {
    "OpenApiVersion": "3.1.0",
    "Info": {
      "Title": "My 🐨Koalesced API",
      "Description": "Unified API aggregating multiple services"
    },
    "Sources": [
      {
        "Url": "https://localhost:8002/swagger/v1/swagger.json",
        "VirtualPrefix": "/catalog",
        "PrefixTagsWith": "Products",
        "ExcludePaths": ["/internal/*", "*/admin/*"]
      },
      {
        "Url": "https://localhost:8003/swagger/v1/swagger.json",
        "VirtualPrefix": "/inventory",
        "PrefixTagsWith": "Inventory"
      }
    ],    
    "MergedEndpoint": "/swagger/v1/apigateway.yaml", // ignored when using CLI
    "MergeReportEndpoint": "/koalesce/report.html" // optional detailed report
  }
}
```

> 💡 When you use a gateway, `VirtualPrefix` must match the route prefix that it forwards to each service.

#### Single API *(sanitize, filter, convert)*
```json
// appsettings.json
{
  "Koalesce": {
    "OpenApiVersion": "3.1.0", // convert from any version to OpenAPI 3.1
    "Info": {
      "Title": "My Public API",
      "Description": "Clean, public-facing API specification"
    },
    "Sources": [
      {
        "Url": "https://localhost:8002/swagger/v1/swagger.json",
        "ExcludePaths": ["/internal/*", "*/admin/*", "/debug/*"],
        "PrefixTagsWith": "v2"
      }
    ],
    "MergedEndpoint": "/swagger/v1/public-api.yaml", // the processed spec endpoint
    "MergeReportEndpoint": "/koalesce/report.html"
  }
}
```

### 3️⃣ Run it!

#### Option A: Middleware (ASP.NET Core)
```csharp
// Program.cs
builder.Services.AddKoalesce(builder.Configuration);

var app = builder.Build();
app.UseKoalesce(); // before the gateway middleware
```

![Koalesce Report Screenshot](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/Screenshot_Swagger.png)

#### Option B: Using the CLI Tool
```bash
  koalesce -c .\settings.json -o .\Output\mergedspec.yaml --report .\Output\report.html
```

![Koalesce CLI Screenshot](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/Screenshot_CLI_Sample.png)

💡 The CLI processes OpenAPI specifications directly into a file on disk without requiring a host application.

---

### Merge Report

Koalesce generates a structured report summarizing everything that happened during the merge.
Available as a formatted `HTML` page, or `JSON` based on the file path and extension **you defined**.

- **Middleware:** set `MergeReportEndpoint` (e.g., `/merge-report.html`, `/api/report.json`) to serve the report.
- **CLI:** use `--report <path>` to export the report to disk (e.g., `--report ./output/report.html`).


![Koalesce Report Screenshot](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/Screenshot_Report.png)

---

## 📐 How It Works

**1. Load Sources**
- Read from URLs (`https://api.com/swagger.json`) or local files (`./path/localspec.yaml`). 
- Supports OpenAPI 2.0, 3.0.x, 3.1.x, 3.2.x in JSON and YAML formats.

**2. Transform**  
- Exclude endpoints with wildcard patterns (`ExcludePaths`).
- Prefix tags for better grouping (`PrefixTagsWith`).
- Convert between OpenAPI versions and output formats.
- Orphaned schemas are automatically cleaned up.

**3. Merge** *(when 2+ sources are provided)*
- Path conflicts are handled by your choice: *VirtualPrefix*, *First Wins*, or *Fail-Fast*. 
- Schemas with the same name are kept once when identical, and auto-renamed when different (e.g., `Inventory.Product` → `InventoryProduct`).

**4. Output**  
- A single, clean OpenAPI spec (JSON or YAML), targeting any version, ready for Swagger UI, Scalar, Kiota, or NSwag.

---

### 🌞 Where Koalesce Shines

#### Multiple APIs *(merge specs from URLs or files)* → Unified Spec
- ✅ **Gateway/BFF contract aggregation**: Merge multiple API specs into the single one that a gateway or BFF layer needs to expose, without hand-writing aggregation logic.
- ✅ **Developer Portals**: Publish a single API reference for partners without exposing internal service boundaries.
- ✅ **Client SDK Generation**: Generate one SDK from the unified spec (Kiota, NSwag, AutoRest) instead of managing multiple clients.
- ✅ **Mixed OpenAPI Versions**: Merge specs from different OpenAPI versions (2.0, 3.0.x, 3.1.x) into one normalized output.

#### Single API → Curate Your Spec
- ✅ **Public API Publishing**: Strip internal, admin, or debug endpoints before sharing specs externally.
- ✅ **Version Conversion**: Convert a legacy Swagger 2.0 spec to OpenAPI 3.1 with a single configuration.
- ✅ **Spec Cleanup**: Remove unused schemas, reorganize tags, and filter paths — all through the same pipeline.

#### Both
- ✅ **CI/CD Validation**: Validate and process API contracts in your pipeline using `strict mode`.

> 💡 **Tip:** For internal service-to-service communication, prefer direct service calls with dedicated clients per service to avoid tight coupling and unnecessary Gateway overhead.

---

### 🧠 Design Philosophy

**Koalesce** balances **Developer Experience** with architectural governance:

- **Resilient by Default:** Skips unreachable services and duplicate paths with warnings.
- **Strict by Choice:** Can be configured to fail on unreachable services or route collisions — useful for CI/CD pipelines or while developing.

**Koalesce** respects **your APIs as the *source of truth***, mutating only when necessary or convenient:

- **Preserve First:** Original paths, descriptions, operations, and responses remain unchanged.
- **Mutate When Required:** Automatically resolves conflicts (e.g., schema name collisions: Product → CustomersProduct vs InventoryProduct).
- **Mutate When Convenient:** Optional features like `PrefixTagsWith`, `VirtualPrefix`, `ExcludePaths` enhance organization and visibility.
- **Predictable:** Same inputs always produce the same output.

---

## 🚧 Limitations

- `webhooks` are not merged. They describe calls that a service makes, not routes of your APIs.
- A `$ref` to another file is not supported, and a warning is logged. Bundle the files first, with a tool such as [Redocly CLI](https://redocly.com/docs/cli/commands/bundle).
- Paths that differ only in the name of a parameter, such as `/users/{id}` and `/users/{userId}`, are both kept, and a warning is logged. Use `VirtualPrefix` to separate them.

---

## 📜 Important Links

- 📖Configuration and advanced usage
  - [Koalesce Configuration Reference](https://github.com/falberthen/Koalesce/blob/master/docs/CONFIGURATION.md)
  - [Koalesce CLI Arguments Reference](https://github.com/falberthen/Koalesce/blob/master/docs/cli/CLI-ARGUMENTS.md)
  - [Conflict Resolution Strategies](https://github.com/falberthen/Koalesce/blob/master/docs/CONFLICT-RESOLUTION.md)
- 📖 Changelogs
  - [Koalesce Changelog](https://github.com/falberthen/Koalesce/blob/master/docs/CHANGELOG.md)
  - [Koalesce.CLI Changelog](https://github.com/falberthen/Koalesce/tree/master/docs/cli/CHANGELOG.md)
  
---

## 📧 Support & Contributing

- **Issues**: Report bugs or request features via [GitHub Issues](https://github.com/falberthen/Koalesce/issues).
- **Contributing**: Contributions are welcome! Please read [CONTRIBUTING.md](https://github.com/falberthen/Koalesce/tree/master/docs/CONTRIBUTING.md) before submitting PRs.
- **Sample Projects**: Check out [Koalesce.Samples](https://github.com/falberthen/Koalesce/tree/master/samples) for complete gateways with **Ocelot** and **YARP**.

---

## 📝 License

Koalesce is licensed under the [**MIT License**](https://github.com/falberthen/Koalesce/blob/master/LICENSE).

---

>⚠️ **Migration:** The packages [Koalesce.OpenAPI alpha.*](https://www.nuget.org/packages/Koalesce.OpenAPI/1.0.0-alpha.12) and [Koalesce.OpenAPI.CLI alpha.*](https://www.nuget.org/packages/Koalesce.OpenAPI.CLI/1.0.0-alpha.12.3) are now deprecated.
Please migrate to `Koalesce` and `Koalesce.CLI`.

<br/>

<p align="center">
  Made with ❤️ by <a href="https://github.com/falberthen">Felipe Henrique</a>


</p>
