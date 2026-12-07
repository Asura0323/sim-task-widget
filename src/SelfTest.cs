using System;
using System.Collections.Generic;
using System.IO;

namespace SimTaskWidget
{
    /// <summary>Deterministic regression tests for grouping, versions and report merging.</summary>
    internal static class SelfTest
    {
        private static long _now = 1800000000000L; // fixed UTC ms

        public static int Run(TextWriter log)
        {
            try
            {
                HfssGrouping(log);
                CstGrouping(log);
                FekoGrouping(log);
                CstModelerGui(log);
                IdleGui(log);
                ActiveGui(log);
                HfssGuiProject(log);
                ComsolGrouping(log);
                ComsolLogTest(log);
                ComsolCpuTest(log);
                CandidateSelection(log);
                CpuCountTest(log);
                IdleActivityTest(log);
                DiagnosticSnapshot(log);
                WorkerPatternRule(log);
                ShippedRules(log);
                VersionMapping(log);
                ProjectClues(log);
                ReportParsing(log);
                ReportMerge(log);
                ReportStates(log);
                log.WriteLine("全部通过");
                return 0;
            }
            catch (Exception ex)
            {
                log.WriteLine("FAIL: " + ex.Message);
                return 1;
            }
        }

        private static ProcNode P(int id, int parent, string name, long born, string path, string cmd)
        {
            ProcNode node = new ProcNode();
            node.Id = id;
            node.Parent = parent;
            node.Name = name;
            node.BornMs = born;
            node.Path = path;
            node.CommandLine = cmd;
            return node;
        }

        private static void HfssGrouping(TextWriter log)
        {
            List<ProcNode> nodes = HfssNodes();
            RuleSet rules = RuleSet.Defaults();
            GroupResult result = Grouping.Build(nodes, rules, _now);
            Expect(result.Sessions.Count == 4, "HFSS 应识别 4 个求解组，实际 " + result.Sessions.Count);

            SessionInfo first = Find(result, 20);
            Expect(first != null && first.Workers.Count == 2, "MPI 组应归并 2 个 hf3d 工作进程");
            Expect(first.EnginePid == 11, "HFSS 组应记录求解引擎 PID");
            Expect(first.Version == "2024 R1", "HFSS 路径版本应为 2024 R1，实际 " + first.Version);
            Expect(first.Project == "Coupler.aedt", "HFSS 工程名应为 Coupler.aedt，实际 " + first.Project);

            // Removing one launch must not disturb the unrelated one.
            List<ProcNode> reduced = new List<ProcNode>();
            foreach (ProcNode node in nodes)
                if (node.Id != 42 && node.Id != 43 && node.Id != 21) reduced.Add(node);
            GroupResult after = Grouping.Build(reduced, rules, _now);
            Expect(after.Sessions.Count == 3, "一组结束后应剩 3 组");
            Expect(Find(after, 20) == null, "结束的组不应残留");
            Expect(Find(after, 30) != null && Find(after, 30).Workers.Count == 1, "另一组应继续存在");

            // Same project name in two MPI launches keeps two records.
            List<ProcNode> same = HfssNodes();
            same.Add(P(60, 10, "mpiexec.exe", 2700, null, null));
            same.Add(P(61, 60, "hf3d.exe", 2800,
                @"C:\Program Files\AnsysEM\v241\Win64\hf3d.exe", "\"HFSS.exe\" \"D:\\proj\\Coupler.aedt\""));
            GroupResult twins = Grouping.Build(same, rules, _now);
            Expect(twins.Sessions.Count == 5, "同名工程并发应保留独立记录");
            log.WriteLine("PASS HFSS：MPI 归并、并发隔离、同名工程分列、路径版本");
        }

        private static List<ProcNode> HfssNodes()
        {
            string exe = @"C:\Program Files\AnsysEM\v241\Win64\hf3d.exe";
            string cmd = "\"hf3d.exe\" -ng -batch \"D:\\proj\\Coupler.aedt\"";
            List<ProcNode> nodes = new List<ProcNode>();
            nodes.Add(P(10, 1, "ansysedt.exe", 900, @"C:\Program Files\AnsysEM\v241\Win64\ansysedt.exe", null));
            nodes.Add(P(11, 10, "hfsscomengine.exe", 1000, null, null));
            nodes.Add(P(20, 11, "mpiexec.exe", 2000, null, null));
            nodes.Add(P(30, 11, "mpiexec.exe", 2050, null, null));
            nodes.Add(P(21, 20, "hydra_pmi_proxy.exe", 2100, null, null));
            nodes.Add(P(31, 30, "hydra_pmi_proxy.exe", 2110, null, null));
            nodes.Add(P(42, 21, "hf3d.exe", 2500, exe, cmd));
            nodes.Add(P(43, 21, "hf3d.exe", 2501, exe, cmd));
            nodes.Add(P(44, 31, "hf3d.exe", 2502, exe, "\"hf3d.exe\" -ng -batch \"D:\\proj\\Other.aedt\""));
            nodes.Add(P(50, 11, "hf3d.exe", 2600, exe, null));
            nodes.Add(P(51, 11, "hf3d.exe", 2601, exe, null));
            return nodes;
        }

        private static void CstGrouping(TextWriter log)
        {
            string solver = @"C:\Program Files (x86)\CST Studio Suite 2022\AMD64\Solver_HF_TD_AMD64.exe";
            string solver2 = @"C:\Program Files (x86)\CST Studio Suite 2022\AMD64\Solver_HF_Tet_FD_AMD64.exe";
            string gui = @"C:\Program Files (x86)\CST Studio Suite 2022\AMD64\CST DESIGN ENVIRONMENT_AMD64.exe";
            List<ProcNode> nodes = new List<ProcNode>();
            nodes.Add(P(100, 1, "cst design environment_amd64.exe", 900, gui, null));
            nodes.Add(P(110, 100, "mpiexec.hydra.exe", 2000, null, null));
            for (int i = 0; i < 4; i++)
                nodes.Add(P(111 + i, 110, "solver_hf_td_amd64.exe", 2100 + i, solver, "\"Solver_HF_TD_AMD64.exe\" \"D:\\cst\\horn.cst\""));
            nodes.Add(P(120, 100, "solver_hf_tet_fd_amd64.exe", 3000, solver2, null));
            GroupResult result = Grouping.Build(nodes, RuleSet.Defaults(), _now);
            Expect(result.Sessions.Count == 2, "CST 应识别 2 个求解组，实际 " + result.Sessions.Count);
            SessionInfo mpi = Find(result, 110);
            Expect(mpi != null && mpi.Workers.Count == 4, "CST MPI 组应归并 4 个求解进程");
            Expect(mpi.Version == "2022", "CST 版本应为 2022，实际 " + mpi.Version);
            Expect(mpi.Project == "horn.cst", "CST 工程线索应为 horn.cst，实际 " + mpi.Project);
            Expect(result.IdleGuis.Count == 0, "有求解时 GUI 不应显示为无求解");
            log.WriteLine("PASS CST：Solver_*_AMD64 归并、GUI 版本、工程线索");
        }

        private static void FekoGrouping(TextWriter log)
        {
            string worker = @"C:\Program Files\Altair\2021.1\feko\bin\feko_mkl.csv.impi.exe";
            List<ProcNode> nodes = new List<ProcNode>();
            nodes.Add(P(200, 1, "cadfeko.exe", 900, @"C:\Program Files\Altair\2021.1\feko\bin\cadfeko.exe", null));
            nodes.Add(P(205, 200, "runfeko.exe", 1500, @"C:\Program Files\Altair\2021.1\feko\bin\runfeko.exe", null));
            nodes.Add(P(210, 205, "mpiexec.exe", 1600, @"C:\Program Files\Altair\2021.1\mpi\win64\intel-mpi\bin\mpiexec.exe", null));
            nodes.Add(P(211, 210, "pmi_proxy.exe", 1610, null, null));
            for (int i = 0; i < 3; i++)
                nodes.Add(P(201 + i, 211, "feko_mkl.csv.impi.exe", 2000 + i, worker,
                    "\"" + worker + "\" array2 --run-from-gui"));
            GroupResult result = Grouping.Build(nodes, RuleSet.Defaults(), _now);
            Expect(result.Sessions.Count == 1, "FEKO 应识别 1 个求解组，实际 " + result.Sessions.Count);
            SessionInfo session = result.Sessions[0];
            Expect(session.LeaderPid == 210, "FEKO 组应以 mpiexec 为运行标识");
            Expect(session.Workers.Count == 3, "FEKO 组应归并 3 个 feko_* 工作进程，实际 " + session.Workers.Count);
            Expect(session.Version == "2021.1", "FEKO 版本应为 2021.1，实际 " + session.Version);
            Expect(session.Project == "array2", "FEKO 工程线索应为 array2，实际 " + session.Project);
            Expect(result.IdleGuis.Count == 0, "有求解时 GUI 不应显示为无求解");
            log.WriteLine("PASS FEKO：feko_* 工作进程归并、runfeko/mpiexec 链、工程线索");
        }

        private static void CstModelerGui(TextWriter log)
        {
            string gui = @"C:\Program Files (x86)\CST Studio Suite 2024\AMD64\CST DESIGN ENVIRONMENT_AMD64.exe";
            string modeler = @"C:\Program Files (x86)\CST Studio Suite 2024\AMD64\modeler_AMD64.exe";
            string solver = @"C:\Program Files (x86)\CST Studio Suite 2024\AMD64\Solver_HF_TD_AMD64.exe";
            List<ProcNode> nodes = new List<ProcNode>();
            nodes.Add(P(100, 1, "cst design environment_amd64.exe", 900, gui,
                "\"" + gui + "\" \"D:\\cst\\horn.cst\""));
            nodes.Add(P(120, 100, "modeler_amd64.exe", 1000, modeler,
                "\"" + modeler + "\" -info:D:\\cst\\horn.cst"));
            nodes.Add(P(121, 120, "solver_hf_td_amd64.exe", 2000, solver,
                "\"" + solver + "\" 127.0.0.1:50242:120 \"D:\\cst\\horn.cst\" -procgroup0"));
            GroupResult result = Grouping.Build(nodes, RuleSet.Defaults(), _now);
            Expect(result.Sessions.Count == 1, "CST 应识别 1 个求解组");
            Expect(result.Sessions[0].GuiPid == 100, "CST 求解组应回溯到 Design Environment，而不是 modeler");
            Expect(result.IdleGuis.Count == 0, "正在求解的 CST 主界面不应再显示无求解");
            log.WriteLine("PASS CST：solver → modeler → Design Environment 的归属");
        }

        private static void HfssGuiProject(TextWriter log)
        {
            List<ProcNode> nodes = new List<ProcNode>();
            nodes.Add(P(10, 1, "ansysedt.exe", 900, @"C:\Program Files\AnsysEM\v221\Win64\ansysedt.exe",
                "\"ansysedt.exe\" \"D:\\p\\FromGui.aedt\""));
            nodes.Add(P(11, 10, "hfsscomengine.exe", 1000, null, null));
            nodes.Add(P(42, 11, "hf3d.exe", 2000, @"C:\Program Files\AnsysEM\v221\Win64\hf3d.exe",
                "12644_117 12644_118 \"C:\\Temp\\hfss_x.pjt/\" -solve_frequency_sweep"));
            GroupResult result = Grouping.Build(nodes, RuleSet.Defaults(), _now);
            Expect(result.Sessions.Count == 1, "HFSS 应识别 1 个求解组");
            Expect(result.Sessions[0].Project == "FromGui.aedt",
                "hf3d 命令行没有工程时应回退到 GUI 的工程名，实际 " + result.Sessions[0].Project);
            log.WriteLine("PASS HFSS：工作进程无工程名时回退到 GUI");
        }

        private static void ComsolGrouping(TextWriter log)
        {
            string batch = @"C:\Program Files\COMSOL\COMSOL62\Multiphysics\bin\win64\comsolbatch.exe";
            List<ProcNode> nodes = new List<ProcNode>();
            nodes.Add(P(300, 1, "comsol.exe", 900, @"C:\Program Files\COMSOL\COMSOL62\Multiphysics\bin\win64\comsol.exe", null));
            nodes.Add(P(310, 300, "mpiexec.exe", 1000, null, null));
            for (int i = 0; i < 4; i++)
                nodes.Add(P(311 + i, 310, "comsolbatch.exe", 2000 + i, batch,
                    "\"" + batch + "\" -inputfile \"D:\\comsol\\model.mph\" -np 4"));
            GroupResult result = Grouping.Build(nodes, RuleSet.Defaults(), _now);
            Expect(result.Sessions.Count == 1, "COMSOL batch 应识别 1 个求解组");
            Expect(result.Sessions[0].Workers.Count == 4, "COMSOL MPI 应归并 4 个 comsolbatch 进程");
            Expect(result.Sessions[0].Version == "6.2", "COMSOL 版本应为 6.2，实际 " + result.Sessions[0].Version);
            Expect(result.Sessions[0].Project == "model.mph", "COMSOL 工程应为 model.mph，实际 " + result.Sessions[0].Project);

            List<ProcNode> guiRunner = new List<ProcNode>();
            guiRunner.Add(P(320, 1, "comsol.exe", 900, @"C:\Program Files\COMSOL\COMSOL62\Multiphysics\bin\win64\comsol.exe",
                "\"comsol.exe\" -inputfile \"D:\\comsol\\gui.mph\""));
            GroupResult gui = Grouping.Build(guiRunner, RuleSet.Defaults(), _now);
            Expect(gui.Sessions.Count == 1 && gui.IdleGuis.Count == 0,
                "带 -inputfile 的 comsol.exe 应算求解而不是空闲界面");

            List<ProcNode> guiNp = new List<ProcNode>();
            guiNp.Add(P(321, 1, "comsol.exe", 900, @"C:\Program Files\COMSOL\COMSOL62\Multiphysics\bin\win64\comsol.exe",
                "\"comsol.exe\" -np 4"));
            GroupResult np = Grouping.Build(guiNp, RuleSet.Defaults(), _now);
            Expect(np.Sessions.Count == 0 && np.IdleGuis.Count == 1,
                "comsol.exe -np 4 是桌面版限核，不应算求解");

            ToolRule comsol = RuleSet.Defaults().Tools[3];
            ProcNode v60 = P(330, 0, "comsol.exe", 900,
                @"D:\Program Files\comsol6\COMSOL60\Multiphysics\bin\win64\comsol.exe", null);
            Expect(Grouping.ResolveVersion(comsol, new ProcNode[] { v60 }) == "6.0",
                "COMSOL60 路径应映射为 6.0");

            string clusterBatch = @"D:\Program Files\comsol6\COMSOL60\Multiphysics\bin\win64\comsolclusterbatch.exe";
            List<ProcNode> cluster = new List<ProcNode>();
            cluster.Add(P(400, 1, "mpiexec.exe", 1000, null, null));
            for (int i = 0; i < 2; i++)
                cluster.Add(P(401 + i, 400, "comsolclusterbatch.exe", 2000 + i, clusterBatch,
                    "\"" + clusterBatch + "\" -inputfile \"D:\\comsol\\cluster.mph\" -outputfile \"D:\\comsol\\out.mph\""));
            GroupResult mpi = Grouping.Build(cluster, RuleSet.Defaults(), _now);
            Expect(mpi.Sessions.Count == 1 && mpi.Sessions[0].Workers.Count == 2,
                "COMSOL cluster MPI 应归并为 1 组 2 个 worker");
            Expect(mpi.Sessions[0].Project == "cluster.mph", "COMSOL cluster MPI 工程应为 cluster.mph");

            log.WriteLine("PASS COMSOL：comsolbatch/clusterbatch MPI 归并、GUI 命令行求解、6.0 版本/工程");
        }

        private static void ComsolLogTest(TextWriter log)
        {
            string root = Path.Combine(Path.GetTempPath(), "simwidget-comsol-" + Guid.NewGuid().ToString("N"));
            string sessions = Path.Combine(root, "v60", "sessions");
            Directory.CreateDirectory(sessions);
            try
            {
                string file = Path.Combine(sessions, "solverlog_2026-12-05_090000_1234.log");
                File.WriteAllText(file, "Model: D:\\comsol\\waveguide.mph\r\nCurrent Progress: 37 %\r\n");
                DateTime nowUtc = DateTime.UtcNow;
                File.SetCreationTimeUtc(file, nowUtc.AddSeconds(-80));
                File.SetLastWriteTimeUtc(file, nowUtc);

                ToolRule comsol = RuleSet.Defaults().Tools[3];
                ProcNode node = P(1234, 0, "comsol.exe", 900,
                    @"D:\Program Files\comsol6\COMSOL60\Multiphysics\bin\win64\comsol.exe", null);
                List<TaskRow> rows = ComsolLogs.Scan(root, comsol, new ProcNode[] { node }, Collector.NowMs, 15000);
                Expect(rows.Count == 1, "COMSOL 求解日志应生成 1 行");
                Expect(rows[0].Percent == 37, "COMSOL 进度应为 37%，实际 " + rows[0].Percent);
                Expect(rows[0].Project == "waveguide.mph", "COMSOL 日志中的工程应为 waveguide.mph");
                Expect(rows[0].Version == "6.0", "COMSOL 日志行版本应为 6.0");

                File.SetLastWriteTimeUtc(file, nowUtc.AddMinutes(-5));
                rows = ComsolLogs.Scan(root, comsol, new ProcNode[] { node }, Collector.NowMs, 15000);
                Expect(rows.Count == 0, "停止更新的 COMSOL 日志不应再算求解");
                log.WriteLine("PASS COMSOL 日志：进度、工程、版本、过期判定");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch (Exception) { }
            }
        }

        private static void ComsolCpuTest(TextWriter log)
        {
            ToolRule comsol = RuleSet.Defaults().Tools[3];
            ComsolCpuTracker tracker = new ComsolCpuTracker();
            ProcNode node = P(700, 0, "comsol.exe", 1000,
                @"D:\Program Files\comsol6\COMSOL60\Multiphysics\bin\win64\comsol.exe", null);
            node.CpuMs = 10000;
            List<ComsolCpuHit> hits = tracker.Update(new ProcNode[] { node }, comsol, RuleSet.Defaults(), 1000);
            Expect(hits.Count == 0, "COMSOL CPU 首个样本不应直接判定求解");

            node.CpuMs += 4000L * Environment.ProcessorCount;
            hits = tracker.Update(new ProcNode[] { node }, comsol, RuleSet.Defaults(), 5000);
            Expect(hits.Count == 0, "COMSOL CPU 单样本高占用不应直接判定求解");

            node.CpuMs += 4000L * Environment.ProcessorCount;
            hits = tracker.Update(new ProcNode[] { node }, comsol, RuleSet.Defaults(), 9000);
            Expect(hits.Count == 1, "COMSOL CPU 连续两个高占用样本应判定计算中");

            node.CpuMs += 0;
            hits = tracker.Update(new ProcNode[] { node }, comsol, RuleSet.Defaults(), 13000);
            Expect(hits.Count == 1, "COMSOL CPU 单个低采样不应立即掉行");
            hits = tracker.Update(new ProcNode[] { node }, comsol, RuleSet.Defaults(), 17000);
            Expect(hits.Count == 1, "COMSOL CPU 两个低采样仍应保留防抖");
            hits = tracker.Update(new ProcNode[] { node }, comsol, RuleSet.Defaults(), 21000);
            Expect(hits.Count == 0, "COMSOL CPU 连续三个低采样后应取消计算中");
            log.WriteLine("PASS COMSOL CPU：连续高占用判定、掉行防抖与回落");
        }

        private static void CandidateSelection(TextWriter log)
        {
            List<ProcNode> nodes = new List<ProcNode>();
            for (int i = 0; i < 10; i++)
                nodes.Add(P(100 + i, 1, "ansysedt.exe", 900 + i, @"C:\Program Files\AnsysEM\v221\Win64\ansysedt.exe", null));
            for (int i = 0; i < 60; i++)
                nodes.Add(P(200 + i, 1, "mpiexec.exe", 1000 + i, null, null));
            for (int i = 0; i < 100; i++)
                nodes.Add(P(400 + i, 999, "hf3d.exe", 2000 + i, @"C:\Program Files\AnsysEM\v221\Win64\hf3d.exe", null));

            List<ProcNode> candidates = Scanner.SelectCandidates(nodes, RuleSet.Defaults());
            Expect(candidates.Count == 71,
                "候选应按 PID 去重、GUI 全留、worker 每组一个，实际 " + candidates.Count);
            log.WriteLine("PASS 候选选择：重复工具/同名 worker 不再膨胀");
        }

        private static void CpuCountTest(TextWriter log)
        {
            ProcNode node = P(800, 1, "comsol.exe", 900,
                @"C:\Program Files\COMSOL\COMSOL62\Multiphysics\bin\win64\comsol.exe", null);
            ComsolCpuHit hit = new ComsolCpuHit();
            hit.Node = node;
            hit.SinceMs = _now - 10000;
            Snapshot snapshot = Collector.Compose(new ProcNode[] { node }, null, RuleSet.Defaults(), null,
                _now, null, new ComsolCpuHit[] { hit });
            Expect(snapshot.Cpu == 1, "COMSOL CPU 行应单独计入“计算”");
            Expect(snapshot.Running == 0, "COMSOL CPU 行不应计入“求解”");
            log.WriteLine("PASS 计数口径：计算中单独计数，不计入求解");
        }

        private static void IdleActivityTest(TextWriter log)
        {
            RuleSet rules = RuleSet.Defaults();
            List<ProcNode> active = new List<ProcNode>();
            active.Add(P(10, 1, "ansysedt.exe", 900, @"C:\Program Files\AnsysEM\v221\Win64\ansysedt.exe", null));
            active.Add(P(20, 10, "hf3d.exe", 1000, @"C:\Program Files\AnsysEM\v221\Win64\hf3d.exe", null));
            Dictionary<int, long> activity = new Dictionary<int, long>();
            long t1 = 1800000000000L;
            Snapshot running = Collector.Compose(active, null, rules, null, t1, null, null, activity);
            Expect(running.IdleGuis.Count == 0, "求解中的 GUI 不应出现在空闲列表");

            List<ProcNode> idle = new List<ProcNode>();
            idle.Add(active[0]);
            long t2 = t1 + 3600000L;
            Snapshot stopped = Collector.Compose(idle, null, rules, null, t2, null, null, activity);
            Expect(stopped.IdleGuis.Count == 1, "求解结束后应回到空闲 GUI");
            Expect(stopped.IdleGuis[0].IdleSinceMs == t1,
                "空闲计时应从最后一次求解活动开始，实际 " + stopped.IdleGuis[0].IdleSinceMs);

            Dictionary<string, long> saved = new Dictionary<string, long>();
            saved[GuiActivityStore.Key(10, 900)] = t1;
            Snapshot restarted = Collector.Compose(idle, null, rules, null, t2, null, null,
                new Dictionary<int, long>(), saved);
            Expect(restarted.IdleGuis[0].IdleSinceMs == t1,
                "悬浮窗重启后应从持久化的最后活动时间继续，实际 " + restarted.IdleGuis[0].IdleSinceMs);
            log.WriteLine("PASS 空闲计时：任务结束后从最后一次活动起算，重启后保持");
        }

        private static void DiagnosticSnapshot(TextWriter log)
        {
            string reports = Path.Combine(Path.GetTempPath(), "simwidget-diag-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(reports);
            string path = null;
            try
            {
                RuleSet rules = RuleSet.Defaults();
                Config config = new Config();
                config.ReportsDirectory = reports;
                Snapshot snapshot = new Snapshot();
                snapshot.AtMs = _now;
                snapshot.Running = 2;
                for (int i = 0; i < 2; i++)
                {
                    TaskRow row = new TaskRow();
                    row.Key = "dup:" + i;
                    row.Tool = "HFSS";
                    row.Version = "2022 R1";
                    row.Title = "重复行";
                    row.Project = "";
                    row.GroupText = "组 PID 42";
                    row.Status = "求解中";
                    row.StatusKey = "running";
                    row.Source = "auto";
                    row.GuiPid = 42;
                    row.Pids.Add(42);
                    snapshot.Rows.Add(row);
                }
                path = Diagnose.Write(rules, config, 0, snapshot);
                string text = File.ReadAllText(path);
                Expect(text.Contains("project=（空）"), "诊断应标出空工程名");
                Expect(text.Contains("[提示] GUI PID 42 同时对应 2 行"), "诊断应提示同一 GUI 多行");
                log.WriteLine("PASS 诊断：运行快照、空工程名、重复 GUI 提示");
            }
            finally
            {
                if (!String.IsNullOrEmpty(path)) { try { File.Delete(path); } catch (Exception) { } }
                try { Directory.Delete(reports, true); } catch (Exception) { }
            }
        }

        private static void WorkerPatternRule(TextWriter log)
        {
            string path = Path.Combine(Path.GetTempPath(), "simwidget-rules-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path,
                    "{\"tools\":[{\"id\":\"x\",\"label\":\"X\",\"guis\":[\"xgui.exe\"],\"workers\":[]," +
                    "\"workerPatterns\":[\"^x_.*\\\\.exe$\"],\"projectExtensions\":[\".x\"],\"versions\":[]}]}");
                RuleSet rules = RuleSet.Load(path);
                Expect(rules.Tools.Count == 1, "仅配 workerPatterns 的工具不应被丢弃");
                Expect(rules.Tools[0].IsWorker("x_solver.exe"), "workerPatterns 应能匹配 worker");
                log.WriteLine("PASS 规则：workerPatterns-only 工具保留");
            }
            finally { try { File.Delete(path); } catch (Exception) { } }
        }

        private static void ShippedRules(TextWriter log)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rules", "identify.json");
            Expect(File.Exists(path), "发布包应带 rules/identify.json");
            RuleSet rules = RuleSet.Load(path);
            Expect(rules.Tools.Count == 4, "发布规则应包含 4 款软件，实际 " + rules.Tools.Count);
            string batch = @"C:\Program Files\COMSOL\COMSOL62\Multiphysics\bin\win64\comsolbatch.exe";
            List<ProcNode> nodes = new List<ProcNode>();
            nodes.Add(P(1, 0, "mpiexec.exe", 100, null, null));
            nodes.Add(P(2, 1, "comsolbatch.exe", 200, batch,
                "\"" + batch + "\" -inputfile \"D:\\comsol\\shipped.mph\" -np 2"));
            GroupResult result = Grouping.Build(nodes, rules, _now);
            Expect(result.Sessions.Count == 1 && result.Sessions[0].Project == "shipped.mph",
                "发布的 identify.json 应能识别 COMSOL batch");
            log.WriteLine("PASS 发布规则：identify.json 四款软件、COMSOL 规则可用");
        }

        private static void IdleGui(TextWriter log)
        {
            List<ProcNode> nodes = new List<ProcNode>();
            nodes.Add(P(300, 1, "ansysedt.exe", 900, @"C:\Program Files\AnsysEM\v261\Win64\ansysedt.exe",
                "\"ansysedt.exe\" \"D:\\p\\A.aedt\""));
            nodes.Add(P(301, 1, "ansysedt.exe", 1000, @"C:\Program Files\AnsysEM\v241\Win64\ansysedt.exe",
                "\"ansysedt.exe\" \"D:\\p\\B.aedt\""));
            GroupResult result = Grouping.Build(nodes, RuleSet.Defaults(), _now);
            Expect(result.Sessions.Count == 0, "只开界面不应产生求解组");
            Expect(result.IdleGuis.Count == 2, "两个 HFSS 界面应各显示一行，实际 " + result.IdleGuis.Count);
            Expect(result.IdleGuis[0].Version == "2026 R1" && result.IdleGuis[0].Project == "A.aedt",
                "较早启动的界面应排在前并带工程名");
            Expect(result.IdleGuis[1].Version == "2024 R1" && result.IdleGuis[1].Project == "B.aedt",
                "每个界面应带自己的版本和工程名");
            Expect(result.IdleGuis[0].StartedMs == 900, "界面应记录启动时间用于显示已开时长");
            log.WriteLine("PASS 仅开界面：多 GUI 分行、版本/工程/启动时间");
        }

        private static void ActiveGui(TextWriter log)
        {
            List<ProcNode> nodes = HfssNodes();
            nodes.Add(P(70, 1, "ansysedt.exe", 700, @"C:\Program Files\AnsysEM\v241\Win64\ansysedt.exe",
                "\"ansysedt.exe\" \"D:\\p\\Idle.aedt\""));
            GroupResult result = Grouping.Build(nodes, RuleSet.Defaults(), _now);
            Expect(result.IdleGuis.Count == 1 && result.IdleGuis[0].Pid == 70,
                "求解中的 GUI 不应再显示无求解，空闲 GUI 仍要显示");
            log.WriteLine("PASS 多 GUI：求解中的界面不重复，空闲界面保留");
        }

        private static void VersionMapping(TextWriter log)
        {
            ToolRule hfss = RuleSet.Defaults().Tools[0];
            ProcNode node = P(1, 0, "hf3d.exe", 1, @"C:\Program Files\AnsysEM\v261\Win64\hf3d.exe", null);
            Expect(Grouping.ResolveVersion(hfss, new ProcNode[] { node }) == "2026 R1", "v261 应映射为 2026 R1");
            node.Path = @"D:\AnsysEM\v222\Win64\hf3d.exe";
            Expect(Grouping.ResolveVersion(hfss, new ProcNode[] { node }) == "2022 R2", "v222 应映射为 2022 R2");
            node.Path = @"C:\Program Files\AnsysEM\AnsysEM20.1\Win64\ansysedt.exe";
            Expect(Grouping.ResolveVersion(hfss, new ProcNode[] { node }) == "20.1", "AnsysEM20.1 应映射为 20.1");
            node.Path = @"C:\Program Files\AnsysEM\HFSS15.0\Win64\ansysedt.exe";
            Expect(Grouping.ResolveVersion(hfss, new ProcNode[] { node }) == "15.0", "HFSS15.0 应映射为 15.0");
            log.WriteLine("PASS 版本映射：v222 / v261 / 20.1 / 15.0");
        }

        private static void ProjectClues(TextWriter log)
        {
            ToolRule hfss = RuleSet.Defaults().Tools[0];
            Expect(Grouping.ProjectName(hfss, P(1, 0, "hf3d.exe", 1, null, "\"x\" \"D:\\a b\\Filter.aedt\"")) == "Filter.aedt",
                "带空格的绝对路径应取工程名");
            Expect(Grouping.ProjectName(hfss, P(1, 0, "hf3d.exe", 1, null, "hf3d.exe -ng relative\\x.aedt")) == null,
                "相对路径不应当作工程证据");
            Expect(Grouping.ProjectName(hfss, P(1, 0, "hf3d.exe", 1, null, null)) == null, "无命令行应无工程名");
            log.WriteLine("PASS 工程线索：仅接受完整绝对路径");
        }

        private static void ReportParsing(TextWriter log)
        {
            string dir = Path.Combine(Path.GetTempPath(), "simwidget-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "01.json"),
                    "{\"id\":\"run1\",\"title\":\"测试\",\"device\":\"本机\",\"status\":\"running\"," +
                    "\"updated\":\"2026-12-05T07:00:00+08:00\",\"content\":\"x\",\"completed\":1,\"total\":4,\"unit\":\"频点\"}");
                File.WriteAllText(Path.Combine(dir, "02.json"),
                    "{\"id\":\"run2\",\"title\":\"测试2\",\"device\":\"本机\",\"status\":\"running\"," +
                    "\"updated\":\"2026-12-05T07:00:00\",\"content\":\"x\"}");
                File.WriteAllText(Path.Combine(dir, "03.json"),
                    "{\"id\":\"run1\",\"title\":\"重复\",\"device\":\"本机\",\"status\":\"queued\"," +
                    "\"updated\":\"2026-12-05T07:00:00+08:00\",\"content\":\"x\"}");
                QueueReadResult result = QueueSource.Read(dir);
                Expect(result.Reports.Count == 1, "应只接受 1 条有效回报，实际 " + result.Reports.Count);
                Expect(result.Warnings.Count == 2, "应记录 2 条无效/重复警告，实际 " + result.Warnings.Count);
                Report report = result.Reports[0];
                Expect(report.Completed == 1 && report.Total == 4, "进度计数应被读取");
                Expect(report.Unit == "频点", "单位应被读取");
                log.WriteLine("PASS 回报解析：时区、必填字段、计数、去重");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        private static void ReportMerge(TextWriter log)
        {
            RuleSet rules = RuleSet.Defaults();
            List<ProcNode> nodes = HfssNodes();
            QueueReadResult queue = new QueueReadResult();
            Report report = NewReport("r1", "running", _now - 10000);
            report.RunPid = 20;
            report.RunBornMs = 2000;
            report.Completed = 2;
            report.Total = 5;
            report.Unit = "频点";
            report.Content = "自适应第 2 轮";
            queue.Reports.Add(report);

            Snapshot snapshot = Collector.Compose(nodes, null, rules, queue, _now, null);
            TaskRow merged = FindRow(snapshot, "hfss:20/2000");
            Expect(merged != null, "运行标识应把回报合并进自动会话");
            Expect(merged.Source == "both", "合并行来源应为 both");
            Expect(merged.Completed == 2 && merged.Total == 5, "合并行应保留进度");
            Expect(snapshot.Rows.Count == 4, "合并后不应多出重复行，实际 " + snapshot.Rows.Count);
            Expect(snapshot.Running == 4, "四个求解组应计为求解中");

            // Use the test's fixed clock, not the wall clock, or this becomes
            // time-travel-dependent after 2027-01-15.
            report.Updated = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero)
                .AddMilliseconds(_now - 10 * 60000);
            Snapshot staleMatched = Collector.Compose(nodes, null, rules, queue, _now, null);
            TaskRow staleRow = FindRow(staleMatched, "hfss:20/2000");
            Expect(staleRow != null && staleRow.Stale, "命中但久未刷新的回报应提示过期");
            Expect(staleRow.StatusKey == "running", "进程仍活着时过期回报不应改成 stale");
            Expect(staleMatched.Running == 4, "进程仍活着时应继续计入求解数");

            report.RunBornMs = 1999;
            Snapshot mismatch = Collector.Compose(nodes, null, rules, queue, _now, null);
            Expect(mismatch.Rows.Count == 5, "启动时间不符时不应合并");
            Expect(FindRow(mismatch, "run:r1") != null, "未匹配的回报应单独成行");
            log.WriteLine("PASS 运行标识：PID+启动时间合并、时间不符不合并");
        }

        private static void ReportStates(TextWriter log)
        {
            RuleSet rules = RuleSet.Defaults();
            List<ProcNode> none = new List<ProcNode>();
            QueueReadResult queue = new QueueReadResult();

            Report queued = NewReport("q1", "queued", _now - 5000);
            Report stale = NewReport("r9", "running", _now - 10 * 60000);
            Report done = NewReport("d1", "done", _now - 60 * 60000);
            queue.Reports.Add(queued);
            queue.Reports.Add(stale);
            queue.Reports.Add(done);

            Snapshot snapshot = Collector.Compose(none, null, rules, queue, _now, null);
            Expect(snapshot.Queued == 1, "排队回报应计入排队数");
            Expect(FindRow(snapshot, "run:q1") != null, "排队回报应显示");
            Expect(FindRow(snapshot, "run:r9").Stale, "超时未更新的求解回报应标记过期");
            Expect(FindRow(snapshot, "run:r9").StatusKey == "stale", "过期求解回报不应再算求解中");
            Expect(snapshot.Running == 0, "过期求解回报不应计入求解数");
            Expect(FindRow(snapshot, "run:d1") == null, "超过保留期的完成回报应隐藏");
            Expect(snapshot.Rows[0].StatusKey == "queued" && snapshot.Rows[1].StatusKey == "stale",
                "排序应为排队中、过期");

            Snapshot failed = Collector.Compose(null, "WMI 不可用", rules, queue, _now, snapshot);
            Expect(!failed.Ok, "采样失败应标记采集异常");
            Expect(failed.Rows.Count == snapshot.Rows.Count, "采样失败应保留上次任务");
            log.WriteLine("PASS 状态：排队计数、回报过期、完成保留期、采集异常");
        }

        private static Report NewReport(string id, string status, long updatedMs)
        {
            Report report = new Report();
            report.Id = id;
            report.Title = "任务 " + id;
            report.Device = "本机";
            report.Status = status;
            report.Content = "内容";
            report.Updated = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(updatedMs);
            return report;
        }

        private static SessionInfo Find(GroupResult result, int leaderPid)
        {
            foreach (SessionInfo session in result.Sessions)
                if (session.LeaderPid == leaderPid) return session;
            return null;
        }

        private static TaskRow FindRow(Snapshot snapshot, string key)
        {
            foreach (TaskRow row in snapshot.Rows)
                if (row.Key == key) return row;
            return null;
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
