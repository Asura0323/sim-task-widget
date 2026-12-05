# Version coverage

Status legend:

- **Verified** — the software was actually observed on a machine and correctly recognised.
- **Install confirmed** — the version/install was found in the registry or on disk, but no GUI/solver process was observed running.
- **Pending** — rule exists but no field evidence yet.
- **Documented only** — process names come from vendor install manifests or public documentation.

This page is intentionally conservative: it records what has been observed, not what the rules could theoretically match.

## Tested environment

- Windows 10 Pro / Pro for Workstations 1803 (17134), 1909 (18363), 22H2 (19045)
- Windows Server 2016 Datacenter (14393), Windows Server 2019 Datacenter (17763)
- .NET Framework 4.0.30319.42000 (4.x)
- Resolution 1920×1080, 100% DPI; plus local 125% DPI interaction tests
- Five field machines, all running `SimTaskWidget.exe` and producing diagnostics

## HFSS (Ansys Electronics Desktop)

| Version | Status | Evidence |
|---|---|---|
| 2026 R1 (`v261`, file version 2026.1.0.1) | **Verified** (GUI/version) | `ansysedt.exe` with no project → “HFSS 2026 R1 · no solve” |
| 2022 R1 (`v221`) | **Verified** (GUI/version, multiple simultaneous GUIs) | 10+ `ansysedt.exe` instances across three machines; each GUI row carried its own project path and uptime |
| 2024 R1 (`v241`, 24.1.0.1) | Install confirmed | Local install; version mapping verified from path/file version |
| 2022 R2 (`v222`) | Install confirmed | Registry |
| 2021 R1 (`AnsysEM21.1`) | Install confirmed | Registry |
| 2023 R1 (`v231`) | Install confirmed | Registry |
| 20.1 / 20.2 / 19.0 / 19.2 / 15.0 | Install confirmed | Registry; version mapping added for `AnsysEMxx.y` / `HFSSxx.y` |

MPI grouping (`mpiexec` → `hydra_pmi_proxy` → `hf3d`): covered by regression tests and validated on live two-machine HFSS runs during development. A live `hf3d` moment was not captured in the latest field diagnostics.

## CST Studio Suite

| Versions | Status | Evidence |
|---|---|---|
| 2018 / 2019 / 2020 / 2021 / 2022 / 2024 / 2025 | Install confirmed; process names **documented only** | Registry and install directories on the field machines. Only license/DC services were running (`CSTDCMainController_AMD64.exe`, `CSTDCSolverServer_AMD64.exe`, `cstd.exe`, `lmgrd.exe`). No `CST DESIGN ENVIRONMENT_AMD64.exe` or `Solver_*_AMD64.exe` was observed. |

Notes:

- `CSTDCMainController_AMD64.exe` / `CSTDCSolverServer_AMD64.exe` are distributed-computing services and are deliberately **not** treated as solver workers.
- `Solver_*_AMD64.exe` is matched as a family; the exact set for a given release still needs one live diagnostic.

## Altair FEKO

| Version | Status | Evidence |
|---|---|---|
| 2021.1 | **Verified** (GUI + solver tree) | `cadfeko.exe → runfeko.exe → mpiexec.exe → pmi_proxy.exe → 8× feko_mkl.csv.impi.exe`; model name `array2` taken from `--run-from-gui` |
| 2025 | **Verified** (GUI/version) | `cadfeko.exe` / `postfeko.exe` under `D:\FEKO2025\feko\bin` |
| 2022.1 / 2020 / 2019.1 / 2018.2 | Install confirmed | Registry and MPI/license services only; no GUI/solve captured |

Notes:

- The solver binary is not always `feko.exe`. FEKO 2021.1 used `feko_mkl.csv.impi.exe`; the rule `^feko_(?!launcher|update).*\.exe$` covers this family while excluding `feko_launcher.exe` and `feko_update.exe`.
- `postfeko.exe` is a result viewer and is not shown as a task GUI, to avoid one row per plot window.

## Verified behaviours

| Behaviour | How verified |
|---|---|
| One MPI job → one row | Regression + live FEKO 2021.1 (8 workers grouped) |
| Two concurrent runs with the same project name → two rows | Regression + synthetic real-WMI process tree |
| Ending one group leaves the other updating | Real-WMI process tree |
| GUI-only → “no solve” | Local HFSS 2026 R1; field HFSS 2022 R1 and FEKO 2025 |
| Multiple GUIs → one row each, with uptime | Local 2026 R1 + 2024 R1 simultaneously; field HFSS 2022 R1 multi-instance |
| Sampling failure → sampling error, last rows retained | Regression |
| Task report parsing, stale, retention, de-duplication | Regression |
| Report `run.pid` merge | Regression + real WMI + report |
| Drag / topmost / tray / scroll / DPI | Local 125% DPI interaction test |
| Offline / RDP reconnect | Not yet verified on the target servers |

## Still pending

1. **CST live GUI/solver** — need one diagnostic while CST is open or solving. Confirm `CST DESIGN ENVIRONMENT_AMD64.exe`, the actual `Solver_*_AMD64.exe`, the MPI launcher (`mpiexec.exe` vs `mpiexec.hydra.exe`) and whether the command line carries the `.cst` path.
2. **HFSS solver moment** — need one diagnostic while `hf3d.exe` is running, to promote HFSS 2022 R1 from GUI-verified to solver-verified.
3. **Offline run and RDP reconnect** on the target servers.
4. **Same-project concurrency in the field** — covered synthetically; no deliberate stress test was run on production servers.

## Extending coverage

- Add exact process names to `workers` / `guis` / `launchers` / `engines`.
- Add a `workerPatterns` regex for process families.
- Add a `versions` rule for a new install path or file-version scheme.
- Rebuild or restart the widget; no code change is required.
