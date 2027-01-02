# Changelog [Koalesce.CLI]

All notable changes to **Koalesce.CLI** will be documented in this file.

> This changelog follows [Keep a Changelog](https://keepachangelog.com/en/1.0.0/) and [Semantic Versioning](https://semver.org/).

---

## [1.0.0-beta.12] - 2027-01-02

### Added

- **Losses in Swagger 2.0 output**: A warning after the summary now shows what each source changed or lost.

### Fixed

- **Banner**: The banner no longer stretches to about 500 columns when the output goes to a file or a CI log.

### Changed

- Updated `Koalesce` dependency to `1.0.0-beta.12`. See the [Koalesce changelog](https://github.com/falberthen/Koalesce/blob/master/docs/CHANGELOG.md).

#### ⚠️ Breaking Changes

These affect your configuration file and return exit code `1`:

- **Renamed settings**: `SkipIdenticalPaths` is now `PathConflictStrategy`, and `FailOnServiceLoadError` is now `FailOnSourceLoadError`.
- **Unknown settings**: An old or misspelled setting now stops the merge, and the message shows its name.
- **Major versions**: A source in OpenAPI 3.x now stops a merge to Swagger 2.0. Set `AllowMajorVersionDowngrade` to `true` to accept the losses.

---

## [1.0.0-beta.11] - 2026-12-26

### Fixed

- **Relative paths**: A relative `FilePath` is now resolved from the folder of the configuration file. Previously, it was resolved from the folder where the tool is installed, and the file was not found.
- **Report folder**: `--report` now creates its folder when it does not exist, as `--output` already does.
- **Report format**: `--report` now writes HTML for the `.htm` extension. Previously, it wrote JSON.

### Changed

- New console interface: progress while merging, a table with the status of each source and the reason of a failure, and a summary of the merge.
- Errors and warnings are written to the standard error stream, and colors are turned off when the output is redirected or `NO_COLOR` is set.
- Updated `Koalesce` dependency to `1.0.0-beta.11`. See the [Koalesce changelog](https://github.com/falberthen/Koalesce/blob/master/docs/CHANGELOG.md), which has breaking changes.

#### ⚠️ Breaking Changes

- **Exit codes**: Invalid settings now return `1`, sources that cannot be loaded return `2`, and files that cannot be written return `3`. Previously, most of them returned `99`.

---

## [1.0.0-beta.10] - 2026-02-24

### Changed

- Updated `Koalesce` dependency to `1.0.0-beta.10`.

---

## [1.0.0-beta.9] - 2026-02-21

### Changed

- Updated `Koalesce` dependency to `1.0.0-beta.9`.

---

## [1.0.0-beta.8] - 2026-02-15

### Added

- **`--report` flag**: Export a structured merge report to disk. Supports `.json` for raw JSON and `.html` for a formatted HTML page. The report summarizes sources loaded, conflicts resolved, deduplications, excluded/skipped paths, and summary counts.

### Changed

- Updated `Koalesce` dependency to `1.0.0-beta.8`.

---

## [1.0.0-beta.7] - 2026-02-13

### Fixed

- Fixed issue that prevented using --config or --output with relative paths.
- Fixed duplicated logging registry that could reset the custom verbose/non-verbose logging setup.

### Changed

- UI now uses the term `specifications` instead of `definitions` when referring to the loaded OpenAPI specs.
- Updated `Koalesce` dependency to `1.0.0-beta.7`

---

## [1.0.0-beta.6] - 2026-02-13

### Changed

- Updated `Koalesce` dependency to `1.0.0-beta.6`:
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

### Changed
- Updated `Koalesce` dependency to `1.0.0-beta.5`:
  - #### Fixed
    - **Leading wildcard patterns in ExcludePaths**: Fixed `*/segment/*` patterns not matching paths correctly. Patterns like `*/admin/*` now properly match paths containing `/admin/` anywhere (e.g., `/api/admin/users`, `/v1/admin/settings`).

---

## [1.0.0-beta.4] - 2026-02-05

### Changed

- Updated `Koalesce` dependency to `1.0.0-beta.4`.
- **Microsoft.OpenApi upgrade**: Updated from `2.0.0` to `3.3.1`.
- **Central package management**: Migrated to `Directory.Packages.props` for centralized NuGet package versions.

### Improved

- **UX Improvements**:
   - When not able to load sources, in a non-strict configuration mode (FailOnServiceLoadError = false), UI will display `[Not loaded]` after the Url or FilePath.
   - **Internal errors and Exceptions** are only displayed if parameter `--verbose` is used. Otherwise, they're wrapped with friendly messages.

---

## [1.0.0-beta.3] - 2026-02-02

### Added

- **SSL bypass flag**: Added `--insecure` (`-k`, `-i`) option to skip SSL certificate validation when fetching API specs from sources with self-signed certificates.
- **Option shortcuts**: Added `-o` for `--output` and `-c` for `--config`.
- **Banner on empty args**: Shows the Koalesce banner when running `koalesce` without arguments.

### Changed

- Updated `Koalesce` dependency to `1.0.0-beta.3`.
- Output path using the same font color used for loaded sources.
- Removed default config file name "appsettings.json" from error message when argument is missing.

### Improved

- **Categorized error messages**: More descriptive error messages with exit codes (1=config, 2=network, 3=file, 99=unexpected).

---

## [1.0.0-beta.2] - 2026-02-01

### Changed

- Updated `Koalesce` dependency to `1.0.0-beta.2`.

---

## [1.0.0-beta.1] - 2026-02-01

First **beta release** of `Koalesce.CLI` - a command-line tool for merging OpenAPI specifications using `Koalesce`.

### Features

- **Merge Command**: Merge multiple OpenAPI specs into a single file.
- **Configuration-Based**: Uses a `.json` file for source definitions.
- **Multiple Output Formats**: JSON and YAML output support.
- **Verbose Mode**: `--verbose` flag for detailed operation logging.

### Installation

```bash
dotnet tool install --global Koalesce.CLI --prerelease
```

### Usage

```bash
koalesce --config ./config/appsettings.json --output ./merged-specs/apigateway.yaml --verbose
```

### Targets

- .NET 8.0 (LTS)
- .NET 10.0 (LTS)

### Migration from Alpha

If upgrading from `Koalesce.OpenAPI.CLI` alpha versions:

- Package renamed from `Koalesce.OpenAPI.CLI (now Deprecated)` to `Koalesce.CLI`.
- Command syntax unchanged.
- Configuration files remain compatible.
