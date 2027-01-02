# Development Guidelines

Practices for everyone who changes this repository, people and AI agents alike. For branches, commits and pull requests, see [CONTRIBUTING.md](docs/CONTRIBUTING.md).

## Purpose

Koalesce merges OpenAPI specifications of different versions into a single one. The merged document must be valid and keep the contract of every source.

- Support any API that follows a supported OpenAPI version. Never write code for one specific API.
- Never change or lose part of a contract silently. Report it in the log or in the merge report.

## Clarity

- Put conditions in variables or methods with meaningful names, such as `bool isResponse = ...`.
- Keep methods small, with one responsibility. Avoid nested ternaries and long expressions.
- Prefer clear code over fewer lines.
- Write a `<summary>` of one or two short sentences that says what the type or method does.
- Write inline comments only for facts that the code cannot show, in one sentence.

## Reuse

- Use what .NET and the referenced libraries already offer before writing your own version.
- Use the constants of the libraries instead of magic strings, such as `OpenApiConstants.Paths` and `MediaTypeNames.Application.Json`. When none exists, declare a named constant if the text is repeated or its meaning is not obvious.
- Look for an existing helper before creating a new one.

## Simplicity

- Solve the problem with the smallest change that is still clear. Remove code that is no longer used.
- Before adding a class for a rare case, check that it happens in real specifications.
- Fix a cause in one place instead of compensating for it in several.

## Tests

- Cover each fix and feature with a test that fails without the change.
- Test the merged document, not internal classes.
- A refactoring must not change the expected results of existing tests.
- Run `dotnet test` before submitting. The tests run on .NET 8 and .NET 10.

## Documentation

- Update the files in `docs` when a setting or a behavior changes, and add the change to `docs/CHANGELOG.md`.
- Fix each known problem, or document it as a limitation.
