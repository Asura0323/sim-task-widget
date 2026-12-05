# 代码审阅请求｜SimTaskWidget v0.2.0 候选（离线仿真悬浮窗）

## 背景

`SimTaskWidget` 是给实验室 Windows 仿真服务器用的**离线、只读**桌面悬浮窗：扫本机进程树，识别 CST / HFSS / FEKO / COMSOL 的求解任务，合并可选 JSON 任务回报（排队/进度/结果）。要求：普通用户可运行、不联网、不申请管理员、不干扰求解器。

当前是 v0.2.0 候选，主要新增：

- COMSOL 适配（batch/MPI + GUI 命令行分类 + solver log + CPU 兜底）
- CST 求解归属修正（`modeler_AMD64.exe` 是子窗口，不是 GUI）
- HFSS 工程名回退到 GUI 的 `.aedt`
- 顶部栏“求解/排队/空闲”计数、空闲 GUI 超时橙/红提醒
- 采样性能重做（Toolhelp 主扫描 + WMI 只补候选命令行并缓存 + 自适应间隔）
- 窗口高度按屏幕工作区封顶

## 代码位置

- 审阅源：`D:\aam\sim-task-widget-oss`（已脱敏的 OSS 仓库，本地 `main`，领先 GitHub 5 个 commit，**未 push**）
- 运行包/内部文档：`D:\aam\sim-task-widget`（代码与 OSS 仓库一致）
- 请只读审阅，不要改代码、不要 push、不要动求解器工程。

## 重点范围

1. `src/Scanner.cs`
   - Toolhelp 主扫描、WMI 全量回退、`QueryCommandLines` 按 PID 补命令行
   - PID + 启动时间（`BornMs`）防复用；跨用户读不到命令行/路径时的降级
   - WMI 失败后的退避；`SelectCandidates` 是否会漏掉真实 worker
2. `src/Grouping.cs` / `src/Rules.cs`
   - 最近 MPI 启动器/引擎祖先的回溯；串行 worker；同名并发
   - CST `modeler` 中间层；HFSS 工程名回退；COMSOL GUI/worker 分类
   - 版本映射（v2xx / AnsysEMxx.y / COMSOLxx）
3. `src/Collector.cs` / `src/ComsolLogs.cs` / `src/ComsolCpuTracker.cs`
   - 日志 mtime/进度解析；CPU 兜底的阈值、连续样本、回落和去重
   - 采集线程与 UI 的线程安全；采样失败时保留上一帧
   - 任务回报合并、状态/计数、保留期
4. `src/UI/WidgetForm.cs` / `src/UI/TaskList.cs`
   - 置顶、DPI、拖拽、屏幕高度封顶、滚动、空闲颜色
   - 顶部栏计数与紧凑宽度
5. 安全/离线性
   - 无网络请求、无管理员、无驱动；只读进程元数据和 `reports\*.json`
   - 写文件只限配置与诊断输出

## 已知风险（请重点质疑）

- **COMSOL GUI 求解**可能就在 `comsol.exe` 内，31 上没有生成 solver log；CPU 兜底（默认整机 20%、连续 2 个样本）是启发式，可能误报/漏报短求解，标签用“计算中”而非“求解中”。阈值是否合理？
- Toolhelp 主扫描 + WMI 补命令行：跨用户、PID 复用、WMI 不可用时是否仍有正确降级？
- 自适应间隔（3.5s/5s/7s）在任务刚启动/刚结束时是否有明显延迟？
- UI 的 `TopMost` 重申、`MaxListHeight` 计算、125%/150% DPI 和 RDP 场景。
- 顶部栏“空闲”计数是否把正在求解的 GUI 误算进去。

## 请执行

```powershell
cd D:\aam\sim-task-widget-oss
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
& .\dist\SimTaskWidget\SimTaskWidgetTests.exe
```

可选：`SimTaskWidget.exe --check`、`--demo`、`--inspect 8`。不要用真实求解器做破坏性测试。

## 交付

在看板/留言里给出：

- 结论：通过 / 有保留 / 不通过
- findings：严重级别、`文件:行`、问题、可复现步骤、建议修复
- 实际运行的命令与结果
- 残余风险（尤其 COMSOL CPU 兜底、跨用户、RDP）

只审阅，不改代码；修复由 DSH 统一处理。
