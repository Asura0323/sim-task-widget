# Collecting a diagnostic

The diagnostic is the fastest way to add a new solver version or fix a missed process. It is read-only and local.

## Run it

1. Copy the `SimTaskWidget` folder to the machine.
2. Run `SimTaskWidget.exe --inspect 30`, or double-click `collect-diagnose.cmd` (30-second window).
   - Run it **while the software is solving**, so transient solver workers appear.
3. The file is written to `diagnostics\inspect-<timestamp>.txt` and the folder opens when the helper finishes.
4. Attach the newest file to an issue or PR. Redact project/customer names if needed.

## What it contains

- Windows edition/build, .NET version, DPI, RDP state, host/user, network interfaces.
- Installed CST / FEKO / Ansys / Altair registry entries (display name, version, install location).
- The active recognition rules.
- A process snapshot: name, PID, parent PID, start time, executable path, command line and file version for simulation-related processes; a plain PID/parent/name list for all processes.
- Processes that appeared during the sampling window.
- Discovered solver groups and idle GUIs.
- The task report directory listing.

It does **not** contain project files, solver results or credentials.

## Useful scenarios

| Scenario | What it validates |
|---|---|
| No solver running | installed versions, idle GUI rows, baseline process list |
| CST open / solving | `CST DESIGN ENVIRONMENT_AMD64.exe`, the real `Solver_*_AMD64.exe`, MPI launcher |
| HFSS solving | `hf3d.exe` under `mpiexec` / `hfsscomengine`, project argument |
| FEKO solving | `runfeko` → `mpiexec` → `feko_*.exe` chain, model name |
| Several GUI windows open | one row per GUI, project and uptime |
| RDP reconnect | widget stays visible, position and topmost preserved |

## Command-line check

`SimTaskWidget.exe --check` prints a one-shot recognition result without opening the window. Use it to verify a rules change before/after a diagnostic.
