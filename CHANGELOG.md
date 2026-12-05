# Changelog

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
