# Contributing to NAudio

Thanks for your interest in improving NAudio. Please bear in mind that NAudio is maintained in my spare time, so I cannot guarantee to respond rapidly to issues or pull requests. The most valuable contributions are ones that fix problems you have encountered while using NAudio, or add something you need.

## Questions and bug reports

- For "how do I...?" questions, use [Discussions](https://github.com/naudio/NAudio/discussions).
- For bugs, open an [issue](https://github.com/naudio/NAudio/issues) with your NAudio version, .NET version, OS, audio hardware if relevant, and a short code sample that shows the problem.

## Before you open a pull request

It's fine to **go straight to a PR** for a small fix to a bug you have hit, or for a documentation correction.

However, we generally prefer you to **open an issue first** for new features, public API changes or large refactors.

Please also note that I may decline a PR, or implement it differently, even if the code is correct. This is because every addition has to be supported for years.

## AI-assisted contributions

AI tools are welcome, on these conditions:

- Say in the PR that you used one, and roughly how.
- Understand the change, and be able to answer review questions yourself.
- Run the code and tests yourself. This is especially important for any changes relating to playback and recording devices - we need to know which operating system you tested on and which devices.
- Submit only work that can be released under the MIT license.

Please don't send unsolicited PRs from automated bug-finding across many projects. I may close these without a detailed review. We prefer to prioritise the actual issues that real users are finding, rather than spending lots of time reviewing "fixes" to very obscure edge cases and rarely used parts of the library.

## Building and testing

You need the .NET 10 SDK. The full solution is built and tested on Windows:

```
dotnet build NAudio.slnx
dotnet test --solution NAudio.slnx --filter "TestCategory!=IntegrationTest"
```

On Linux or macOS, run the cross-platform tests:

```
dotnet test --project tests/NAudio.Core.Tests/NAudio.Core.Tests.csproj --filter "TestCategory!=IntegrationTest"
```

The filter skips tests that need real audio hardware. Mark any you add with `[Category("IntegrationTest")]`.
If at all possible, please actually test your changes with real hardware and real audio files.

## Pull request checklist

- [ ] Targets `main` (NAudio 3). NAudio 2 maintenance happens on `release/2.x`; ask first.
- [ ] Contains one focused change, with no unrelated reformatting
- [ ] Explains the problem, and how you ran into it
- [ ] Includes NUnit tests; for a bug fix, at least one that fails without the fix
- [ ] Says what you tested on, including OS and audio hardware where relevant
- [ ] Says whether you used AI tools, and roughly how
- [ ] Follows the existing code style (some style rules fail the build)
- [ ] Doesn't break the public API (CI checks this against the last stable release)
- [ ] Adds a line to `### Unreleased` in `RELEASE_NOTES.md` if users would notice the change
- [ ] For a new feature, considers a short tutorial in `Docs/`, listed in `Docs/toc.yml`

## After you open it

- CI may need my approval before it runs on your PR.
- I may ask for changes, or push small fixes to your branch.
- Reviews can take a while - please be patient.

## License

Your contribution must be your own work, not copied or ported from code whose license is incompatible with MIT. By contributing, you agree that your work is released under the [MIT license](LICENSE).
