# AscentPlanner

KSP 上升段弹道规划插件：在地面上算出一条二维上升弹道，把「速度倾角 + 攻角」合成俯仰角剖面，飞行时按这个剖面控制姿态；同时把真实飞行轨迹叠在参考曲线上做对比。

依赖 **MechJeb2**（读取分级数据、借用姿态控制器）和 **FerramAerospaceResearch**（气动）。

**在此处提供一个MJ的PVG修改版本，可搭配使用：[wxcdwxc/MechJeb2/blob/master/ASCENTPLANNER.md](https://github.com/wxcdwxc/MechJeb2/blob/master/ASCENTPLANNER.md)**

## 功能

**弹道计算**（F7）

- 从 MechJeb2 的分级数据取点火质量、关机质量、燃烧时间、比冲、真空/海平面推力；算完显示真空/海平面推力和起飞推重比，便于先判断这份数据是否合理
- 定步长 RK4 积分（0.1 s 一步），协程分帧执行，计算时界面不卡
- 支持单级，也支持两级（助推器 → 芯级）：第一级烧完按分离处理，质量跳到芯级点火质量继续积
- 结果给关机时刻的高度、水平距离、速度、速度倾角；两级时另给分离时刻的同组数据

**曲线窗口**（F8）

- 四种曲线：高度-水平距离、倾角-时间、动压-时间、攻角-时间
- 颜色、线宽、虚线、网格、标记、图例都可调
- 标记：起点、级间分离、最大动压（Max-Q）、关机

**飞行跟随**

**该功能已弃用，转由MJ实现：[wxcdwxc/MechJeb2/blob/master/ASCENTPLANNER.md](https://github.com/wxcdwxc/MechJeb2/blob/master/ASCENTPLANNER.md)**

- 按算出来的俯仰角剖面控制姿态，姿态环由 MechJeb2 提供
- 分三段：竖直段 pitch 固定 90°、heading 90°；之后 pitch 跟剖面、heading 仍 90°；第二段转向开始后 heading 改为跟随速度方位
- 到达预定飞行时间自动停止，交还姿态通道；只占用姿态，不发油门和分级指令

**真实轨迹**

- 起飞后每 0.1 s 记录高度、水平距离、速度、速度倾角、攻角、动压
- 用另一种颜色叠加在参考曲线上，边飞边画，到上升段结束自动停止
- 勾选「输出调试文件」时同时写一份 CSV，可与仿真的逐步数据按时间对齐

## 原理

### 运动方程

状态量：高度 h、水平距离 x、速度 v、速度倾角 θ、质量 m。

```
dh/dt = v·sinθ
dx/dt = v·cosθ
dv/dt = (T/m)·cosα − D − g·sinθ
dθ/dt = (L + (T/m)·sinα + (v²/r − g)·cosθ) / v        r = h + R
dm/dt = −ṁ
```

- α 是攻角（体轴相对速度矢量，抬头为正），推力沿体轴分解成沿速度的 `T·cosα` 和垂直速度的 `T·sinα`
- 升力 L 的符号与 α 同号
- 推力 T 按当地气压在海平面推力与真空推力之间线性插值
- `v²/r` 是地球曲率带来的离心项；天体半径 R 在初始化时随分级数据一起传入，积分过程中只读常数
- g 取常数，不做高度衰减

### 攻角程序

两段转向叠加：

```
f1(t) = 4·α_m·e^(−k·u)·(e^(−k·u) − 1)      u = t − t0      （t ≥ t0，否则 0）
f2(t) = α_m2·(cos(2π·(t − t_start)/T) − 1)/2                T = t_end − t_start（区间外 0）
α(t)  = f1(t) + f2(t)
```

f1 从 0 平滑压头再回中，峰值正好是 −α_m；f2 是一次完整的余弦压头-回中，峰值 −α_m2。

飞行跟随用的俯仰角剖面由「俯仰角 = 速度倾角 θ + 攻角 α」逐 0.1 s 生成，t 从起飞算起。

### 大气与气动

- 飞行中直接用 KSP 的真实大气（`GetPressure / GetTemperature / GetDensity`），与 FAR 内部用的完全一致
- 无大气天体退回分段指数模型，数据在 `GameData/AscentPlanner/Atmosphere/RSS_Earth.cfg`（6 段，覆盖 0–120 km）
- 气动系数从 FAR 取：把来流方向在俯仰面内旋转当前攻角，调一次 `FARAPI.CalculateVesselAeroForces`，再把合力分解成沿速度的阻力和垂直速度的升力；可切换成绕偏航轴旋转（双助推器构型）
- 第二级的气动力整体乘 0.7，近似助推器分离后的外形变化

### 分级数据与海平面推力

- MechJeb2 的 `StageStats` 同时给出真空和大气两份统计；同一级可能被拆成多段，所以按 `KSPStage + 初始质量最接近` 配对取段
- 采用的海平面推力与「海平面推重比」互为自检：`T_sl = TWR·g0·GeeASL·m0`，两者差超过 2% 会在日志和 CSV 里标注
- 另外直接向发动机模块要一次推力（有喷管解算器用解算器，原版发动机用 `atmosphereCurve` 的 Isp 比）做第二重核对，只报警不覆盖

### 姿态控制

目标方向向量（heading 90° = 正东）：

```
hdgVec = sin(heading)·east + cos(heading)·north
dir    = sin(pitch)·up    + cos(pitch)·hdgVec
```

交给 MechJeb2 的姿态控制器：`attitudeTo(dir, AttitudeReference.INERTIAL_COT, 本模块)` 加三轴开关。力矩分配、作动器饱和、推力轴偏移补偿都由 MJ 负责，插件本身不写控制律。

### 时间基准

- 不使用 `vessel.launchTime` 换算的飞行时间（它可能落后于真实点火时刻）
- 用「上升段总时间 − 剩余燃烧时间」得到模型时间：剩余时间来自 MJ 的 `StageStats`，把当前级及后续级的 `DeltaTime` 累加（按级号过滤，排除上面级）
- 该数据 10 Hz 刷新，两次刷新之间用帧时间线性外推，所以每帧都有平滑的 t，燃料烧掉多少就对应多少模型时间

### 曲线绘制

自绘 RGBA 像素缓冲（`PlotBuffer` 光栅化 + `PlotCanvas` 做坐标映射、1/2/5×10ⁿ 刻度、网格、折线、标记），每次重绘只调一次 `GUI.DrawTexture`。刻度和图例文字用 `GUI.Label` 叠在图上，跟随游戏 UI 缩放。数据或样式变化时才重建纹理。

### 飞行实例
<img width="636" height="497" alt="屏幕截图 2026-11-26 220728" src="https://github.com/user-attachments/assets/2df7ddcb-edaf-4c9e-bf8c-65e99b173f6a" />
<img width="641" height="496" alt="屏幕截图 2026-11-26 220737" src="https://github.com/user-attachments/assets/7c427998-3cde-4f46-9b47-782b1502c505" />
<img width="641" height="497" alt="屏幕截图 2026-11-26 220743" src="https://github.com/user-attachments/assets/d6760c14-7e79-4117-aeff-a1ba4cadd693" />
<img width="641" height="502" alt="屏幕截图 2026-11-26 220749" src="https://github.com/user-attachments/assets/14a03675-c6d6-4aee-a4e6-7c143a3400d0" />


## 目录结构

```
AscentPlanner/
├─ AscentPlanner.csproj         老式（非 SDK 风格）net48 工程
├─ build.ps1                    编译（不需要 Visual Studio）
├─ deploy.ps1                   拷进 KSP 的 GameData
├─ src/
│  ├─ AscentDynamics.cs         状态量、常数、导数（含离心项）
│  ├─ AscentSolver.cs           定步长 RK4
│  ├─ AscentProfiles.cs         两段攻角程序
│  ├─ AscentPlan.cs             分级收集、海平面推力
│  ├─ AscentAero.cs             气动 / 大气接口（FAR 探针）
│  ├─ EngineThrustProbe.cs      发动机推力交叉核对
│  ├─ MjStageSource.cs          MechJeb2 分级数据
│  ├─ AscentFollower.cs         飞行跟随（借 MJ 姿态控制）
│  ├─ FlightRecorder.cs         真实轨迹记录
│  ├─ TrajectoryRun.cs          一次计算的结果包
│  ├─ TrajectoryWindow.cs       弹道计算窗口（F7）
│  ├─ TrajectoryPlotWindow.cs   曲线窗口（F8）
│  ├─ Plot/PlotBuffer.cs        RGBA 像素光栅化
│  ├─ Plot/PlotCanvas.cs        坐标映射 / 网格 / 折线 / 标记
│  ├─ TrajectoryDebugLog.cs     仿真逐步 CSV
│  ├─ AtmosphereModel.cs        分段大气读取
│  ├─ DisplayModule.cs          MJ 风格窗口基类
│  ├─ GuiUtils.cs / EditableDouble.cs
│  ├─ MyFirstModAddon.cs        入口：工具栏按钮 / F7 / F8 / 设置存取
│  ├─ AssemblyInfo.cs
│  └─ MainWindow.cs / SettingsWindow.cs / StageAeroWindow.cs / FarAeroProbe.cs
│                               早期实验窗口，未接入当前 UI
└─ GameData/AscentPlanner/
   ├─ Plugins/AscentPlanner.dll
   ├─ Atmosphere/RSS_Earth.cfg
   ├─ Icons/icon.png
   └─ AscentPlanner.version
```

## 编译

需要 .NET SDK（`dotnet msbuild`）和 .NET Framework 4.8 的引用程序集，不需要 Visual Studio：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

脚本里两个可覆盖的参数：

- `KspManaged`：KSP 的 `KSP_x64_Data\Managed` 目录，提供 `Assembly-CSharp.dll`、`UnityEngine.*`、`MechJeb2.dll`、`FerramAerospaceResearch.dll`
- `TargetFrameworkRootPath`：net48 引用程序集所在目录

产物是 `bin\Release\AscentPlanner.dll`，同时复制到 `GameData\AscentPlanner\Plugins\`。

## 部署

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy.ps1
```

把 `GameData\AscentPlanner` 整个目录镜像进 KSP（`-Ksp` 参数指定安装路径），保留 `Plugins\PluginData\`（窗口设置、参数预设、弹道文件、调试 CSV）。KSP 正在运行时脚本会拒绝执行；改完 DLL 需要重启游戏才会重新加载。

## 使用

1. 装好 MechJeb2 与 FAR，飞行器上要有 MechJeb 部件（姿态控制器由它提供）
2. 进飞行场景，F7 打开弹道窗口，设好转向参数，点「计算弹道」
3. F8 打开曲线窗口看参考弹道；起飞后真实轨迹会以另一种颜色叠加进来
4. 勾上「按俯仰角剖面跟随」，正常点火起飞，插件接管姿态直到预定飞行时间
5. 需要事后分析时勾选「输出调试文件」，仿真与实飞数据分别写到 `GameData/AscentPlanner/Plugins/PluginData/TrajectoryDebug/` 下的 CSV

## 许可

MIT，见 [LICENSE](LICENSE)。
