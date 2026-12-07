# SimTaskWidget

![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%20Server%202016%2B-lightgrey)
[![build](https://github.com/Asura0323/sim-task-widget/actions/workflows/build.yml/badge.svg)](https://github.com/Asura0323/sim-task-widget/actions/workflows/build.yml)

A read-only desktop floating window that shows local **CST Studio Suite**, **Ansys HFSS**, **Altair FEKO** and **COMSOL Multiphysics** simulation tasks on Windows. It watches the process tree, groups MPI launches into single tasks, and merges optional JSON task reports for queue state and progress.

Designed for offline simulation servers where solvers are started by hand from the GUI, there is no cluster scheduler, and nobody wants to install Python, Java or a web service on the machine.

![Demo](docs/demo.gif)

> 9-second demo recorded with `SimTaskWidget.exe --demo` (fake task data). It shows the compact counters, expansion, one row per idle GUI with uptime, and dragging.

Static screenshots: [expanded](docs/screenshot-expanded.png) · [compact](docs/screenshot-compact.png)

## Why

HPC schedulers (Slurm, PBS, LSF) know about jobs they launched, not about a solver someone started from a desktop shortcut. Vendor queue managers (Ansys RSM, CST Job Control Center) manage submissions but do not inventory already-running local sessions. Generic process monitors show hundreds of processes with no solver semantics.

This tool fills that gap with three pieces:

1. **Process adapters** for CST / HFSS / FEKO that know their GUI, launcher, engine and worker process names.
2. **Grouping** by the nearest MPI launcher + creation time, so one MPI job is one row while same-project concurrent runs stay separate.
3. **Report merge** so queue/progress/results from an existing JSON report can attach to the discovered solver session via an explicit run id.

## Features

- Compact mode: `求解 N · 计算 C · 排队 M · 空闲 K` (confirmed solve / CPU-inferred / queued / idle GUI counters); click to expand.
- Expanded list: software, version, project or group PID, status, runtime, last sample, progress.
- One row per idle GUI with project name, GUI PID, how long the GUI has been open, and **how long it has been idle since the last solve**. The project name comes from the GUI command line, or from the window title when the command line has no model (common for COMSOL Desktop). Idle for 2 days turns orange, 7 days turns red (`idleWarnHours` / `idleHotHours` in the config); a long solve that just finished is not flagged immediately. The last-activity time is persisted across widget restarts.
- Draggable, topmost toggle, tray restore, scrolling, 100–200% DPI, RDP session re-assert.
- Read-only: Toolhelp process snapshot with a WMI command-line fallback; no solver interaction.
- Optional task reports: queue, progress, results, stale detection.
- Single `.exe`; .NET Framework 4.x only; no network, no admin, no driver, no Python.
- Process/version rules live in `rules/identify.json`; adding a version does not require recompiling.

## Requirements

| Item | Requirement |
|---|---|
| OS | Windows 10 / 11; Windows Server 2012 R2 or later (field-tested on Windows 10 1803/1909/22H2, Server 2016 and Server 2019) |
| Runtime | .NET Framework 4.x (bundled with Windows 10/11 and Server 2016+; 4.5.2+ on Server 2012 R2) |
| Privileges | Normal user, `asInvoker`. No admin, no driver, no service |
| Dependencies | None |

## Quick start

1. Copy the `SimTaskWidget` folder to the target machine, for example `D:\tools\SimTaskWidget`.
2. Double-click `SimTaskWidget.exe` (or `start-widget.cmd`).
3. The compact bar shows running/queued counts. Click it to expand.
4. Drag the header to move; the pin toggles topmost; `⌄` collapses; the tray icon restores the window.

On first run it creates:

```
reports\                              optional JSON task reports (beside the exe)
%APPDATA%\SimTaskWidget\config.xml    position, expanded state, topmost
```

If the executable directory is not writable, the reports directory falls back to `%LOCALAPPDATA%\SimTaskWidget\reports`. Set `SIMTASKWIDGET_REPORTS` to use a different directory.

Idle-GUI warning thresholds live in `config.xml`: `idleWarnHours` (default 48 = 2 days) and `idleHotHours` (default 168 = 7 days). Set either to 0 to disable that level. The one-time migration of the old 8/24 defaults is recorded as `idleConfigVersion=2`; after that an explicit 8/24 is respected.

## How tasks are discovered

The scanner samples the process tree every 3.5 seconds while a task is running. When nothing is solving it backs off to 5 seconds; above 95% CPU it backs off to 7 seconds (`idleIntervalMs`, `highLoadIntervalMs`, `highLoadCpuPercent` in `rules/identify.json`).

Process names/parents/times come from a Toolhelp snapshot (tens of milliseconds on a machine with hundreds of processes). WMI is only queried for command lines of candidate solver/GUI PIDs and the results are cached, so a steady state performs no WMI work at all.

| Software | GUI processes | Solver processes | MPI / launcher | Project clue |
|---|---|---|---|---|
| HFSS | `ansysedt.exe` | `hf3d.exe` | `mpiexec.exe` / `mpirun.exe`, engine `hfsscomengine.exe` | absolute `.aedt` path on the command line |
| CST | `CST DESIGN ENVIRONMENT_AMD64.exe` | `Solver_HF_TD_AMD64.exe`, `Solver_HF_Tet_FD_AMD64.exe`, `Solver_HF_Hex_FD_AMD64.exe`, `Solver_HF_TLM_AMD64.exe`, `esolver_AMD64.exe`, and the `Solver_*_AMD64.exe` family | `mpiexec.exe` / `mpiexec.hydra.exe` | absolute `.cst` path |
| FEKO | `cadfeko.exe`, `editfeko.exe` | `feko.exe`, `feko_*.exe` (e.g. `feko_mkl.csv.impi.exe`), `prefeko.exe`, `optfeko.exe`, `adaptfeko.exe` | `runfeko.exe` / `mpiexec.exe` / `mpiexec.hydra.exe` | absolute `.cfx` path, or the model name before `--run-from-gui` |
| COMSOL | `comsol.exe`, `comsolmphserver.exe` | `comsolbatch.exe`, `comsolclusterbatch.exe`, or `comsol.exe` with `batch` / `-inputfile` / `-batchlog` / `-outputfile` | `mpiexec.exe` / `mpirun.exe` / `mpiexec.hydra.exe` | absolute `.mph` path |

COMSOL Desktop can run an interactive solve inside the same `comsol.exe` process, where no child worker exists. For that case the tool also watches `%USERPROFILE%\.comsol\v*\sessions\solverlog_*.log`: a recently written log means a solve is running, `Current Progress: N %` gives progress, and the model path in the log gives the project. If COMSOL is not configured to write solver logs, a conservative fallback marks a sustained CPU load (`comsolCpuPercent`, default 10% of the machine, for `comsolCpuSamples` samples; it stays up for `comsolCpuColdSamples` low samples) as “计算中”. On machines with few cores, raise `comsolCpuPercent` to avoid single-core GUI work being mistaken for a solve. Override the log root with `SIMTASKWIDGET_COMSOL_LOGS`.

Grouping rules:

- One MPI job = one row (nearest `mpiexec`/`mpirun` + its creation time). A serial solve = the worker itself.
- Same project name in two concurrent launches stays two rows (leader PID + creation time).
- When one group exits, the other keeps updating.
- One MPI job → one row; a single GUI can legitimately own multiple groups (for example three parallel HFSS runs in one Desktop), and those stay as separate rows.
- GUI only, no solver: one row **per GUI process** with project, GUI PID, uptime and "无求解" (no solve). The GUI that owns an active solve is represented by the task row and not repeated. Idle time is measured from the last solve activity: orange ≥ 2 days, red ≥ 7 days by default. An old GUI with no project and no window is intentionally kept visible as a reminder that the software did not exit cleanly.
- If process sampling fails, the last rows stay visible and the header shows a sampling error.

> Command lines and executable paths of processes owned by another user may be unavailable. Those rows still appear with the group PID and an unknown version.

## Task reports (optional)

Drop JSON files into `reports\` (or use the tray menu). The format matches the report convention this tool was extracted from:

```json
{
  "id": "run-20261205-01",
  "title": "Coupler sweep",
  "device": "local",
  "status": "running",
  "updated": "2026-12-05T07:00:00+08:00",
  "content": "adaptive pass 2",
  "completed": 2,
  "total": 5,
  "unit": "freq",
  "tool": "HFSS",
  "step": "adaptive",
  "project": "Coupler.aedt",
  "run": { "pid": 23364, "born": 1796400000000 }
}
```

| Field | Required | Meaning |
|---|---|---|
| `id`, `title`, `device`, `content` | yes | identity and display text |
| `status` | yes | `queued` / `running` / `postprocessing` / `blocked` / `failed` / `done` / `cancelled` |
| `updated` | yes | ISO-8601 with timezone (`+08:00` or `Z`) |
| `completed` / `total` | no | progress counters, both together, `0 ≤ completed ≤ total` |
| `tool`, `unit`, `step`, `project` | no | display metadata |
| `run.pid` | no | link to a discovered run: any PID in the group (launcher / engine / GUI / worker) |
| `run.born` | no | that PID's creation time in UTC milliseconds, to reject PID reuse |

A matched report and process group render as one row: process data supplies runtime/sampling, report data supplies queue/progress/result. Unmatched reports render on their own. `done`/`failed`/`cancelled` reports are kept for 30 minutes (`finishedKeepMinutes`).

## Recognition rules

`rules/identify.json` has one entry per tool:

- `guis`, `workers`, `launchers`, `engines` — lowercase process names.
- `workerPatterns` — regexes for families such as `Solver_*_AMD64.exe` and `feko_*.exe`.
- `workerCommandRegex` — treats a GUI executable as a solver when its command line matches (used by COMSOL `comsol.exe -inputfile …`).
- `projectExtensions` — extract an absolute project path from the command line.
- `projectAltRegex` — optional second pattern with a named group `p` (used by FEKO for `--run-from-gui`).
- `versions` — map install path or file version to a display version; `source` is `path` or `file`, `format` may use `{1}`, `{2}`.

Adding a new solver build is a JSON edit and a restart. A malformed rules file falls back to built-in defaults.

### Other Ansys products (Fluent, Maxwell, Mechanical APDL, …)

The grouping engine is product-agnostic, but each product has its own executables and version layout, so it is **not** recognised automatically. Adding one means a new tool entry in `rules/identify.json`: GUI/worker/launcher/engine names, project extension, and version rules. `ansysedt.exe`-based AEDT products (Maxwell, Q3D, Icepak) can share an AEDT-style entry once their worker process names are observed; Fluent and Mechanical APDL use different binaries. A diagnostic from a running solve is enough to add the rule.

See [VERSION-COVERAGE.md](VERSION-COVERAGE.md) for what has actually been observed in the field versus what is based on vendor install manifests.

## Diagnostics

- Tray menu **Generate diagnostic…** — samples for 8 seconds and writes `diagnostics\inspect-*.txt`. It also embeds the running widget's current rows and idle GUIs, so duplicate rows (`[提示] GUI PID ...`) and empty project names (`project=（空）`) are captured as the UI actually shows them.
- `SimTaskWidget.exe --inspect 30` (or `collect-diagnose.cmd`) — standalone: process tree, rules, groups, and computed rows; it cannot see the running widget's in-memory state.
- `SimTaskWidget.exe --check` — print the current recognition result once, no window.
- `SimTaskWidget.exe --demo` — show the UI with fake data.

The diagnostic contains OS/runtime/DPI/RDP state, installed CST/FEKO/Ansys/Altair/COMSOL registry entries, the active rules, a process snapshot with command lines and file versions, per-process CPU deltas, discovered groups (with GUI PID and group key), row/idle snapshots, host name/user/IP, and the report directory listing. It contains no project file contents, solver results or credentials. Review it before sharing publicly.

## Build

No NuGet, no network, no Visual Studio required — the in-box .NET Framework compiler is enough:

```
build.cmd
```

Output: `dist\SimTaskWidget` (`SimTaskWidget.exe`, `rules\identify.json`, docs, launchers). The same build produces `SimTaskWidgetTests.exe`; run it for a PASS/FAIL regression report.

Source layout:

```
src/
  Program.cs        entry point, --check/--inspect/--selftest/--demo
  App.cs            tray menu, UI timer, collector lifecycle
  Scanner.cs        read-only process snapshot (Toolhelp, WMI command-line fallback)
  Rules.cs          identify.json + built-in defaults
  Grouping.cs       process tree -> solver groups and idle GUIs
  QueueSource.cs    task report parsing/validation
  Collector.cs      sampling thread + merge + immutable snapshot
  Diagnose.cs       environment/process inventory
  SelfTest.cs       deterministic regression tests
  UI/               widget window and task list
rules/identify.json
tests/              test entry point and process-tree fixture builder
```

## Field status and limitations

- **HFSS**: GUI/version and multiple simultaneous GUIs verified on Windows 10 and Server 2016/2019. MPI grouping is covered by regression tests and was validated on live two-machine HFSS runs during development.
- **FEKO**: 2021.1 solve verified in the field — `cadfeko → runfeko → mpiexec → pmi_proxy → many feko_mkl.csv.impi.exe` workers, one row. Other versions are based on install manifests and are marked pending.
- **CST**: 2024 GUI/solver verified in the field (`Design Environment → modeler → Solver_HF_TD`); other versions are based on install manifests and are marked pending.
- Cross-user processes may hide command lines and paths; the tool degrades to group PID / unknown version instead of dropping the task.
- The widget window is opaque: some remote/virtual desktops drop topmost flags at runtime, so the window is topmost at creation and re-asserts every 0.5 s instead of using per-pixel transparency.
- **COMSOL**: 6.0 GUI/version and in-process solve (CPU fallback, “计算中”) verified on a Windows 10 RDP session; no solver log was produced on that machine, so the log path remains a bonus for configurations that enable it. The 10% CPU threshold was checked on 31 and judged suitable. Batch/MPI rules are based on documentation.
- CST/HFSS/FEKO solver logs are not parsed; queue/progress/results come from task reports (COMSOL uses its solver log only as a running/progress signal).
- Expanded height is capped to the current screen's working area; extra rows scroll instead of growing past the screen.
- UI labels are currently Chinese; the code uses UTF-8 strings and a `label` field per tool for localisation.

## Security

Read-only process metadata and optional JSON files. No network requests, no solver interaction, no drivers, no elevation. The diagnostic file contains installed software and process metadata (including host name, user name and IP addresses); review it before sharing.

Report security issues via GitHub Security Advisories; see [SECURITY.md](SECURITY.md).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). The most useful contribution is a field diagnostic from a solver version that is not covered, plus the process names observed.

## Related work

- [MoleQueue](https://github.com/OpenChemistry/molequeue) — tray-resident queue manager for local and remote schedulers; manages submitted jobs, not running GUI sessions.
- [hfss-monitor](https://github.com/123justinchen/hfss-monitor) — single-file Python watcher that attaches to AEDT and emails when a solve ends; HFSS only, no desktop UI.
- [TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor) — desktop/taskbar widget for system metrics; the UI shell, not solver semantics.
- Ansys RSM and CST Job Control Center — vendor queue/job managers; not open source and not a local observer.

SimTaskWidget focuses on the missing combination: several solver vendors, local process-tree semantics, optional report merge, and a single offline executable.

## Acknowledgements

- UI layout and interaction ideas inspired by [TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor) (MIT-style license).
- HFSS process-tree grouping was developed and validated together with the author's earlier local simulation dashboard work.
- CST and FEKO process names were cross-checked against vendor install manifests and public documentation.

CST Studio Suite, Ansys HFSS and Altair FEKO are trademarks of Dassault Systèmes, Ansys, Inc. and Altair Engineering, respectively. This project is not affiliated with or endorsed by any of them.

## License

[MIT](LICENSE)
