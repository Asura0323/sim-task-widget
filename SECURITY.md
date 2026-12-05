# Security

## Design

SimTaskWidget is a local, read-only observer:

- It enumerates process metadata through a Toolhelp snapshot, and uses WMI (`Win32_Process`) only to fill command lines/paths for candidate solver/GUI processes.
- It reads optional JSON files from the `reports` directory.
- For COMSOL it may read `%USERPROFILE%\.comsol\v*\sessions\solverlog_*.log` (mtime and progress line) when a GUI solve stays in-process.
- It writes only its own configuration (`%APPDATA%\SimTaskWidget\config.xml`), diagnostic files (`diagnostics\`), and the `reports\` directory. If the user enables “开机自启动”, it writes one HKCU Run value.
- It makes no network requests, installs no driver/service, and runs `asInvoker`.

The diagnostic file contains installed software registry entries and a process snapshot (names, PIDs, paths, command lines, file versions), plus host name, user name and IP addresses. It does not contain project file contents, solver results or credentials. Review it before sharing publicly.

## Reporting a vulnerability

Please use GitHub's private vulnerability reporting (Security → Advisories → Report a vulnerability) instead of a public issue. Include the affected version/commit, a minimal reproduction and the impact.

There is no bug bounty.

## Supported versions

Only the latest release/tag receives security fixes.

## Scope notes

- The widget intentionally reads command lines of other processes when Windows allows it. That data stays local and is only stored when the user explicitly generates a diagnostic.
- The widget never launches, stops or modifies solvers.
- The widget does not bypass Windows permissions: cross-user processes may simply appear without a command line.
