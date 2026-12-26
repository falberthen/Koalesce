# Koalesce

![Koalesce](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/koalesce_small.png)

**One OpenAPI contract for all the APIs behind your .NET gateway.**

Koalesce is an ASP.NET Core middleware that reads the OpenAPI specs of your services and serves them as a single document, with no file to maintain by hand.

[![NuGet](https://img.shields.io/nuget/vpre/Koalesce.svg?style=flat&label=Koalesce)](https://www.nuget.org/packages/Koalesce) ![Tests](https://github.com/falberthen/Koalesce/actions/workflows/tests.yml/badge.svg) ![.NET](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet) ![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet) [![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT) [![Donate](https://img.shields.io/badge/Donate-PayPal-blue.svg)](https://www.paypal.com/donate?business=CFZAMDPCTKZY6&item_name=Koalesce&currency_code=CAD)

⭐ **If you find Koalesce useful, please consider giving it a star!** It helps others discover the project.

[![GitHub stars](https://img.shields.io/github/stars/falberthen/Koalesce?style=social)](https://github.com/falberthen/Koalesce/stargazers)

---

## 🧩 Why Koalesce

Your gateway exposes one address, but each service behind it still has its own spec. Your frontend needs one contract, to browse in a single Swagger UI and to generate a single client with tools like Kiota or NSwag.

Putting the specs together is harder than it looks. Services repeat paths, schema names and operation ids, and a careless merge gives you a contract that is valid but wrong.

![Koalesce](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/koalesce_diagram.png)

For example, when Catalog and Inventory both define a different `Product`:

| Service | Original | Merged |
|---|---|---|
| Catalog | `/api/products` → `Product` | `/catalog/api/products` → `CatalogProduct` |
| Inventory | `/api/products` → `Product` | `/inventory/api/products` → `InventoryProduct` |
| Both | `ProblemDetails` *(identical)* | `ProblemDetails` *(kept once)* |

---

## 📦 Quick Start

### 1️⃣ Install

```sh
dotnet add package Koalesce --prerelease
```

### 2️⃣ Configure

```json
// appsettings.json
{
  "Koalesce": {
    "Info": { "Title": "My 🐨Koalesced API" },
    "Sources": [
      {
        "Url": "https://localhost:8001/swagger/v1/swagger.json",
        "VirtualPrefix": "/catalog",
        "ExcludePaths": ["/internal/*"]
      },
      {
        "Url": "https://localhost:8002/swagger/v1/swagger.json",
        "VirtualPrefix": "/inventory"
      }
    ],
    "MergedEndpoint": "/swagger/v1/apigateway.yaml",
    "ApiGatewayBaseUrl": "https://localhost:5000"
  }
}
```

> `VirtualPrefix` must match the route prefix that your gateway forwards to each service.

### 3️⃣ Run

```csharp
// Program.cs
builder.Services.AddKoalesce(builder.Configuration);

var app = builder.Build();
app.UseKoalesce(); // before the gateway middleware
```

The merged spec is now at `/swagger/v1/apigateway.yaml`. Point Swagger UI, Scalar or your client generator to it:

```sh
kiota generate -l TypeScript -c ApiClient -d https://localhost:5000/swagger/v1/apigateway.yaml -o ./client
```

![Swagger UI with the merged spec](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/Screenshot_Swagger.png)

See the [samples](https://github.com/falberthen/Koalesce/tree/master/samples) for complete gateways with **Ocelot** and **YARP**.

---

## ✨ What It Does

- **Resolves conflicts:** Components with the same name are kept once when identical, and renamed when different. All references follow. [See the rules](https://github.com/falberthen/Koalesce/blob/master/docs/CONFLICT-RESOLUTION.md).
- **Hides internal endpoints:** `ExcludePaths` removes paths, with wildcards, and the schemas that only they use.
- **Organizes tags:** `PrefixTagsWith` groups the operations of each service.
- **Mixes versions and formats:** Reads OpenAPI 2.0, 3.0, 3.1 and 3.2 in JSON or YAML, and writes the version you choose.
- **Tolerates failures:** A service that is down is skipped with a warning. Set `FailOnServiceLoadError` to fail instead.
- **Shows what changed:** `MergeReportEndpoint` serves a report of everything that was renamed, deduplicated or removed.

![Merge report](https://raw.githubusercontent.com/falberthen/Koalesce/master/img/Screenshot_Report.png)

---

## 🔧 Other Ways to Use It

- **Without a host application:** [Koalesce.CLI](https://github.com/falberthen/Koalesce/blob/master/docs/cli/README.nuget.md) writes the merged spec to a file. Use it in CI/CD, or when your gateway is not .NET.
- **With a single API:** The same options filter, clean up and convert one spec before you publish it. [See an example](https://github.com/falberthen/Koalesce/blob/master/docs/CONFIGURATION.md#using-koalesce-with-a-single-source).

---

## 🚧 Limitations

- `webhooks` are not merged. They describe calls that a service makes, not routes of your gateway.
- A `$ref` must point to `#/components`. References to other parts of a document, such as `#/paths`, are not supported.

---

## 📖 Documentation

- [Configuration](https://github.com/falberthen/Koalesce/blob/master/docs/CONFIGURATION.md)
- [Conflict resolution](https://github.com/falberthen/Koalesce/blob/master/docs/CONFLICT-RESOLUTION.md)
- [Changelog](https://github.com/falberthen/Koalesce/blob/master/docs/CHANGELOG.md)
- [Contributing](https://github.com/falberthen/Koalesce/blob/master/docs/CONTRIBUTING.md) and [issues](https://github.com/falberthen/Koalesce/issues)

---

Koalesce is licensed under the [MIT License](https://github.com/falberthen/Koalesce/blob/master/LICENSE).

> ⚠️ **Migration:** The packages `Koalesce.OpenAPI` and `Koalesce.OpenAPI.CLI` are deprecated. Please migrate to `Koalesce` and `Koalesce.CLI`.

<p align="center">
  Made with ❤️ by <a href="https://github.com/falberthen">Felipe Henrique</a>
</p>
