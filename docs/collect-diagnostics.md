# Collecting a diagnostic

The diagnostic is the fastest way to add a new solver version or fix a missed process. It is read-only and local.

## Run it

1. Copy the `SimTaskWidget` folder to the machine.
2. **When the running widget shows a wrong row**, use its tray menu **Generate diagnostic…**. It samples for 8 seconds and embeds the actual rows/idle GUIs the UI is showing.
3. For a standalone capture (widget not running, or adding a solver version), run `SimTaskWidget.exe --inspect 30`, or double-click `collect-diagnose.cmd`.
   - Run it **while the software is solving**, so transient solver workers appear.
4. The file is written to `diagnostics\inspect-<timestamp>.txt` and the folder opens when the helper finishes.
5. Attach the newest file to an issue or PR. Redact project/customer names if needed.

## What it contains

- Windows edition/build, .NET version, DPI, RDP state, host/user, network interfaces.
- Installed CST / FEKO / Ansys / Altair / COMSOL registry entries (display name, version, install location).
- The active recognition rules.
- A process snapshot: name, PID, parent PID, start time, executable path, command line and file version for simulation-related processes; a plain PID/parent/name list for all processes.
- Processes that appeared during the sampling window.
- A per-process CPU delta for simulation-related processes (helps tell an active solve from a leftover process).
- Discovered solver groups with **GUI PID, group key, leader/worker PIDs and project**.
- The running widget's rows and idle GUIs (tray capture), or computed rows (standalone): key, tool/version, title, project, group, GUI PID, PIDs, source, stale.
- Hints when one GUI PID maps to multiple rows, or when rows have an empty project name.
- The task report directory listing.

It does **not** contain project file contents, solver results or credentials. It does contain host name, user name, IP addresses and command lines; review before sharing publicly.

## Useful scenarios

| Scenario | What it validates |
|---|---|
| No solver running | installed versions, idle GUI rows, baseline process list |
| CST open / solving | `CST DESIGN ENVIRONMENT_AMD64.exe`, the real `Solver_*_AMD64.exe`, MPI launcher |
| HFSS solving | `hf3d.exe` under `mpiexec` / `hfsscomengine`, project argument |
| FEKO solving | `runfeko` → `mpiexec` → `feko_*.exe` chain, model name |
| Several GUI windows open | one row per GUI, project and uptime |
| One GUI counted twice | two `[行]` with the same `gui=PID`; the diagnostic prints a `[提示]` line |
| Empty project row | `project=（空）` plus title/group/PIDs and the process command lines |
| RDP reconnect | widget stays visible, position and topmost preserved |

## Command-line check

`SimTaskWidget.exe --check` prints a one-shot recognition result without opening the window. Use it to verify a rules change before/after a diagnostic.
