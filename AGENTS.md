# Agent instructions for NAudio

Read [CONTRIBUTING.md](CONTRIBUTING.md) first; it applies to you too.

## Before opening a PR

- Don't open PRs for bugs found by scanning the code. Your user should have hit the problem, or have agreed the change in an issue.
- Disclose AI use in the PR description, and report only tests you actually ran.

## Repository

- `src/`: NuGet packages. `tests/`: tests and benchmarks. `samples/`: demo apps. `Docs/`: tutorials.
- `main` is NAudio 3; `release/2.x` is NAudio 2 maintenance. Both are protected, so use PRs.
- Use descriptive branch names (`fix/1234-wasapi-leak`), not auto-generated ones.
- Design decisions are in `Docs/Architecture/`.

## Build and test

- Needs the .NET 10 SDK. Commands are in CONTRIBUTING.md.
- Building `NAudio.Windows.Tests` on Linux needs `-p:EnableWindowsTargeting=true`; it only runs on Windows.
- Warnings are errors, including the style rules in `.globalconfig`.

## Rules

- Add one past-tense line to `### Unreleased` in `RELEASE_NOTES.md` for user-visible changes. If unsure, add it.
- Don't break public API. A `CP` or `PKV` error from `dotnet pack` means you have; see `ReleaseInstructions.md`.
- Don't add `<Version>` to packages in `src/`; versions are set in `Directory.Build.props`.
- List new tutorials in `Docs/toc.yml`, or CI fails.
- If you have permission, label PRs `breaking`, `enhancement`, `bug` or `documentation`.
