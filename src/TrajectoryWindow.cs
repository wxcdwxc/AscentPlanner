using System;
using System.Collections;
using System.Diagnostics;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 上升段弹道窗口：
    ///   三个输入（最大攻角 α_m / 转向系数 k / 转向开始时间 t0）+「包含第二级」勾选框 +「计算弹道」按钮，
    ///   计算完成后显示关机时刻的高度、水平距离、速度、速度倾角（角度制）。
    ///
    /// 勾上"包含第二级"时按 MJ 的前两个分级分段积分：助推器段 → 分离（质量跳变）→ 芯级段。
    /// 积分用协程分帧跑（每帧约 25 ms），所以算几秒也不会把游戏卡住。
    ///
    /// 勾上"输出调试文件"时，每一步积分都往
    ///   GameData/AscentPlanner/Plugins/PluginData/TrajectoryDebug/trajectory_时间戳.csv
    /// 写一行：状态量、角度（度）、推力/阻力/升力、动压、密度、气压、各加速度分量、攻角。
    /// </summary>
    public class TrajectoryWindow : DisplayModule
    {
        private const double STEP_SECONDS    = 0.1;    // 积分步长
        private const double FRAME_BUDGET_MS = 25.0;   // 每帧最多算多久
        private const int    MAX_STEPS       = 200000; // 安全上限
        private const float  CAPTURE_TIMEOUT = 5.0f;   // 等 MJ 分级数据的最长时间

        /// <summary>画图用的采样间隔（步）：10 步 = 1 s 一个点</summary>
        public const int SAMPLE_EVERY = 10;

        // ---- 输入 ----
        private readonly EditableDouble _alphaMaxDeg = new EditableDouble(5.0);   // 度
        private readonly EditableDouble _k           = new EditableDouble(0.3);
        private readonly EditableDouble _turnStartS  = new EditableDouble(20.0);   // 秒

        // 第二阶段转向：f2(t) = α_m2 * (cos(2π/T*(t−t_start)) − 1)/2，t ∈ [t_start, t_end]，T = t_end − t_start
        private readonly EditableDouble _alphaMax2Deg = new EditableDouble(5.0);   // 度
        private readonly EditableDouble _turnStart2S  = new EditableDouble(60.0);  // 秒
        private readonly EditableDouble _turnEnd2S    = new EditableDouble(120.0); // 秒

        private bool _includeSecondStage;                                        // 默认不勾
        private bool _useYawAxis;                                                // 默认绕俯仰轴
        private bool _writeDebug;                                         // 默认写调试文件

        // ---- 运行状态 ----
        private bool   _running;
        private float  _progress;
        private string _status = "就绪";
        private string _source = "";

        // ---- 结果 ----
        private bool        _hasResult;
        private AscentState _burnout;
        private double      _burnoutTime;
        private int         _stageCount = 1;

        // ---- 级间分离（仅两级时有效）----
        private bool        _hasSeparation;
        private AscentState _separation;
        private double      _separationTime;

        // ---- 调试文件 ----
        private string _debugFile = "";
        private string _debugNote = "";
        private string _thrustNote = "";

        // ---- 画图用的结果包 ----
        private TrajectoryRun _run;

        // ---- 飞行跟随 ----
        private bool   _followAscent;
        private string _followNote = "";
        private string _profileNote = "";

        // ---- 参数预设 ----
        private string _presetName = "";
        private string _presetNote = "";
        private string _lastVesselName = "";

        /// <summary>最近一次计算的结果包（没算过就是 null），绘图窗口直接读它</summary>
        public TrajectoryRun LastRun { get; private set; }

        public TrajectoryWindow()
        {
            WindowRect = new Rect(300f, 140f, 300f, 30f);
        }

        public override string GetName() => "上升段弹道计算";

        // ---------------------------------------------------------------- 参数持久化

        /// <summary>把六个转向参数写进 settings.cfg</summary>
        public void SaveTo(ConfigNode node)
        {
            if (node == null) return;

            var inv = System.Globalization.CultureInfo.InvariantCulture;

            node.AddValue("alphaMaxDeg",  _alphaMaxDeg.Val.ToString("R", inv));
            node.AddValue("turnK",        _k.Val.ToString("R", inv));
            node.AddValue("turnStartS",   _turnStartS.Val.ToString("R", inv));
            node.AddValue("alphaMax2Deg", _alphaMax2Deg.Val.ToString("R", inv));
            node.AddValue("turnStart2S",  _turnStart2S.Val.ToString("R", inv));
            node.AddValue("turnEnd2S",    _turnEnd2S.Val.ToString("R", inv));
        }

        /// <summary>读回六个转向参数；缺项就保持默认值</summary>
        public void LoadFrom(ConfigNode node)
        {
            if (node == null) return;

            ReadValue(node, "alphaMaxDeg",  _alphaMaxDeg);
            ReadValue(node, "turnK",        _k);
            ReadValue(node, "turnStartS",   _turnStartS);
            ReadValue(node, "alphaMax2Deg", _alphaMax2Deg);
            ReadValue(node, "turnStart2S",  _turnStart2S);
            ReadValue(node, "turnEnd2S",    _turnEnd2S);
        }

        // ---------------------------------------------------------------- 参数预设

        /// <summary>把六个转向参数存到以输入框命名的文件</summary>
        private void SavePreset()
        {
            var node = new ConfigNode("ASCENTPARAMS");

            SaveTo(node);

            _presetNote = AscentPresets.TrySave(_presetName, node, out string path, out string error)
                ? "已保存: " + System.IO.Path.GetFileName(path)
                : "保存失败: " + error;
        }

        /// <summary>从输入框命名的文件读回六个转向参数</summary>
        private void LoadPreset()
        {
            ConfigNode node = AscentPresets.TryLoad(_presetName, out string path, out string error);

            if (node == null)
            {
                _presetNote = "读取失败: " + error;
                return;
            }

            LoadFrom(node);
            _presetNote = "已读取: " + System.IO.Path.GetFileName(path);
        }

        private static void ReadValue(ConfigNode node, string key, EditableDouble field)
        {
            string text = node.GetValue(key);
            if (text == null) return;

            if (double.TryParse(text, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double value))
                field.Val = value;
        }

        protected override void WindowGUI(int windowID)
        {
            GUILayout.BeginVertical();

            // ---- 参数 ----
            GUILayout.BeginVertical(GUI.skin.box);
            GuiUtils.SimpleTextBox("最大攻角 α_m:", _alphaMaxDeg, "°", 60);
            GuiUtils.SimpleTextBox("转向系数 k:", _k, "", 60);
            GuiUtils.SimpleTextBox("转向开始时间:", _turnStartS, "s", 60);
            GUILayout.Label("── 第二阶段转向 ──");
            GuiUtils.SimpleTextBox("α_m2:", _alphaMax2Deg, "°", 60);
            GuiUtils.SimpleTextBox("t_start:", _turnStart2S, "s", 60);
            GuiUtils.SimpleTextBox("t_end:", _turnEnd2S, "s", 60);
            _includeSecondStage = GUILayout.Toggle(_includeSecondStage, "包含第二级（助推器 → 芯级）");
            _useYawAxis         = GUILayout.Toggle(_useYawAxis, "转向轴用偏航（双助推器侧向转向）");
            _writeDebug         = GUILayout.Toggle(_writeDebug, "输出调试文件（每步一行）");

            // ---- 参数预设：按名字存/取 ----
            GUILayout.Label("── 参数预设 ──");

            string vesselName = FlightGlobals.ActiveVessel != null
                ? AscentPresets.Sanitize(FlightGlobals.ActiveVessel.vesselName)
                : "";

            if (string.IsNullOrEmpty(_presetName))
                _presetName = vesselName;
            else if (_presetName == _lastVesselName)
                _presetName = vesselName;      // 没手动改过就跟着当前飞船走

            _lastVesselName = vesselName;

            GUILayout.BeginHorizontal();
            GUILayout.Label("配置名", GUILayout.Width(60));
            _presetName = GUILayout.TextField(_presetName, 32);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存")) SavePreset();
            if (GUILayout.Button("读取")) LoadPreset();
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_presetNote))
                GUILayout.Label(_presetNote);

            GUILayout.EndVertical();

            // ---- 状态 / 结果 ----
            GUILayout.BeginVertical(GUI.skin.box);

            if (_running)
            {
                GUILayout.Label(_status, GuiUtils.YellowLabel);
                GUILayout.Label($"进度 {_progress * 100f:F0}%");
            }
            else
            {
                GUILayout.Label(_status, _hasResult ? GuiUtils.GreenLabel : GUI.skin.label);
            }

            if (_hasResult)
            {
                if (_hasSeparation)
                    GUILayout.Label($"助推器分离 t={_separationTime:F1}s  h={_separation.H / 1000.0:F2}km  " +
                                    $"x={_separation.X / 1000.0:F2}km  v={_separation.V:F0}m/s  " +
                                    $"θ={_separation.Theta * Mathf.Rad2Deg:F1}°");

                GUILayout.Label($"── 关机时刻 t = {_burnoutTime:F1} s（共 {_stageCount} 级）──");
                Row("高度",     $"{_burnout.H / 1000.0:F3} km");
                Row("水平距离", $"{_burnout.X / 1000.0:F3} km");
                Row("速度",     $"{_burnout.V:F1} m/s");
                Row("速度倾角", $"{_burnout.Theta * Mathf.Rad2Deg:F2}°");
            }

            if (!string.IsNullOrEmpty(_source))
                GUILayout.Label(_source);

            if (!string.IsNullOrEmpty(_thrustNote))
                GUILayout.Label(_thrustNote, GUILayout.MaxWidth(300f));

            if (!string.IsNullOrEmpty(_debugFile))
                GUILayout.Label("调试: " + _debugFile);

            if (!string.IsNullOrEmpty(_profileNote))
                GUILayout.Label(_profileNote);

            if (!string.IsNullOrEmpty(_debugNote))
                GUILayout.Label(_debugNote, GuiUtils.OrangeLabel);

            GUILayout.EndVertical();

            // ---- 按钮 ----
            bool oldEnabled = GUI.enabled;
            GUI.enabled = !_running;
            if (GUILayout.Button(_running ? "计算中…" : "计算弹道"))
                BeginSolve();
            GUI.enabled = oldEnabled;

            bool hasRun = LastRun != null && LastRun.HasSamples;
            GUI.enabled = hasRun;
            if (GUILayout.Button(hasRun ? "绘制弹道曲线" : "绘制弹道曲线（先算一次）"))
            {
                TrajectoryPlotWindow plot = MyFirstModAddon.Instance != null ? MyFirstModAddon.Instance.Plot : null;
                if (plot != null) plot.Show();
            }
            GUI.enabled = true;

            // ---- 飞行跟随：按规划好的 α(t) 走，姿态交给 MJ ----
            AscentFollower follower = MyFirstModAddon.Instance != null ? MyFirstModAddon.Instance.Follower : null;

            if (follower != null)
                _followAscent = follower.Active;      // 跟随可能自己停（换船/未加载），以实际状态为准

            bool followWanted = GUILayout.Toggle(_followAscent, "按俯仰角剖面跟随（借 MJ 姿态控制）");
            if (followWanted != _followAscent)
            {
                _followAscent = followWanted;

                if (followWanted) StartFollow();
                else StopFollow();
            }

            if (follower != null && follower.Active)
                GUILayout.Label(follower.Status, GuiUtils.GreenLabel);
            else if (!string.IsNullOrEmpty(_followNote))
                GUILayout.Label(_followNote, GuiUtils.OrangeLabel);
            else if (follower != null && follower.Status != "未跟随")
                GUILayout.Label(follower.Status);       // 例如"已到预定飞行时间，停止跟随"

            GUILayout.EndVertical();
        }

        /// <summary>开始跟随：把最近一次计算用的 α(t) 交给 AscentFollower</summary>
        private void StartFollow()
        {
            AscentFollower follower = MyFirstModAddon.Instance != null ? MyFirstModAddon.Instance.Follower : null;
            if (follower == null)
            {
                _followAscent = false;
                _followNote   = "宿主未就绪";
                return;
            }

            if (LastRun == null || LastRun.PitchDeg.Count < 2)
            {
                _followAscent = false;
                _followNote   = "先算一次弹道，才有俯仰角剖面";
                return;
            }

            if (!follower.Start(FlightGlobals.ActiveVessel, LastRun, this, out string error))
            {
                _followAscent = false;
                _followNote   = error;
                return;
            }

            _followNote = "";
        }

        private void StopFollow()
        {
            if (MyFirstModAddon.Instance != null)
                MyFirstModAddon.Instance.Follower.Stop();
        }

        private static void Row(string key, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(key, GUILayout.Width(80));
            GUILayout.Label(value);
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 说明"这一级到底出多大推力、起飞推重比多少"，以及海平面推力是怎么来的。
        /// 推重比 &lt; 1 说明按这份数据火箭飞不起来，一眼就能看出来。
        /// </summary>
        private static string BuildThrustNote(AscentPlan plan)
        {
            if (plan == null || plan.Stages.Count == 0) return string.Empty;

            AscentInputs s = plan.Stages[0];
            double slN     = double.IsNaN(s.ThrustSlN) ? s.ThrustN : s.ThrustSlN;
            double weightN = s.Mass0Kg * s.G;
            double twr     = weightN > 0 ? slN / weightN : double.NaN;

            string note = $"推力 KSP#{s.KSPStage}: 真空 {s.ThrustN / 1000.0:F1} kN / 海平面 {slN / 1000.0:F1} kN";

            if (!double.IsNaN(s.SlTWR))
                note += $"（MJ 海平面推重比 {s.SlTWR:F2}）";

            note += $"\n起飞推重比 {twr:F2}";

            if (plan.Stages.Count > 1)
            {
                AscentInputs s2 = plan.Stages[1];
                double sl2 = double.IsNaN(s2.ThrustSlN) ? s2.ThrustN : s2.ThrustSlN;
                note += $"\n芯级 KSP#{s2.KSPStage}: 真空 {s2.ThrustN / 1000.0:F1} kN / 海平面 {sl2 / 1000.0:F1} kN" +
                        (double.IsNaN(s2.SlTWR) ? "" : $"（MJ 推重比 {s2.SlTWR:F2}）");
            }

            if (!string.IsNullOrEmpty(s.SlSource))
                note += "\n来源: " + s.SlSource;

            if (!string.IsNullOrEmpty(s.SlCrossCheck))
                note += "\n交叉核对: " + s.SlCrossCheck;

            return note;
        }

        private void BeginSolve()
        {
            if (_running) return;

            Vessel vessel = FlightGlobals.ActiveVessel;
            if (vessel == null)
            {
                _status    = "没有飞行器";
                _hasResult = false;
                return;
            }

            MyFirstModAddon host = MyFirstModAddon.Instance;
            if (host == null)
            {
                _status    = "宿主未就绪";
                _hasResult = false;
                return;
            }

            host.StartCoroutine(SolveRoutine(vessel));
        }

        private IEnumerator SolveRoutine(Vessel vessel)
        {
            _running       = true;
            _hasResult     = false;
            _hasSeparation = false;
            _progress      = 0f;
            _source        = "";
            _debugFile     = "";
            _debugNote     = "";
            _status        = "读取 MJ 分级信息…";

            // 攻角程序（窗口里是度，内部用弧度）：第一段转向 + 第二段余弦转向
            double alphaMaxDeg  = _alphaMaxDeg.Val;
            double kCoeff       = _k.Val;
            double turnStart    = _turnStartS.Val;
            double alphaMax2Deg = _alphaMax2Deg.Val;
            double turnStart2   = _turnStart2S.Val;
            double turnEnd2     = _turnEnd2S.Val;

            double alphaMaxRad  = alphaMaxDeg  * Math.PI / 180.0;
            double alphaMax2Rad = alphaMax2Deg * Math.PI / 180.0;

            Func<double, double> alpha = AscentProfiles.TwoStage(alphaMaxRad, kCoeff, turnStart,
                                                                 alphaMax2Rad, turnStart2, turnEnd2);

            // ---- 阶段 1：从 MJ 取一次分级数据（燃油流仿真是异步的，可能要等几帧）----
            var aero = new FarAeroProvider(vessel, _useYawAxis);
            AscentPlan plan = null;
            string message  = "";
            bool includeSecond = _includeSecondStage;
            bool useYaw        = _useYawAxis;
            float startTime    = Time.realtimeSinceStartup;

            while (true)
            {
                if (AscentPlan.TryCapture(vessel, aero, alpha, includeSecond, out plan, out message, out bool retry))
                    break;

                // retry=false 说明是硬性失败（没装 MJ、分级不够…），不用干等
                if (!retry || Time.realtimeSinceStartup - startTime > CAPTURE_TIMEOUT)
                {
                    _status  = "读取分级失败：" + message;
                    _running = false;
                    yield break;
                }

                yield return null;
            }

            _source     = message;
            _stageCount = plan.Stages.Count;

            // ---- 推力核对：真空/海平面推力和起飞推重比直接摆出来，别等上天才发现推力比重量小 ----
            _thrustNote = BuildThrustNote(plan);
            UnityEngine.Debug.Log("[MyFirstMod] " + _thrustNote);

            // ---- 阶段 2：检查输入 ----
            double totalBurn = plan.TotalBurnTime;
            if (totalBurn <= 0 || plan.Stages[0].Mass0Kg <= 0)
            {
                _status  = "分级数据无效（燃烧时间或质量为零）";
                _running = false;
                yield break;
            }

            // ---- 阶段 3：准备调试文件 ----
            TrajectoryDebugLog debug = null;
            if (_writeDebug)
            {
                debug = TrajectoryDebugLog.TryCreate(out string debugError);
                if (debug == null)
                {
                    _debugNote = "调试文件创建失败：" + debugError;
                    UnityEngine.Debug.LogWarning("[MyFirstMod] 调试文件创建失败: " + debugError);
                }
                else
                {
                    debug.WritePreamble(alphaMaxDeg, kCoeff, turnStart, useYaw, includeSecond,
                                        plan, message, STEP_SECONDS);
                    debug.WriteColumnHeader();

                    _debugFile = debug.FileName;
                }
            }

            // 每步的中间量：绘图要动压/攻角，所以不管写不写调试文件都要捕获
            for (int i = 0; i < plan.Stages.Count; i++)
                if (plan.Stages[i].Detail == null)
                    plan.Stages[i].Detail = new AscentStepDetail();

            _status = plan.Stages.Count > 1 ? "积分中（第一级 → 第二级）…" : "积分中…";

            // ---- 阶段 4：分帧 RK4 积分，多级逐段推进 ----
            double t    = 0.0;
            double[] y  = AscentState.Initial(plan.Stages[0].Mass0Kg).ToArray();
            int steps   = 0;
            int rows    = 0;
            int lastKspStage = plan.Stages[plan.Stages.Count - 1].KSPStage;

            var watch = new Stopwatch();
            bool completed = false;

            double lastQ        = 0.0;
            double lastAlphaDeg = 0.0;

            // 画图用的结果包（1 s 一个采样点 + 关键时刻）
            _run = new TrajectoryRun
            {
                StageCount       = plan.Stages.Count,
                Source           = message,
                TurnStartS       = turnStart,
                LastKspStage     = plan.Stages[plan.Stages.Count - 1].KSPStage,
                SecondTurnStartS = turnStart2,
                StepSeconds      = STEP_SECONDS
            };

            // 俯仰角剖面：下标 i ↔ t = i × 0.1 s，初值 = 90°（垂直上升）
            _run.PitchDeg.Add(90.0);

            _run.Samples.Add(new PlotSample { T = 0.0, State = AscentState.FromArray(y), Q = 0.0, AlphaDeg = 0.0 });

            try
            {
                if (debug != null)
                {
                    debug.WriteComment(string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "---- 积分开始 t=0 h=0 x=0 v=1.0 m/s theta=90° m={0:F1} kg ----", y[4]));
                }

                for (int si = 0; si < plan.Stages.Count; si++)
                {
                    AscentInputs stage = plan.Stages[si];

                    // 这一级的点火时刻（全局时间轴）：RHS 用 t − StageStartTimeS 判断烧没烧完
                    stage.StageStartTimeS = t;

                    double tStageEnd = t + stage.BurnTimeS;

                    if (debug != null && si > 0)
                    {
                        debug.WriteComment(string.Format(
                            System.Globalization.CultureInfo.InvariantCulture,
                            "---- 进入第 {0} 级（KSP#{1}）t={2:F2}s m={3:F1}kg ----",
                            si + 1, stage.KSPStage, t, y[4]));
                    }

                    while (t < tStageEnd && steps < MAX_STEPS)
                    {
                        watch.Restart();

                        while (t < tStageEnd && steps < MAX_STEPS &&
                               watch.Elapsed.TotalMilliseconds < FRAME_BUDGET_MS)
                        {
                            double dt = Math.Min(STEP_SECONDS, tStageEnd - t);

                            // 步首状态存档：调试行里的状态和中间量必须取自同一时刻
                            var before = new AscentState(y[0], y[1], y[2], y[3], y[4]);
                            if (stage.Detail != null) stage.Detail.Reset();

                            y = AscentSolver.Rk4Step(t, y, dt, stage);
                            t += dt;
                            steps++;

                            lastQ        = stage.Detail != null ? stage.Detail.DynamicPressure : double.NaN;
                            lastAlphaDeg = stage.Detail != null ? stage.Detail.AlphaDeg : double.NaN;

                            // 俯仰角剖面：每步（0.1 s）存一个 = 速度倾角 θ + 设定攻角 α
                            _run.PitchDeg.Add(y[3] * 180.0 / Math.PI + alpha(t) * 180.0 / Math.PI);

                            // 采样给绘图窗口（默认 1 s 一个点，末点补一次）
                            if (steps % SAMPLE_EVERY == 0)
                                _run.Samples.Add(new PlotSample
                                {
                                    T        = t,
                                    State    = new AscentState(y[0], y[1], y[2], y[3], y[4]),
                                    Q        = lastQ,
                                    AlphaDeg = lastAlphaDeg
                                });

                            if (debug != null)
                            {
                                rows++;
                                debug.WriteStep(rows, si + 1, stage.KSPStage, before, stage.Detail);
                            }
                        }

                        if (debug != null) debug.Flush();   // 每帧推一次盘，游戏崩了也有数据

                        _progress = totalBurn > 0 ? (float)(t / totalBurn) : 0f;
                        yield return null;
                    }

                    // 级间分离：记录分离时刻状态，然后丢掉助推器（质量跳到下一级的点火质量）
                    if (si + 1 < plan.Stages.Count)
                    {
                        _separation     = AscentState.FromArray(y);
                        _separationTime = t;
                        _hasSeparation  = true;

                        _run.StageSwitchTime = t;
                        _run.StageSwitch     = _separation;

                        if (debug != null)
                        {
                            debug.WriteComment(string.Format(
                                System.Globalization.CultureInfo.InvariantCulture,
                                "---- 助推器分离 t={0:F2}s h={1:F0}m x={2:F0}m v={3:F1}m/s theta={4:F2}° m={5:F1}kg ----",
                                t, _separation.H, _separation.X, _separation.V,
                                _separation.Theta * 180.0 / Math.PI, _separation.Mass));
                        }

                        y[4] = plan.Stages[si + 1].Mass0Kg;
                        _status = $"第一级结束（t = {t:F1} s），芯级继续…";
                    }
                }

                // ---- 阶段 5：出结果 ----
                _burnout     = AscentState.FromArray(y);
                _burnoutTime = t;
                _hasResult   = true;
                _progress    = 1f;
                _status      = plan.Stages.Count > 1 ? "计算完成（两级）" : "计算完成";
                completed    = true;

                // 收尾采样 + 发布给绘图窗口
                _run.Samples.Add(new PlotSample
                {
                    T = t, State = _burnout, Q = lastQ, AlphaDeg = lastAlphaDeg
                });
                _run.Burnout     = _burnout;
                _run.BurnoutTime = t;
                LastRun          = _run;

                // 写弹道文件给改装过的 MechJeb2 读取
                _profileNote = AscentProfileFile.TrySave(_run, vessel, out _, out string profileError)
                    ? "弹道文件: " + AscentProfileFile.FileName + $"（{_run.PitchDeg.Count} 点 / {t:F1}s）"
                    : "弹道文件写入失败: " + profileError;

                // 武装真实飞行录像：起飞后每 0.1 s 记一个点，到上升段总时间为止
                if (MyFirstModAddon.Instance != null)
                    MyFirstModAddon.Instance.Recorder.Arm(vessel, plan.TotalBurnTime, _writeDebug);

                if (debug != null)
                {
                    rows++;
                    debug.WriteStep(rows, plan.Stages.Count, lastKspStage, _burnout, null);
                    debug.WriteComment(string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "---- 关机时刻 t={0:F2}s h={1:F0}m x={2:F0}m v={3:F1}m/s theta={4:F2}° m={5:F1}kg 共 {6} 行 ----",
                        t, _burnout.H, _burnout.X, _burnout.V, _burnout.Theta * 180.0 / Math.PI,
                        _burnout.Mass, rows));
                }
            }
            finally
            {
                if (debug != null)
                {
                    debug.Flush();
                    debug.Dispose();

                    if (!string.IsNullOrEmpty(debug.Error))
                        _debugNote = "调试文件写入中断：" + debug.Error;

                    UnityEngine.Debug.Log($"[MyFirstMod] 调试文件: {debug.FilePath}（{debug.Rows} 行）");
                }

                _running = false;
            }

            if (completed)
            {
                UnityEngine.Debug.Log($"[MyFirstMod] 弹道: t={t:F1}s h={_burnout.H:F0}m x={_burnout.X:F0}m " +
                                      $"v={_burnout.V:F1}m/s theta={_burnout.Theta * Mathf.Rad2Deg:F2}° " +
                                      $"m={_burnout.Mass:F0}kg stages={plan.Stages.Count} | {_source}");
            }
        }
    }
}
