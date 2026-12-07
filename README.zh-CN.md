# SimTaskWidget（仿真任务悬浮窗）

Windows 仿真服务器上的**离线、只读**桌面悬浮窗：自动发现本机 CST Studio Suite / Ansys HFSS / Altair FEKO / COMSOL Multiphysics 的求解进程，并读取可选的任务回报 JSON（排队、进度、结果）。可拖动、可置顶、可收进托盘，断网可用，普通用户即可运行。

![演示](docs/demo.gif)

> 9 秒演示，使用 `SimTaskWidget.exe --demo` 假数据：紧凑计数、展开、每个空闲 GUI 一行并显示已开时长、拖动。

静态截图：[展开态](docs/screenshot-expanded.png) · [紧凑态](docs/screenshot-compact.png)

## 为什么做这个

Slurm / PBS / LSF 只知道它们自己提交的作业；厂商队列工具（Ansys RSM、CST Job Control Center）管提交，不管已经用 GUI 跑起来的求解；通用进程监视器没有求解器语义。

这个工具做三件事：

1. **进程适配**：认识三款软件的 GUI、启动器、引擎和工作进程。
2. **分组**：按最近的 MPI 启动器 + 启动时间归组，一个 MPI 作业一行，同名并发各自保留。
3. **回报合并**：任务回报通过明确的运行标识（`run.pid`）挂到已发现的求解组上。

## 功能

- 紧凑态“求解 N · 计算 C · 排队 M · 空闲 K”，单击展开。
- 展开后显示：软件、版本、工程名或组 PID、状态、运行时长、最近采样、进度。
- 未求解的 GUI **每个进程一行**，显示工程名、GUI PID、“已开 X 天 Y 小时”和“闲置 X”；工程名优先取命令行，命令行没有模型时回退到窗口标题（COMSOL 桌面常见）。闲置从最后一次求解活动算起，**闲置 2 天变橙、7 天变红**（`idleWarnHours` / `idleHotHours`）。刚跑完的长任务不会立刻标红；最后活动时间跨悬浮窗重启保留。
- 拖动、置顶开关、托盘恢复、滚动、DPI 缩放、RDP 会话事件重申置顶。
- 只读：Toolhelp 进程快照，WMI 仅补候选命令行；不干预求解器。
- 任务回报可选：排队、进度、结果、过期提示、完成保留期。
- 单 exe、.NET Framework 4.x；不联网、不需要管理员、不装驱动、不依赖 Python。
- 进程名/版本规则在 `rules/identify.json`，加版本不用重编译。

## 运行要求

| 项目 | 要求 |
|---|---|
| 系统 | Windows 10 / 11；Windows Server 2012 R2 及以上（已在 Windows 10 1803/1909/22H2、Server 2016/2019 现场运行） |
| 运行时 | .NET Framework 4.x（Win10/11、Server 2016+ 自带） |
| 权限 | 普通用户，`asInvoker`；不需要管理员/驱动/服务 |
| 依赖 | 无 |

## 快速开始

1. 把整个 `SimTaskWidget` 文件夹复制到目标机（例如 `D:\tools\SimTaskWidget`）。
2. 双击 `SimTaskWidget.exe`（或 `start-widget.cmd`）。
3. 紧凑态显示“求解 N · 计算 C · 排队 M · 空闲 K”，单击展开；拖动标题移动，图钉切换置顶，`⌄` 收起，托盘恢复。
4. 多开软件时，每个未求解的 GUI 单独一行，显示工程名和已开时长。

首次运行会创建：

```
reports\                              可选的任务回报目录（在 exe 旁）
%APPDATA%\SimTaskWidget\config.xml    窗口位置/展开状态/置顶
```

exe 目录不可写时，回报目录退到 `%LOCALAPPDATA%\SimTaskWidget\reports`；需要换目录可设环境变量 `SIMTASKWIDGET_REPORTS`。

空闲 GUI 提醒阈值在 `config.xml`：`idleWarnHours`（默认 48，即 2 天）、`idleHotHours`（默认 168，即 7 天），设为 0 可关闭对应级别。旧 8/24 默认只迁移一次，记录为 `idleConfigVersion=2`；之后手动设 8/24 会保留。

## 识别规则

后台做只读进程采样：有任务时 3.5 秒一次，无任务时 5 秒一次，CPU 超过 95% 时 7 秒一次（`idleIntervalMs`、`highLoadIntervalMs`、`highLoadCpuPercent`）。进程名/父子/时间来自 Toolhelp 快照（几百个进程时几十毫秒）；只有候选求解/GUI 进程才用 WMI 查命令行，并做缓存，稳定状态不产生 WMI 查询。规则在 `rules/identify.json`：

| 软件 | GUI | 求解进程 | MPI/启动器 | 工程线索 |
|---|---|---|---|---|
| HFSS | `ansysedt.exe` | `hf3d.exe` | `mpiexec.exe` / `mpirun.exe`，引擎 `hfsscomengine.exe` | 完整 `.aedt` 路径 |
| CST | `CST DESIGN ENVIRONMENT_AMD64.exe` | `Solver_HF_TD_AMD64.exe`、`Solver_HF_Tet_FD_AMD64.exe`、`Solver_HF_Hex_FD_AMD64.exe`、`Solver_HF_TLM_AMD64.exe`、`esolver_AMD64.exe` 等 `Solver_*_AMD64.exe` 族 | `mpiexec.exe` / `mpiexec.hydra.exe` | 完整 `.cst` 路径 |
| FEKO | `cadfeko.exe`、`editfeko.exe` | `feko.exe`、`feko_*.exe`（如 `feko_mkl.csv.impi.exe`）、`prefeko.exe`、`optfeko.exe`、`adaptfeko.exe` | `runfeko.exe` / `mpiexec.exe` / `mpiexec.hydra.exe` | 完整 `.cfx` 路径，或 `--run-from-gui` 前的模型名 |
| COMSOL | `comsol.exe`、`comsolmphserver.exe` | `comsolbatch.exe`、`comsolclusterbatch.exe`，或带 `batch` / `-inputfile` / `-batchlog` / `-outputfile` 的 `comsol.exe` | `mpiexec.exe` / `mpirun.exe` / `mpiexec.hydra.exe` | 完整 `.mph` 路径 |

COMSOL Desktop 的 GUI 求解可能就在 `comsol.exe` 同一个进程里，没有子 worker。这种情况下工具会额外看 `%USERPROFILE%\.comsol\v*\sessions\solverlog_*.log`：日志在最近仍在写 = 求解中，`Current Progress: N %` = 进度，日志里的模型路径 = 工程名。如果 COMSOL 没有开启求解日志，则用保守的 CPU 兜底：连续 `comsolCpuSamples` 个样本超过 `comsolCpuPercent`（默认整机 10%）才标“计算中”，并保留 `comsolCpuColdSamples` 个低样本防抖。核数少的机器请把 `comsolCpuPercent` 调高，避免单核绘图被误判。可用环境变量 `SIMTASKWIDGET_COMSOL_LOGS` 覆盖日志根目录。

- 同一 MPI 作业的多个 worker 归一条；串行求解每个 worker 一条。
- 同名工程并发按“启动器 PID + 启动时间”分别保留。
- 一组结束不影响另一组。
- 一个 MPI 作业一行；**同一个 GUI 可以合法地拥有多组并行求解**（例如一个 HFSS Desktop 里 3 组并行），它们按组分别成行，不合并。
- 只开界面：每个 GUI 一行，显示工程、PID、已开时长和闲置时长；正在求解的 GUI 由任务行代表，不重复。空闲从最后一次求解活动算起，2 天橙、7 天红；**没有工程、没有窗口的老 GUI 会保留显示**，作为“软件没退干净”的提醒。
- 采样失败：保留上一帧任务，头部显示“采集异常”。

> 跨用户/跨会话的进程可能读不到命令行和路径；此时仍按进程树分组，显示组 PID 和“版本未知”，不会漏掉任务。

### 其他 Ansys 产品（Fluent、Maxwell、Mechanical APDL 等）

分组引擎是产品无关的，但每个产品的可执行文件名和版本布局不同，**不会自动识别**。新增一个产品 = 在 `rules/identify.json` 加一条：GUI/worker/launcher/engine 进程名、工程扩展名、版本规则。基于 `ansysedt.exe` 的 AEDT 产品（Maxwell、Q3D、Icepak）在确认 worker 进程名后可以共用一条 AEDT 风格规则；Fluent 和 Mechanical APDL 是另外的二进制。一次求解时的诊断就足够补规则。

## 任务回报（可选）

把 JSON 放进 `reports\`。格式：

```json
{
  "id": "run-20261205-01",
  "title": "耦合器扫频",
  "device": "本机",
  "status": "running",
  "updated": "2026-12-05T07:00:00+08:00",
  "content": "自适应第 2 轮",
  "completed": 2,
  "total": 5,
  "unit": "频点",
  "tool": "HFSS",
  "step": "自适应",
  "project": "Coupler.aedt",
  "run": { "pid": 23364, "born": 1796400000000 }
}
```

| 字段 | 必填 | 说明 |
|---|---|---|
| `id` / `title` / `device` / `content` | 是 | 标识与展示文本 |
| `status` | 是 | `queued` / `running` / `postprocessing` / `blocked` / `failed` / `done` / `cancelled` |
| `updated` | 是 | 带时区 ISO-8601（`+08:00` 或 `Z`） |
| `completed` / `total` | 否 | 成对出现，`0 ≤ completed ≤ total` |
| `tool` / `unit` / `step` / `project` | 否 | 展示信息 |
| `run.pid` | 否 | 关联组内任一 PID（启动器/引擎/GUI/worker） |
| `run.born` | 否 | 该 PID 的 UTC 毫秒启动时间，排除 PID 复用 |

命中后同一任务只显示一行：进程提供运行时长/采样，回报提供排队/进度/结果。未命中回报单独显示；完成/失败/取消默认保留 30 分钟。

## 诊断

- 托盘菜单“生成采集诊断…”：采样 8 秒，写 `diagnostics\inspect-*.txt`；会带上**当前运行实例**的行和空闲 GUI，能直接看到重复行（`[提示] GUI PID ...`）和空工程名（`project=（空）`）。
- `SimTaskWidget.exe --inspect 30`（或 `collect-diagnose.cmd`）：独立进程采样，含进程树、规则、分组和“诊断计算行”；看不到运行中悬浮窗的内存状态。
- `--check`：打印一次识别结果，不显示窗口。
- `--demo`：假数据演示界面。

诊断内容：系统/运行时/DPI/RDP、已装 CST/FEKO/Ansys/Altair/COMSOL 注册表项、当前规则、进程快照（含命令行与文件版本）、进程 CPU 增量、发现的求解组（含 GUI PID/组 key）、当前行/空闲 GUI、回报目录清单，以及主机名/用户名/IP。不含工程文件内容、求解结果或口令。详见 [docs/collect-diagnostics.md](docs/collect-diagnostics.md)。

## 构建

系统自带 .NET Framework 编译器即可，离线、无 NuGet：

```
build.cmd
```

产物在 `dist\SimTaskWidget`。同时生成 `SimTaskWidgetTests.exe`，运行输出 PASS/FAIL。

## 现场状态与限制

- **HFSS**：2026 R1、2022 R1 的 GUI/版本、多开、求解进程已在现场验证；MPI 分组由回归和开发期双机实测覆盖。
- **FEKO**：2021.1 求解链现场实测（`cadfeko → runfeko → mpiexec → pmi_proxy → 大量 feko_mkl.csv.impi.exe`，归为一行）；FEKO 2025 GUI 已实测；其他版本基于安装清单，标待实测。
- **CST**：2024 的 GUI/求解链现场实测（Design Environment → modeler → Solver_HF_TD）；其他版本基于安装清单，标待实测。
- 跨用户进程可能读不到命令行/路径，降级为组 PID/版本未知。
- 悬浮窗为不透明窗口：部分远程/虚拟桌面会丢弃运行期置顶标记，改为创建期置顶 + 每 0.5 秒重申。
- **COMSOL**：6.0 GUI/版本和同进程求解（CPU 兜底“计算中”）已在 31（Windows 10、RDP、125% DPI）实测；该机没有生成 solver log，日志路径保留给开启了日志的配置。10% 的 CPU 阈值在 31 上确认合适。batch/MPI 规则基于文档。
- CST/HFSS/FEKO 的求解日志不解析；排队/进度依赖任务回报（COMSOL 仅用 solver log 做运行/进度信号）。
- 展开高度按当前屏幕工作区封顶，任务多时滚动，不会超出屏幕。
- 界面目前为中文。

完整覆盖情况见 [VERSION-COVERAGE.md](VERSION-COVERAGE.md)。

## 安全

只读进程元数据 + 可选 JSON；不联网、不干预求解器、不装驱动、不提权。安全问题请走 GitHub Security Advisories，见 [SECURITY.md](SECURITY.md)。

## 贡献

见 [CONTRIBUTING.md](CONTRIBUTING.md)。最有用的贡献是**未覆盖版本的现场诊断**和实际进程名。

## 许可

[MIT](LICENSE)
