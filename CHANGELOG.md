# Changelog

## 0.2.0 — 2026-12-13

- Add COMSOL adapter: `comsolbatch.exe` / `comsolclusterbatch.exe` workers, `comsol.exe` GUI, and command-line classification for GUI-side solves.
- Detect COMSOL GUI solves that stay inside `comsol.exe` via `%USERPROFILE%\.comsol\v*\sessions\solverlog_*.log` (mtime + `Current Progress`), with a conservative sustained-CPU fallback when logs are disabled. Field check on 31: CPU fallback showed the solve as “计算中”; no solver log was produced.
- Fix CST GUI attribution: `modeler_AMD64.exe` is a helper, not a top-level GUI; solver groups now point at the Design Environment.
- Fall back to the GUI project name when an HFSS worker command line only contains a temporary `.pjt` path.
- Update field coverage with CST 2024, HFSS 2022 R1 solver, and FEKO 2021.1 multi-worker evidence.
- Header now includes idle GUI count (`求解 · 计算 · 排队 · 空闲`); idle GUIs are measured from the last solve activity and turn orange after 2 days and red after 7 days (configurable).
- Adaptive sampling: 3.5 s while tasks run, 5 s when idle, 7 s above 95% CPU (configurable).
- Cap the expanded window to the screen working area; long task lists scroll.
- Code-review fixes: dedupe candidate PIDs and keep small-worker command lines; stop treating `comsol.exe -np N` as a solve; debounce the CPU row and count it as “计算” instead of “求解”; expire zombie reports; validate COMSOL log PIDs; keep `workerPatterns`-only tools; clean the dist doc set; add COMSOL to diagnostics; support negative window coordinates; run the tray diagnostic off the UI thread.
- Persist idle-GUI last activity across restarts; make the 8/24 → 48/168 migration one-time (`idleConfigVersion`); fall back to the GUI window title for the idle project name (COMSOL Desktop command lines often omit the model); polish diagnostic empty-row/unknown-time output and filenames; add per-process CPU deltas to the diagnostic. Multi-group parallel runs in one GUI stay as separate rows; empty/no-window idle GUI rows are intentionally kept as a “software did not exit cleanly” reminder.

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
