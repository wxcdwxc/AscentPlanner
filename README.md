# AscentPlanner — MechJeb 风格的 KSP 插件脚手架

一个能编译、能进游戏、能开窗口的最小 mod，窗口的写法和 MechJeb2 同一套（IMGUI + `DisplayModule` 基类 + `GUILayout` 排版）。

## 目录结构

```
MyFirstMod/
├─ AscentPlanner.csproj          # 老式（非 SDK 风格）net48 工程，和 MechJeb2 一样
├─ build.ps1                  # 编译（不需要 Visual Studio）
├─ deploy.ps1                 # 拷进 KSP 的 GameData
├─ src/
│  ├─ AssemblyInfo.cs         # 程序集版本信息
│  ├─ MyFirstModAddon.cs      # [KSPAddon] 入口：工具栏按钮 / F7 / F8 / OnGUI / 设置存取
│  ├─ DisplayModule.cs        # MJ 风格窗口基类（显隐、拖拽、贴边、WindowID）
│  ├─ GuiUtils.cs             # 彩色 Label / SimpleTextBox / ToggledTextBox / ButtonTextBox
│  ├─ EditableDouble.cs       # 输入框与 double 之间的桥梁
│  ├─ TrajectoryWindow.cs     # 弹道计算窗口（F7）
│  ├─ TrajectoryPlotWindow.cs # 弹道曲线窗口（F8）
│  ├─ TrajectoryRun.cs        # 一次计算的结果包（采样点 + 分离/关机时刻）
│  ├─ Plot/
│  │  ├─ PlotBuffer.cs        # RGBA32 像素缓冲 + 线/圆/方/叉/三角（纯 C#）
│  │  └─ PlotCanvas.cs        # 数据↔像素映射、1/2/5 刻度、网格、折线、标记
│  ├─ MainWindow.cs           # 主窗口：状态区 + 参数区 + 10Hz 刷新（旧实验窗口）
│  └─ SettingsWindow.cs       # 设置子窗口（演示主窗口开关子窗口）
└─ GameData/AscentPlanner/       # 直接扔进 KSP 的那一层
   ├─ Plugins/AscentPlanner.dll
   ├─ Icons/icon.png          # 38×38 工具栏图标
   └─ AscentPlanner.version      # CKAN 用的版本文件
```

## 编译

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

脚本做的事就是一行 msbuild（真正的编译器是 .NET SDK 自带的 Roslyn，不是 VS）：

```powershell
dotnet msbuild AscentPlanner.csproj /t:Rebuild /p:Configuration=Release `
  /p:TargetFrameworkRootPath="D:\mjbuild\refasm\" `
  /p:KspManaged="D:\Epic\KerbalSpaceProgram\Simplified_Chinese\KSP_x64_Data\Managed"
```

- `KspManaged`：KSP 的 `KSP_x64_Data\Managed` 目录，提供 `Assembly-CSharp.dll` 与 `UnityEngine.*`
- `TargetFrameworkRootPath`：.NET Framework 4.8 的引用程序集（NuGet `Microsoft.NETFramework.ReferenceAssemblies.net48` 解包到 D 盘），替代 VS 的 targeting pack

## 部署

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy.ps1
```

或者手动把 `GameData\AscentPlanner` 整个复制到 `<KSP>\GameData\AscentPlanner`。KSP 必须处于退出状态。

## 进游戏验证

1. 进发射台（Flight 场景）
2. 右上角工具栏出现「M」图标，或直接按 **F7**
3. 应当弹出两个窗口：`MyFirstMod · 主窗口`、`MyFirstMod · 设置`
4. 拖动标题栏移动；关掉再按 F7 会记住位置（存在 `GameData\AscentPlanner\settings.cfg`）
5. 看 `KSP.log`（游戏根目录）里的 `[MyFirstMod]` 行排错

## 对照 MechJeb2 的映射

| 本工程 | MechJeb2 里对应的东西 |
|---|---|
| `DisplayModule.cs` | `MechJeb2/DisplayModule.cs`（`WindowGUI`/`GetName`/`Enabled`） |
| `GuiUtils.cs` | `MechJeb2/GuiUtils.cs`（`SimpleTextBox`/`ToggledTextBox`/`YellowLabel`） |
| `EditableDouble.cs` | `MechJeb2/EditableDouble.cs` + `EditableInt` |
| `MyFirstModAddon.cs` | `MechJebCore` + `MechJebModuleMenu`（工具栏、窗口调度、持久化） |
| `MainWindow.cs` | `MechJebModuleAscentMenu.cs`（状态区 + 参数区 + 按钮区 + 10Hz 字符串刷新） |

## 试验窗口：分级 + 气动（v0.2）

按 **F8**，或在主窗口点「打开 分级 / 气动 窗口」。

- **分级**：`MjStageSource` 通过 `vessel.GetMasterMechJeb()` 拿到 `MechJebCore`，读 `StageStats.VacStats / AtmoStats`
  （`MechJebLib.FuelFlowSimulation.FuelStats`），列出第一个 Δv > 100 m/s 的分级
- **气动**：`FarAeroProbe` 调 `FARAPI.CalculateVesselAeroForces(vessel, out force, out torque, nose * 300, vessel.altitude)`，
  把合力拆成「沿来流方向 = 阻力」和「剩余分量 = 升力」

文件：`src/MjStageSource.cs`、`src/FarAeroProbe.cs`、`src/StageAeroWindow.cs`

## 大气模型（v0.3，仅数据 + 读取器）

上升段轨迹计算只用 0–60 km 的密度，所以不走任何运行时 API，直接把 RSS 地球大气拟合成 6 段指数模型，数据单独放在：

```
GameData/AscentPlanner/Atmosphere/RSS_Earth.cfg      ← 改数值不用重新编译
src/AtmosphereModel.cs                            ← 只负责读 cfg + 算密度
```

模型：`rho(h) = density * exp(-(h - alt) / scaleHeight)`

| 段 | 高度范围 | 段首密度 (kg/m³) | H (m) | 段内最大误差 |
|---|---|---|---|---|
| 1 | 0–11 km | 1.2495 | 9114.5 | 2.2% |
| 2 | 11–20 km | 3.6617e-1 | 6491.7 | 5.1% |
| 3 | 20–32 km | 9.2031e-2 | 6270.0 | 2.1% |
| 4 | 32–47 km | 1.3529e-2 | 6958.0 | 3.8% |
| 5 | 47–53 km | 1.5722e-3 | 8020.1 | 0.9% |
| 6 | 53–120 km | 7.4323e-4 | 6500.0 | 38%（0–60 km 内约 21%） |

用法：

```csharp
AtmosphereModel atm = AtmosphereModel.LoadDefault();
double rho = atm.Density(vessel.altitude);   // kg/m^3
```

## 弹道方程（v0.3）

| 文件 | 内容 |
|---|---|
| `src/AscentDynamics.cs` | 状态量 `AscentState`、常数 `AscentInputs`（含 MJ 一次性捕获）、导数 `Derivatives(t, y, alpha, p, dy)` |
| `src/AscentAero.cs` | `IAeroProvider`（FAR / 空实现）+ `IAtmosphere`（KSP 真实大气 / 分段模型） |
| `src/AscentSolver.cs` | 自带定步长 RK4（不依赖第三方库），把方程积分成高度-速度-时间曲线 |

方程（SI，角度弧度；α 抬头为正）：

```
dh/dt     = V·sin(theta)
dx/dt     = V·cos(theta)
dV/dt     = (T/m)·cos(alpha) - D - g·sin(theta)
dtheta/dt = (L + (T/m)·sin(alpha) - g·cos(theta)) / V     // |V| < 1e-6 时取 0
dm/dt     = -mdot                                         // t >= 燃烧时间后 mdot = 0
```

- 推力沿**体轴**，所以按攻角分解成 `T·cosα`（沿速度）和 `T·sinα`（垂直速度）两项
- 升力符号 = `sign(alpha)`（α>0 抬头为正），由 `FarAeroProvider` 保证
- `T` 随**气压**在真空/海平面之间插值：`T(h) = T_vac - (T_vac - T_sl)·p(h)/p0`（拿不到气压时退回密度比）
- 密度默认取 KSP 真实大气（`GetPressure/GetTemperature/GetDensity`），与 FAR 内部用的完全一致；
  无大气时回退到 `AtmosphereModel` 分段模型
- 秒耗量优先取 `(m0-m1)/t_burn`，缺失时退回 `T/(Isp·g0)`
- 气动不缓存：静态计算，允许慢

**MJ 只读一次**：`AscentInputs.TryCapture(vessel, aero, alpha)` 在积分开始前调 `MjStageSource` 读分级表，
之后 RHS 只读 `AscentInputs` 的普通字段，几千次调用都不会再碰 MechJebCore。

数学库：**不依赖任何第三方库**（KSP 1.12 没有 System.Numerics / System.Runtime.Serialization，MathNet 会加载失败，RK4 已自带）。

## 弹道窗口（v0.4）

按 **F7** 或点工具栏图标打开。窗口只有：

- 三个输入：`α_m`（度，默认 5）、`k`（默认 0.3）、`转向开始时间`（秒，默认 0）
- 一个「计算弹道」按钮

按下后：从 MJ 读一次分级 → 构造攻角程序 → 分帧 RK4 积分到本分级关机（每帧约 25 ms，
所以界面不卡）→ 显示关机时刻的高度、水平距离、速度、速度倾角（角度制）。

攻角程序（`src/AscentProfiles.cs`）：

`
alpha(t) = 0                                        , t < t0
alpha(t) = 4 * alpha_m * e^(-k*u) * (e^(-k*u) - 1)  , t >= t0,  u = t - t0
`

峰值出现在 `u = ln2/k`（k=0.3 时约 2.3 s），峰值为 `-alpha_m`（即 |α| 的最大值就是 α_m）；之后迅速回零，
剩下的转向由重力自然完成（`dtheta/dt = -g*cos(theta)/V` 项）。
## 两级（助推器 + 芯级）

窗口里的「包含第二级」勾选框（默认关闭）：

- 关闭：只取第一个 Δv > 100 m/s 的分级，和以前一样
- 打开：取前两个合格分级，分段积分
  1. 第一级（助推器 + 芯级同时点火）：用这一级的推力/秒耗量积分到该级燃烧结束
  2. 级间分离：质量从第一级结束质量**跳到**第二级的点火质量（丢掉助推器）
  3. 第二级（芯级）：时间接着走，推力用**它自己的**海平面/真空推力按当前气压插值
  4. 第二级的气动力整体 ×0.7（`AscentPlan.SecondStageAeroScale`）——FAR 只能按起飞构型算，
     用它粗略代替丢掉助推器后的阻力/升力下降
  5. 结果里多一行「助推器分离 t=.. h=.. x=.. v=.. θ=..」

另外窗口有个「转向轴用偏航」勾选框：默认绕机体 `right` 轴（俯仰）；双助推器若在
助推器连线所在平面内转向，勾上它改成绕 `forward` 轴（偏航/侧滑），FAR 会给出完全不同的气动力。

实测逻辑在 `src/AscentPlan.cs`（收集 1~2 级）和 `src/TrajectoryWindow.cs`（分段推进），
无 UI 的等价实现是 `AscentSolver.SolvePlan(plan, stepsPerSecond)`。

### 级内时间：`StageStartTimeS`（v0.5.6）

积分只有一条 t 轴，第二级的 t 从第一级关机处**接着往下走**。所以"发动机还在不在烧"必须用级内时间：

```csharp
bool burning = p.IsBurning(t);        // (t − StageStartTimeS) ∈ [0, BurnTimeS)
```

旧代码写的是 `t < p.BurnTimeS`，两级时第二级的 `t`（例如 96 s）早就大于它自己的 `BurnTimeS`（例如 60 s），
于是整段推力恒为 0 —— 表现为"第一级正常、第二级一条直线往下掉"。

`StageStartTimeS` 由调用方在每一级开始积分前写入（`TrajectoryWindow.SolveRoutine` 和
`AscentSolver.SolvePlan` 各一处），单级时保持 0，行为与以前一致。
`BurnFraction(t)` 也一并改成级内口径。

## 海平面推力：MJ 的 atmo 段配对（v0.5.3 → v0.5.5）

**MJ 确实有这个数**：`MechJebModuleStageStats.AtmoStats`（`List<FuelStats>`，单位 kN），
由第二次燃油流仿真算出来 —— `MechJebModuleStageStats.RunSimulation()` 里
`_vesselManagerAtmo.SetConditions(atmDensity, staticPressureKpa * KpaToAtmospheres, mach)`，
配合 `LiveSLT = false, AltSLT = 0` 就是海平面静态条件。

它的推力模型是原版 `ModuleEngines` 那套（`MechJebLib/.../SimModuleEngines.cs`）：

```
ISP  = atmosphereCurve.Evaluate(气压[atm])
ṁ    = maxFuelFlow（缺失时用 maxThrust / (Isp(0)·g0) 反推）
T    = ṁ · ISP · g0
```

`SimVesselBuilder.cs` 把 KSP 模块的 `maxFuelFlow / maxThrust / atmosphereCurve` 原样抄过来，
对 RealFuels 的发动机只额外读一个 `effectiveSpoolUpTime`。**对原版发动机这是精确的**；
对 `ModuleEnginesRF`（SolverEngines，推力由喷管解算器 `T = ṁ·v_e + (p_e − p_a)·A_e` 现算）
则只是曲线上的近似值，如果哪天遇到这类发动机对不上，看 `# 交叉核对:` 那行即可。

**这次真正的坑不在 MJ**：它按段给出 `AtmoStats`，同一级可能被拆成好几段，我们旧代码取错了段。
证据（同一枚火箭，两次运行）：

| | 旧代码读到 | 修好配对后 | 反推 Isp |
| --- | --- | --- | --- |
| 真空 | 1872.64 kN / 272.1 s | 1872.64 kN | 272 s |
| 海平面 | 1156.90 kN（错段） | **1570.72 kN** | 1570.72/(701.78·9.80665) = 228 s，TWR 1.32 ✓ |

旧值 1156.9 kN 让 121.3 t 的火箭推重比只有 0.97，积分第 1 步 `vdot = −0.26 m/s²`，火箭往下沉。

### 真正的原因：atmo 段配错了（v0.5.5 定案）

MJ 的 `AtmoStats` / `VacStats` 是"按段"列的，同一个 KSP 级**可能被拆成好几段**
（`FuelFlowSimulation.SimulateStage` 里 `|ThrustMagnitude - currentThrust| > 1e-12` 就 `FinishSegment`）。
旧代码的配对是"KSPStage 相同就取第一条"，于是拿到了同级里的**另一段** —— 1156.90 kN 就是这么来的
（0.618×真空，反推 168 s 的 Isp，根本不合理）。

修法只有一行：`MjStageSource` 里改成 **KSPStage 相同 + `StartMass` 最接近**。修完之后：

```
# 1 6 121276.2 53886.7 96.03 272.10 1872.640 1570.719 1570.719 1.3189 1.5724 ...
```

`thrust_sl_kN` 和 `mj_sl_kN` 都是 **1570.719 kN**，`twr_sl = 1.3189`，
和 MJ 窗口里的海平面推重比、以及实际飞行对得上。这也说明 **MJ 本体没问题**，
原版发动机（`atmosphereCurve` 模型）用它的值就对。

顺带解释那一列推重比是怎么来的（`MechJebLib/FuelFlowSimulation/FuelStats.cs:35`）：

```csharp
public double StartTWR(double geeASL) => StartMass > 0 ? Thrust / (9.80665 * geeASL * StartMass) : 0;
```

窗口显示走 `MechJebStageStatsHelper._atmoStartTWR(index, geeASL)` → `stats.AtmoStats[index].StartTWR(geeASL)`，
`geeASL` 取当前天体（RSS 地球是 **1.001**，不是 1，别硬编码 9.8）。

所以"用推重比反推"和"直接用 `AtmoStats.Thrust`"是**同一个数**（只是把除法倒过来）：

```
T_sl[N] = TWR_asl · 9.80665 · geeASL · m0[kg]
```

v0.5.5 起取值回到 MJ 的 `AtmoStats.Thrust`（`AscentPlan.ApplySeaLevelThrust()`），
反推只保留作**自检**：两者差 > 2% 就写进 `sl_source`，MJ 没给推力时才拿它顶上。

### 交叉核对：`src/EngineThrustProbe.cs`（只报警，不覆盖）

还会顺带问一遍飞行器上的发动机模块作为第二重校验（不参与计算）：

1. 遍历 `part.inverseStage >= 级号` 的零件（= 到这一级为止已点火的发动机）；
2. 每台发动机找它的解算器 `GetThrust(气压)`：直接挂在模块上的（`ModuleEnginesSolver`），
   或挂在 `engineSolver` 字段上的（SolverEngines 的真实形态）；
3. 用 p=0 和 p=p0 两个点各算一次，**只取比值**，绝对单位怎么变都不怕；
4. 参数单位不猜：先按 kPa 传，比值不在 `(0.02, 1.05]` 就改按 atm 再试一遍
   （把 1 atm 当 101 atm 传进去会得到负推力，正好被这条规则挡掉）；
5. 没有解算器（原版发动机/其它插件）→ 退回 `atmosphereCurve` 的 `Isp(1atm)/Isp(0)`，这对原版是精确的。

结果写进 `AscentInputs.SlCrossCheck`，与采用值差 15% 以上就在窗口/日志/CSV 里标"不一致"。
实测那枚火箭：解算器不可用 → 走 Isp 比，得 1567.3 kN，和 MJ 的 1570.7 kN 差 0.2%，一致。

窗口里现在是这样：

```
推力 KSP#6: 真空 1872.6 kN / 海平面 1570.7 kN（MJ 海平面推重比 1.32）
起飞推重比 1.32
来源: MJ AtmoStats.Thrust；推重比 1.319 反推 1570.7 kN 一致
交叉核对: 一致：发动机解算器 1567.3 kN（3 台发动机，全部用 atmosphereCurve 的 Isp 比）
```

调试 CSV 的分级表增加了 `mj_sl_kN`、`twr_sl`、`twr_vac`、`sl_source`，外加一行 `# 交叉核对: ...`。

仿真侧的变化只有一处：`AscentInputs.ThrustAt(h)` 还是按气压在 `T_sl` 和 `T_vac` 之间线性插值。

## 绘图窗口（v0.6）

主窗口底部多了「绘制弹道曲线」按钮，或者直接按 **F8**。新窗口画的是**最近一次计算**的弹道，
每次重新计算后自动刷新（按结果包引用判断，不用手动点）。

### 在 IMGUI 窗口里画线，三条路都可行

| 做法 | 谁在用 | 优点 | 坑 |
| --- | --- | --- | --- |
| `GUI.DrawTexture` + `GUIUtility.RotateAroundPivot` | MechJeb 自己的曲线（`Drawing.DrawLine`，见 `MechJebModuleFlightRecorderGraph` / `MechJebModuleAscentClassicPathMenu`） | 不用自己光栅化，改个颜色就是 `GUI.color` | 每段一个 draw call；一条 2000 点的曲线就是 2000 次矩阵压栈；抗锯齿得贴一张预生成的 AA 贴图 |
| `GL.Begin(GL.LINES)` + `GL.LoadPixelMatrix()` | MJ 的 `GLUtils.DrawPath`（画的是**地图/世界坐标**里的轨道线，不是窗口内） | 一次 Begin/End 画完整条线，最省 draw call | 只在 `EventType.Repaint` 生效；y 轴原点在左下（要翻）；必须 `GL.PushMatrix/PopMatrix` + `material.SetPass(0)`，异常一漏就把 GL 状态带歪；和 `GUILayout` 的裁剪/滚动区不兼容 |
| **自绘像素缓冲 + 一次 `GUI.DrawTexture`** | `PlotBuffer` + `PlotCanvas`（本工程） | 一个 draw call 出整张图；线宽/虚线/端点/标记/抗锯齿全自己说了算；纯 C#，能脱离 KSP 单测 | 需要自己写光栅化（~200 行）；改数据要重建纹理（`SetPixels32 + Apply`） |

选了第三条：航点几百到几千个时最稳，而且颜色/标记想要什么样就什么样 —— 光栅化那部分是纯 C#，
harness 里能直接把同一份代码渲染成 PNG 看效果，不用进游戏反复试。

### 能改什么

| 控件 | 选项 |
| --- | --- |
| 曲线 | 高度-距离 / 高度-时间 / 速度-时间 / 倾角-时间 |
| 颜色 | 白 / 黄 / 青 / 粉（`LineColors`，加一种就是加一行） |
| 粗细 | 细 1.3 / 中 2.0 / 粗 3.0 px |
| 显示 | 虚线、网格、标记、图例 四个开关 |

标记：起点 = 绿方块，级间分离 = 橙叉，关机 = 红圆点。刻度和图例文字用 `GUI.Label` 叠在贴图上
（`fontSize = 10`），所以字大小跟着游戏 UI 缩放走，比把文字点阵化进纹理清楚。

### 实现要点

- 采样：`TrajectoryWindow.SAMPLE_EVERY = 10`（每 0.1 s 一步 → **1 s 一个点**），末点补一次；
  一段 3 分钟的上升段约 200 点，`TrajectoryRun` 里还存了分离/关机时刻。
- 坐标：`PlotCanvas` 负责数据→像素（y 向下，和 `PlotBuffer` 一致），刻度用 1/2/5×10ⁿ 规整，
  范围自动加 3% 留白，超界线段直接跳过（不会画到边框外）。
- 上传：`PlotBuffer` 第 0 行在上，Unity 纹理第 0 行在下，`Upload()` 里翻一次并存进复用的
  `Color32[]`，再 `SetPixels32 + Apply(false)`；尺寸没变就不重建纹理。
- 重绘：只在 `EventType.Repaint` 里做，并用 `(曲线|颜色|粗细|开关|宽高)` 拼的 key 判断要不要重画，
  静止时零开销。
- 抗锯齿：`PlotBuffer.Line` 每 0.45 px 盖一个半径 = 线宽/2 的圆点，端点自带圆头。

### 离线预览

harness 里用同一份 `PlotBuffer`/`PlotCanvas` 把一次上升段（t0=10 s 的重力转弯，关机 79 km / 2935 m/s）
渲染成 PNG：

```powershell
cd D:\mjbuild\harness; dotnet run
# → bin\Debug\net10.0\out\plot_preview.png
```

左：高度-水平距离；右：速度-时间。绿方块=起点，红点=关机（真正的窗口里还会多文字刻度、
图例和分离叉）。

## 调试输出（v0.5.2）

窗口里勾上「输出调试文件（每步一行）」（默认勾选），每算一次弹道就生成一个 CSV：

```
<KSP 根目录>/GameData/AscentPlanner/TrajectoryDebug/trajectory_yyyyMMdd_HHmmss.csv
```

UTF-8 **带 BOM**，Excel 双击打开中文表头不乱码。文件结构：

1. `#` 开头的注释行：本次参数（α_m / k / 转向开始 / 转向轴 / 级数）、攻角公式、步长、分级数据（来自 MJ，含点火/关机质量、燃烧时间、Isp、真空推力、实际用的海平面推力 `thrust_sl_kN`、MJ 原值 `mj_sl_kN`、秒耗量、气动缩放、`sl_source`）
2. 一行表头
3. 每一步一行（步长 0.1 s，120 s 一级约 1200 行），最后一行是关机时刻

| 列 | 含义 | 单位 |
| --- | --- | --- |
| `step` | 第几步 | — |
| `stage` / `ksp_stage` | 第几级 / MJ 给的 KSP 级号 | — |
| `time_s` | 时刻 | s |
| `h_m` `h_km` | 高度 | m / km |
| `x_m` | 水平距离 | m |
| `v_ms` | 速度 | m/s |
| `theta_deg` | 速度倾角 | ° |
| `mass_kg` | 质量 | kg |
| `alpha_deg` | 攻角 | ° |
| `thrust_N` `drag_N` `lift_N` | 推力 / 阻力 / 升力 | N |
| `q_Pa` | 动压 0.5ρV² | Pa |
| `rho_kg_m3` `p_kPa` | 密度 / 气压 | kg/m³ / kPa |
| `a_thrust` `a_drag` `a_lift` | T/m、D/m、L/m | m/s² |
| `vdot` `thetadot_deg_s` | dV/dt、dθ/dt | m/s²、°/s |
| `mdot_kg_s` | 秒耗量 | kg/s |
| `burning` | 1 = 发动机工作（最后一行是 -1） | — |

**读表要点**：`h/x/v/theta/mass` 和中间量都取**本步起点**（RK4 的 k1），所以一行内所有数字严格同一时刻，
可以直接和游戏遥测对齐比较。

实现：`src/TrajectoryDebugLog.cs`（写盘）+ `AscentStepDetail`（`AscentDynamics.cs`，RHS 在 k1 时填一次，
`Detail == null` 时整段跳过，不影响积分速度）+ `TrajectoryWindow.cs`（每步一行、每帧 flush，
游戏崩了也不会丢整份文件）。写文件失败只在窗口里提示，不影响弹道计算。

### 离线自测（不启动 KSP）

`D:\mjbuild\harness` 是一个 console 工程，直接 `<Compile Include>` 引用 `AscentDynamics.cs` /
`AscentSolver.cs` / `AscentProfiles.cs` / `TrajectoryDebugLog.cs`，用替身类型顶掉 KSP/FAR 的
`Vessel` / `CelestialBody` / `KSPUtil`，用指数大气 + `q*CdA` 假气动跑完整积分：

```powershell
cd D:\mjbuild\harness; dotnet run
```

它会校验 CSV 列数一致、打印前 4 行/末 2 行和峰值量（`q`、`drag`、`|alpha|`）。

## 下一步可以加的东西

- **部件（Part）**：`GameData/AscentPlanner/Parts/*.cfg` + `PART { MODULE { name = ... } }`，模块类继承 `PartModule`
- **本地化**：`Localization/en-us.cfg` + `zh-cn.cfg`，代码里用 `Localizer.Format("#MyFirstMod_title")`
- **设置持久化升级**：把 `ConfigNode` 换成 `KSP.IO.PluginConfiguration`，或挂到 `HighLogic.CurrentGame` 上按存档存
- **Stock 皮肤**：`DisplayModule` 现在用 `GUILayout.Window` 默认皮肤，就是游戏全局皮肤，视觉上和 MJ 一致
- **CKAN**：补 `AscentPlanner.version` 的 URL/DOWNLOAD，打成 zip 即可
