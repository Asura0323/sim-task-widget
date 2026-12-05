# Contributing

Thanks for taking a look. This project is deliberately small: a single C# WinForms executable, no external packages, no network. The most valuable contributions are **field evidence** for solver process names/versions and **small, testable rules**.

## Build and test

Requirements: Windows with .NET Framework 4.x (the in-box `csc.exe` is enough).

```bat
build.cmd
dist\SimTaskWidget\SimTaskWidgetTests.exe
```

The build produces `dist\SimTaskWidget\SimTaskWidget.exe` and `SimTaskWidgetTests.exe`. The test executable prints `PASS`/`FAIL` lines and returns a non-zero exit code on failure.

## Adding or fixing a solver adapter

1. Start with `rules/identify.json`. Add exact process names to `guis`, `workers`, `launchers` or `engines`.
2. For process families, add a `workerPatterns` regex instead of listing every binary.
3. For versions, add a `versions` entry:
   - `source: "path"` matches the executable path (install layout);
   - `source: "file"` matches `FileVersion`/`ProductVersion`;
   - `map` maps a captured token to a display version;
   - `format` builds a version from capture groups (`{1}`, `{2}`).
4. If the project name is not a file path in the command line, add `projectAltRegex` with a named group `p`.
5. Add a regression case in `src/SelfTest.cs` using synthetic process nodes. Use a realistic path/command line so version and project extraction are exercised.
6. Run the tests and include the new PASS line in the PR description.

If a new software family needs grouping logic that the generic engine cannot express, open an issue first with the observed process tree.

## Field evidence

For a new/unknown version, include:

- the relevant lines from the **diagnostic** (`SimTaskWidget.exe --inspect 30`), showing process name, parent, path, command line and file version;
- the operating system and whether the solver was in GUI or batch mode;
- whether the process ran under the same user as the widget.

Please redact project names, customer names, hostnames and user names before posting. Process names, version strings and install paths under `C:\Program Files` are usually enough.

## Code guidelines

- C# 5 syntax, .NET Framework 4.x APIs. Do not add NuGet packages or third-party DLLs.
- No network calls, no writes to solver project directories, no elevation, no drivers.
- Read-only process access; failures must degrade (missing command line → show group PID, not drop the task).
- Keep `src/` free of machine-specific paths, names and credentials.
- All user-visible strings are currently Chinese; keep the UI consistent, or open an issue before starting a localisation change.

## Pull request checklist

- [ ] `build.cmd` succeeds.
- [ ] `SimTaskWidgetTests.exe` passes.
- [ ] New rules include a regression case.
- [ ] No real hostnames, user names, project paths, IP addresses or credentials.
- [ ] `README.md` / `VERSION-COVERAGE.md` updated if coverage changed.

## License

By contributing you agree that your contribution is licensed under the MIT License (see `LICENSE`).
