# Changelog

## Unreleased

- Add COMSOL adapter: `comsolbatch.exe` / `comsolclusterbatch.exe` workers, `comsol.exe` GUI, and command-line classification for GUI-side solves.
- Fix CST GUI attribution: `modeler_AMD64.exe` is a helper, not a top-level GUI; solver groups now point at the Design Environment.
- Fall back to the GUI project name when an HFSS worker command line only contains a temporary `.pjt` path.
- Update field coverage with CST 2024, HFSS 2022 R1 solver, and FEKO 2021.1 multi-worker evidence.

## 0.1.0 — 2026-12-05

Initial public release.

- Read-only process recognition for CST Studio Suite, Ansys HFSS and Altair FEKO on Windows.
- MPI grouping by nearest launcher + creation time; same-project concurrent runs stay separate.
- One row per idle GUI with project name, GUI PID and uptime.
- Optional task report merge (`reports/*.json`) using an explicit `run.pid` / `run.born` identifier.
- Compact/expanded floating window: drag, topmost toggle, tray restore, scrolling, DPI scaling.
- `--check`, `--inspect`, `--demo` modes and a diagnostic export.
- JSON recognition rules for adding process names and version mappings without recompiling.
- Deterministic regression tests for grouping, versions, reports and state handling.
