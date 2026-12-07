# Version coverage

Status legend:

- **Verified** — the software was observed on a machine and correctly recognised.
- **Install confirmed** — the version/install was found, but no GUI/solver was observed running.
- **Documented only** — process names come from vendor documentation/manifests; no field evidence yet.
- **Pending** — rule exists but no evidence.

The table records what has been observed, not what the rules could theoretically match.

## Tested environment

- Windows 10 Pro / Pro for Workstations 1803 (17134), 1909 (18363), 22H2 (19045)
- Windows Server 2016 Datacenter (14393), Windows Server 2019 Datacenter (17763)
- .NET Framework 4.0.30319.42000 (4.x)
- 1920×1080 at 100% DPI in the field; local 125% DPI interaction tests
- Multiple field rounds: idle machines, HFSS/CST/FEKO solving, multiple GUI windows

## HFSS (Ansys Electronics Desktop)

| Version | Status | Evidence |
|---|---|---|
| 2026 R1 (`v261`, 2026.1.0.1) | **Verified** (GUI/version) | `ansysedt.exe` with no project → “HFSS 2026 R1 · no solve” |
| 2022 R1 (`v221`) | **Verified** (GUI + solver) | 10+ `ansysedt.exe` instances; `hf3d.exe` under `hfsscomengine.exe`; project taken from the GUI when the worker command line only had a temporary `.pjt` path |
| 2024 R1 (`v241`, 24.1.0.1) | Install confirmed | Local install; path/file version mapping verified |
| 2022 R2 (`v222`) | Install confirmed | Registry |
| 2021 R1 (`AnsysEM21.1`) | Install confirmed | Registry |
| 2023 R1 (`v231`) | Install confirmed | Registry |
| 20.1 / 20.2 / 19.0 / 19.2 / 15.0 | Install confirmed | Registry; version mapping for `AnsysEMxx.y` / `HFSSxx.y` |

MPI grouping (`mpiexec` → `hydra_pmi_proxy` → `hf3d`): regression + live two-machine HFSS runs during development.

## CST Studio Suite

| Versions | Status | Evidence |
|---|---|---|
| 2024 | **Verified** (GUI + solver) | `CST DESIGN ENVIRONMENT_AMD64.exe` → `modeler_AMD64.exe` → `Solver_HF_TD_AMD64.exe`; project `ARRAY10.cst`; group rendered as one row |
| 2018 / 2019 / 2020 / 2021 / 2022 / 2025 | Install confirmed | Registry and install directories; no live GUI/solver captured |

Notes:

- `modeler_AMD64.exe` is a helper window under the Design Environment, **not** a top-level GUI. The solver is a child of the modeler, so the GUI attribution walks through it to `CST DESIGN ENVIRONMENT_AMD64.exe`.
- `CSTDCMainController_AMD64.exe` / `CSTDCSolverServer_AMD64.exe` are distributed-computing services and are deliberately not treated as solver workers.
- `Solver_*_AMD64.exe` is matched as a family.

## Altair FEKO

| Version | Status | Evidence |
|---|---|---|
| 2021.1 | **Verified** (GUI + solver tree) | `cadfeko.exe → runfeko.exe → mpiexec.exe → pmi_proxy.exe → numerous feko_mkl.csv.impi.exe` (one row); model name `array2` from `--run-from-gui` |
| 2025 | **Verified** (GUI/version) | `cadfeko.exe` / `postfeko.exe` under `D:\FEKO2025\feko\bin` |
| 2022.1 / 2020 / 2019.1 / 2018.2 | Install confirmed | Registry and MPI/license services only |

Notes:

- The solver binary is not always `feko.exe`. FEKO 2021.1 used `feko_mkl.csv.impi.exe`; the rule `^feko_(?!launcher|update).*\.exe$` covers this family while excluding `feko_launcher.exe` and `feko_update.exe`.
- `postfeko.exe` is a result viewer; it is not shown as a task GUI.
- `-np all` can create dozens of worker processes; they still render as one task with a worker count.

## COMSOL Multiphysics

| Versions | Status | Evidence |
|---|---|---|
| 6.0 | **Verified** (GUI + in-process solve) | 31: `comsol.exe` at `D:\Program Files\comsol6\COMSOL60\Multiphysics\bin\win64\comsol.exe`, file version 6.0.0.318; RDP at 125% DPI. A 30 s capture during a solve saw only `comsol.exe` (no child); no `solverlog_*.log` was produced. The CPU fallback showed “计算中”, took the project name from the COMSOL window title (`V40V2_thermal.mph`), and returned to an idle “已打开” row when the solve finished. |
| 5.x / other 6.x | **Documented only** | Rules based on COMSOL documentation: `comsol.exe` (Desktop), `comsolbatch.exe`, `comsolclusterbatch.exe`, `comsolmphserver.exe`, `mpiexec`-launched distributed batches; project files `.mph`; install folders `COMSOLxx` |

Remaining COMSOL field checks:

- the exact process tree for `comsolbatch.exe -np N` and `mpiexec -n N comsolclusterbatch.exe`;
- whether the command line contains the `.mph` path in each mode;
- CPU threshold calibration on other machines: the 31 run used the earlier 20% default; the current default 10% was then checked on 31 (user confirmed it is suitable). Low-core machines may still need a higher `comsolCpuPercent`.

COMSOL writes solver logs under `%USERPROFILE%\.comsol\v<version>\sessions\solverlog_*.log` on some configurations; the tool treats a recently written log as “solving”, parses `Current Progress: N %`, and takes the `.mph` path from the log. On 31 a normal-project solve produced no solver log, so the sustained-CPU fallback is the active path there (`comsolCpuPercent` default 10%, `comsolCpuSamples`, `comsolCpuColdSamples`, labelled “计算中”). Still pending: tune the threshold on other COMSOL machines, and verify the `comsolbatch -np` / `mpiexec` trees.

## Verified behaviours

| Behaviour | How verified |
|---|---|
| One MPI job → one row | FEKO 2021.1 with dozens of workers; HFSS and CST solver runs |
| Two concurrent runs with the same project name → two rows | Regression + synthetic real-WMI process tree |
| Ending one group leaves the other updating | Real-WMI process tree |
| GUI-only → “no solve” | HFSS 2026 R1 locally; HFSS 2022 R1 and FEKO 2025 in the field |
| Multiple GUIs → one row each, with uptime | Local 2026 R1 + 2024 R1; field HFSS 2022 R1 multi-instance |
| CST solver attributed to the right GUI | Field CST 2024: solver under modeler, attributed to Design Environment |
| HFSS project fallback | Field HFSS 2022 R1: `hf3d` had only a `.pjt` temp path; project came from `ansysedt` |
| COMSOL `-np N` desktop stays idle | Field 31: `comsol.exe -np 4` → idle “已打开 / 无求解”, then “计算中” when Compute starts |
| Idle time survives widget restart | Regression + field 31: after a solve, restart shows a fresh idle time, not the GUI's total age |
| Sampling failure → sampling error, last rows retained | Regression |
| Task report parsing, stale, retention, de-duplication | Regression |
| Report `run.pid` merge | Regression + real WMI + report |
| Drag / topmost / tray / scroll / DPI | Local 125% DPI interaction test |
| Offline / RDP reconnect | Not yet verified on the target servers |

## Still pending

1. **COMSOL batch/MPI** — GUI in-process solve is verified on 31; still need `comsolbatch -np` / `mpiexec -n N comsolclusterbatch` process trees.
2. **Other CST versions** — 2018–2022/2025 solver process names; rule family is likely sufficient, but no live evidence.
3. **Other HFSS versions** — 2020/2021/2023/2024 solver runs.
4. **Offline run and RDP reconnect** on the target servers.
5. **Same-project concurrency in the field** — covered synthetically; no deliberate stress test on production machines.

## Extending coverage

- Add exact process names to `workers` / `guis` / `launchers` / `engines`.
- Add a `workerPatterns` regex for process families.
- Add `workerCommandRegex` when a GUI executable also runs as a solver (COMSOL).
- Add a `versions` rule for a new install path or file-version scheme.
- Rebuild or restart the widget; no code change is required.
