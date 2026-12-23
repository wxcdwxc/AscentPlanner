using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace MyFirstMod
{
    /// <summary>
    /// 把积分过程逐步写成 CSV，用来和游戏里的真实飞行逐秒对照，定位"算出来和实际差很多"到底差在哪。
    ///
    /// 文件位置：&lt;KSP 根目录&gt;/GameData/AscentPlanner/Plugins/PluginData/TrajectoryDebug/trajectory_yyyyMMdd_HHmmss.csv
    /// 编码：UTF-8 带 BOM（Excel 直接双击打开，中文表头不乱码）
    ///
    /// 文件结构：
    ///   # 开头                 本次运行的参数、用的分级数据（来自 MJ）、单位说明
    ///   step,time_s,...        表头
    ///   每一行                 一个积分步的中间量
    ///
    /// 写文件失败（磁盘只读、目录被占…）不会影响弹道计算，只是没有调试文件。
    /// </summary>
    public sealed class TrajectoryDebugLog : IDisposable
    {
        public const string FolderName = "TrajectoryDebug";

        /// <summary>列名，顺序和 WriteStep 的写法一一对应</summary>
        private static readonly string[] Columns =
        {
            "step",            // 第几步
            "stage",           // 第几级（1 起）
            "ksp_stage",       // MJ 给的 KSP 级号
            "time_s",          // 时刻 s
            "h_m",             // 高度 m
            "h_km",
            "x_m",             // 水平距离 m
            "v_ms",            // 速度 m/s
            "theta_deg",       // 速度倾角 °
            "mass_kg",
            "alpha_deg",       // 攻角 °
            "thrust_N",
            "drag_N",
            "lift_N",
            "q_Pa",            // 动压
            "rho_kg_m3",
            "p_kPa",
            "a_thrust",        // T/m
            "a_drag",          // D/m
            "a_lift",          // L/m
            "vdot",            // dV/dt
            "thetadot_deg_s",  // dθ/dt
            "mdot_kg_s",       // 秒耗量
            "burning"          // 1=发动机工作
        };

        private readonly StreamWriter   _writer;
        private readonly StringBuilder  _line = new StringBuilder(512);
        private bool _broken;

        public string FilePath { get; }
        public string FileName => Path.GetFileName(FilePath);
        public int    Rows     { get; private set; }
        public string Error    { get; private set; } = string.Empty;

        private TrajectoryDebugLog(string path, StreamWriter writer)
        {
            FilePath = path;
            _writer  = writer;
        }

        // ------------------------------------------------------------------ 创建 / 关闭

        /// <summary>创建本次运行的文件；失败时返回 null 并通过 error 给出原因</summary>
        public static TrajectoryDebugLog TryCreate(out string error)
        {
            error = string.Empty;

            try
            {
                string dir = Path.Combine(ModRoot(), "GameData", "AscentPlanner", "Plugins", "PluginData", FolderName);
                Directory.CreateDirectory(dir);

                string name = "trajectory_" +
                              DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv";
                string path = Path.Combine(dir, name);

                // UTF8Encoding(true) → 带 BOM，Excel 打开中文表头才正常
                var writer = new StreamWriter(path, false, new UTF8Encoding(true)) { AutoFlush = false };

                return new TrajectoryDebugLog(path, writer);
            }
            catch (Exception e)
            {
                error = e.Message;
                return null;
            }
        }

        private static string ModRoot()
        {
            try
            {
                if (!string.IsNullOrEmpty(KSPUtil.ApplicationRootPath))
                    return KSPUtil.ApplicationRootPath;
            }
            catch
            {
                // 忽略，走下面的退路
            }

            // 退路：插件 DLL 位于 GameData/AscentPlanner/Plugins/，往上三级就是 KSP 根目录
            try
            {
                string dll = typeof(TrajectoryDebugLog).Assembly.Location;
                if (!string.IsNullOrEmpty(dll))
                {
                    DirectoryInfo dir = new DirectoryInfo(Path.GetDirectoryName(dll));
                    for (int i = 0; i < 3 && dir?.Parent != null; i++)
                        dir = dir.Parent;
                    if (dir != null) return dir.FullName;
                }
            }
            catch
            {
                // 忽略
            }

            try { return Directory.GetCurrentDirectory(); }
            catch { return "."; }
        }

        public void Dispose()
        {
            try
            {
                _writer.Flush();
                _writer.Dispose();
            }
            catch (Exception e)
            {
                Error = e.Message;
            }
        }

        /// <summary>把内存里的行推给磁盘（崩溃也不至于整份文件丢掉）</summary>
        public void Flush()
        {
            if (_broken) return;
            try { _writer.Flush(); }
            catch (Exception e) { _broken = true; Error = e.Message; }
        }

        // ------------------------------------------------------------------ 头部

        /// <summary>写本次运行的参数和分级数据（# 注释行）</summary>
        public void WritePreamble(double alphaMaxDeg, double k, double turnStartS,
                                  bool useYawAxis, bool includeSecondStage,
                                  AscentPlan plan, string source, double stepSeconds)
        {
            var inv = CultureInfo.InvariantCulture;

            WriteComment("MyFirstMod 上升段弹道调试日志");
            WriteComment("生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv));
            WriteComment(string.Format(inv, "最大攻角 α_m: {0:F3} °   转向系数 k: {1:F4}   转向开始: {2:F3} s", alphaMaxDeg, k, turnStartS));
            WriteComment("攻角规律: t < t0 时 alpha = 0；之后 alpha(t) = 4*α_m*e^(-k*u)*(e^(-k*u) - 1)，u = t - t0（负值=低头）");
            WriteComment("转向轴: " + (useYawAxis ? "偏航（绕机头方向，双助推器侧向转向）" : "俯仰（绕机翼方向）"));
            WriteComment("包含第二级: " + (includeSecondStage ? "是" : "否"));
            WriteComment(string.Format(inv, "积分: 定步长 RK4，步长 {0:F3} s，重力 g 取常数", stepSeconds));
            WriteComment("数据来源: " + (source ?? string.Empty));
            WriteComment("读表说明: h/x/v/theta/mass 是**本步起点**的状态；" +
                         "alpha/thrust/drag/lift/q/rho/p/a_*/vdot 也都是本步起点的值。最后一行是关机时刻的状态，中间量留空。");
            WriteComment("单位: 长度 m、时间 s、质量 kg、力 N、角度 °、动压 Pa、密度 kg/m³、压力 kPa");

            if (plan != null)
            {
                WriteComment("---- 分级数据（来自 MJ，单位已换算成 SI）----");
                WriteComment("stage ksp_stage mass0_kg mass1_kg burn_s isp_s thrust_vac_kN thrust_sl_kN mj_sl_kN twr_sl twr_vac mdot_kg_s aero_scale sl_source");
                WriteComment("thrust_sl_kN 取自 MJ 的 AtmoStats.Thrust（= mj_sl_kN）；" +
                             "twr_sl * 9.80665 * geeASL * mass0 应当等于它，用来自检取到的是不是同一段");

                for (int i = 0; i < plan.Stages.Count; i++)
                {
                    AscentInputs st = plan.Stages[i];
                    string sl = double.IsNaN(st.ThrustSlN)
                        ? "NaN"
                        : (st.ThrustSlN / 1000.0).ToString("F3", inv);

                    string mjSl = double.IsNaN(st.ThrustSlMjN)
                        ? "NaN"
                        : (st.ThrustSlMjN / 1000.0).ToString("F3", inv);

                    WriteComment(string.Format(inv,
                        "{0} {1} {2:F1} {3:F1} {4:F2} {5:F2} {6:F3} {7} {8} {9:F4} {10:F4} {11:F4} {12:F3}  {13}",
                        i + 1, st.KSPStage, st.Mass0Kg, st.Mass1Kg, st.BurnTimeS, st.IspS,
                        st.ThrustN / 1000.0, sl, mjSl, st.SlTWR, st.VacTWR,
                        st.MassFlowKgS, st.AeroScale,
                        st.SlSource ?? string.Empty));

                    if (!string.IsNullOrEmpty(st.SlCrossCheck))
                        WriteComment("  交叉核对: " + st.SlCrossCheck);
                }
            }
        }

        /// <summary>写表头行</summary>
        public void WriteColumnHeader()
        {
            if (_broken) return;

            _line.Length = 0;
            for (int i = 0; i < Columns.Length; i++)
            {
                if (i > 0) _line.Append(',');
                _line.Append(Columns[i]);
            }

            try { _writer.WriteLine(_line.ToString()); }
            catch (Exception e) { _broken = true; Error = e.Message; }
        }

        /// <summary>写一行注释（# 开头），用于标记分离、关机等事件</summary>
        public void WriteComment(string text)
        {
            if (_broken) return;
            try
            {
                _writer.Write("# ");
                _writer.WriteLine(text ?? string.Empty);
            }
            catch (Exception e) { _broken = true; Error = e.Message; }
        }

        // ------------------------------------------------------------------ 每一步

        /// <summary>
        /// 写一个积分步。<paramref name="detail"/> 为 null 时中间量列留空（用于关机时刻的收尾行）。
        /// </summary>
        public void WriteStep(int step, int stageNumber, int kspStage,
                              AscentState state, AscentStepDetail detail)
        {
            if (_broken) return;

            _line.Length = 0;
            _line.Append(step.ToString(CultureInfo.InvariantCulture));
            AppendInt(stageNumber);
            AppendInt(kspStage);

            AppendNum(detail?.Time ?? double.NaN, "F3");
            AppendNum(state.H, "F2");
            AppendNum(state.H / 1000.0, "F5");
            AppendNum(state.X, "F2");
            AppendNum(state.V, "F3");
            AppendNum(state.Theta * 180.0 / Math.PI, "F4");
            AppendNum(state.Mass, "F2");

            AppendNum(detail?.AlphaDeg          ?? double.NaN, "F4");
            AppendNum(detail?.ThrustN           ?? double.NaN, "F1");
            AppendNum(detail?.DragN             ?? double.NaN, "F2");
            AppendNum(detail?.LiftN             ?? double.NaN, "F2");
            AppendNum(detail?.DynamicPressure   ?? double.NaN, "F3");
            AppendNum(detail?.Density           ?? double.NaN, "E5");
            AppendNum(detail?.PressureKpa       ?? double.NaN, "E5");
            AppendNum(detail?.ThrustAccel       ?? double.NaN, "F4");
            AppendNum(detail?.DragAccel         ?? double.NaN, "F4");
            AppendNum(detail?.LiftAccel         ?? double.NaN, "F4");
            AppendNum(detail?.VDot              ?? double.NaN, "F4");
            AppendNum(detail?.ThetaDotDeg       ?? double.NaN, "F5");
            AppendNum(detail?.MassFlowKgS       ?? double.NaN, "F4");
            AppendInt(detail == null ? -1 : (detail.Burning ? 1 : 0));

            try
            {
                _writer.WriteLine(_line.ToString());
                Rows++;
            }
            catch (Exception e)
            {
                _broken = true;
                Error   = e.Message;
            }
        }

        // ------------------------------------------------------------------ 数字格式

        private void AppendInt(int value)
        {
            _line.Append(',');
            _line.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>NaN 输出空单元格（"-1" / 空值在 Excel 里比 "NaN" 好处理）</summary>
        private void AppendNum(double value, string format)
        {
            _line.Append(',');
            if (double.IsNaN(value) || double.IsInfinity(value)) return;
            _line.Append(value.ToString(format, CultureInfo.InvariantCulture));
        }
    }
}
