# Contributing to ComicDeck

Thank you for your interest in improving **ComicDeck**! Contributions of all sizes are welcome, including bug reports, feature ideas, documentation improvements, tests, and code.

ComicDeck is an actively developed Windows comic reader built with **WinUI 3**, **C#**, and **.NET 10**. Please keep changes focused and remember that features and internal APIs may evolve.

## Before you start

- Read the [README](README.md) to learn what ComicDeck does and how to run it.
- Search [existing issues](https://github.com/AvogatoWizardWhisker/ComicDeck/issues) and [pull requests](https://github.com/AvogatoWizardWhisker/ComicDeck/pulls) before opening a duplicate.
- For a substantial feature, architecture change, or breaking behavior change, start an issue to discuss the approach before investing a lot of work.
- Be courteous, constructive, and patient when discussing ideas or reviewing code.

## Reporting bugs

[Open a bug report](https://github.com/AvogatoWizardWhisker/ComicDeck/issues/new) with:

1. A short, descriptive title.
2. Your Windows version and ComicDeck version or commit.
3. Steps to reproduce the problem.
4. What you expected to happen and what happened instead.
5. Relevant screenshots, logs, or a *small, non-copyrighted* sample archive if useful.

Please remove personal paths, credentials, and other sensitive information from logs or screenshots before sharing them. If the problem concerns archive handling, mention the format (`.cbz`, `.cbr`, `.cb7`, or `.cbt`) and whether the issue is reproducible with another file.

## Suggesting enhancements

[Open an issue](https://github.com/AvogatoWizardWhisker/ComicDeck/issues/new) describing the problem you want to solve, your proposed behavior, and any alternatives you considered. Screenshots or mockups can help for reader and library UI suggestions.

## Development setup

### Prerequisites

- Windows 10 (version 1809 / build 17763 or later) or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Visual Studio 2026](https://visualstudio.microsoft.com/downloads/) with the **WinUI application development** workload (which includes Windows App SDK tooling for working on the WinUI app).
- [Git](https://git-scm.com/)

### Clone and build

```pwsh
git clone https://github.com/YOUR_USERNAME/ComicDeck.git
cd ComicDeck
git remote add upstream https://github.com/AvogatoWizardWhisker/ComicDeck.git
dotnet build ComicDeck.slnx
```

Replace `YOUR_USERNAME` with your GitHub username after forking the repository.

To run the app, open `ComicDeck.slnx` in Visual Studio, choose the **ComicDeck (Package)** launch profile, and press **F5**.

### Run tests

```bash
dotnet test ComicDeck.Core.Tests/ComicDeck.Core.Tests.csproj
```

Please run the relevant tests before opening a pull request. If a change cannot be tested locally, explain why in the PR description.

## Project layout

- `ComicDeck/`: WinUI 3 desktop application, XAML pages, view models, and Windows-specific services.
- `ComicDeck.Core/`: UI-independent logic for comic archives, metadata, library indexing, SQLite repositories, and reading logic.
- `ComicDeck.Core.Tests/`: automated tests for core functionality.
- `.github/workflows/`: repository automation.

As a general rule, keep reusable parsing, data, and domain logic in `ComicDeck.Core` instead of coupling it to WinUI. Keep XAML views focused on presentation and put UI state and interactions in the appropriate view models or services.

## Coding guidelines

- Follow the conventions in neighboring files and keep changes small and readable.
- Use clear names and add comments where the intent is not obvious.
- Preserve nullable-reference-type safety and handle expected errors gracefully.
- Do not block the UI thread with archive extraction, file scanning, decoding, or database work.
- Dispose of streams and archives correctly, and respect cancellation where applicable.
- Consider right-to-left reading, both page-layout modes, and large libraries when changing reader or navigation behavior.
- Avoid unrelated formatting changes or new dependencies unless they are needed and explained.
- Add or update tests when changing archive detection, metadata parsing, sorting, reading logic, or persistence.
- Do not commit generated build outputs, local databases, caches, signing certificates, secrets, or third-party copyrighted comic content.

## Submitting a pull request

1. Fork the repository and create a descriptive branch from the current `master` branch.
2. Implement one focused change, with tests and documentation where appropriate.
3. Build the solution and run the relevant tests.
4. Commit with a clear message that explains the change.
5. Push your branch and open a PR against `AvogatoWizardWhisker/ComicDeck:master`.

```bash
git switch -c fix/short-description
# Make your changes, then:
git add .
git commit -m "Fix: describe the issue addressed"
git push -u origin fix/short-description
```

In your PR description, include:

- **Summary:** What changed, and why?
- **Related issue:** Link with `Closes #123` when applicable.
- **Validation:** Tests run and any manual checks performed.
- **Screenshots:** Before/after images for visible UI updates, if useful.
- **Caveats:** Known limitations, compatibility concerns, or follow-up work.

Keep PRs focused and respond constructively to review feedback. Maintainers may request changes or defer work to keep the project coherent.

## Licensing and third-party materials

By submitting a contribution, you agree that it may be distributed under ComicDeck's [MIT License](LICENSE.txt). Only contribute code and other materials you have permission to share. When adding or updating dependencies, review their licenses and update [third-party notices](THIRD-PARTY-NOTICES.md) when appropriate.

## Thank you

Whether you fix a typo, report a tricky archive bug, write a test, or improve the reading experience, your contribution helps make ComicDeck better. Thank you! 😻
