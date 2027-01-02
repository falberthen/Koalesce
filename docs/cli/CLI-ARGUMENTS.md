# ⚙️ Koalesce CLI - Arguments Reference

Full arguments reference for **Koalesce CLI**.

---

| Option       | Shortcut   | Required |                                                             |
| ------------ | ---------- | -------- | ----------------------------------------------------------- |
| `--config`   | `-c`       | 🔺Yes   | Path to your configuration `.json` file.                    |
| `--output`   | `-o`       | 🔺Yes   | Path for the merged OpenAPI spec file.                      |
| `--report`   | `-r`       | No       | Path for the merge report (`.json` or `.html`).             |
| `--insecure` | `-k`, `-i` | No       | Skip SSL certificate validation (for self-signed certs).    |
| `--verbose`  |            | No       | Enable detailed logging.                                    |
| `--version`  |            | No       | Display current version.                                    |

> 💡 **Note:** a relative `FilePath` in the configuration file is resolved from the folder of that file.

## Exit codes

| Code | Meaning                                                             |
| ---- | ------------------------------------------------------------------- |
| `0`  | Merge completed. Sources that were not loaded are listed.           |
| `1`  | Invalid arguments or configuration, or a 3.x source in a merge to 2.0 without `AllowMajorVersionDowngrade`. |
| `2`  | No source could be loaded, or one failed with `FailOnSourceLoadError`. |
| `3`  | A file could not be written.                                        |
| `99` | Unexpected error.                                                   |
