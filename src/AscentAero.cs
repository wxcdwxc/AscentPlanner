using System;
using FerramAerospaceResearch;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 气动力来源：给定高度、速度、攻角，返回气动力（N）。
    /// 不做缓存 —— 这套东西只在发射前静态算一次，算得慢一点没关系。
    /// </summary>
    public interface IAeroProvider
    {
        bool   IsAvailable { get; }
        string Status { get; }

        /// <param name="dragN">阻力（沿来流反方向），N，正值</param>
        /// <param name="liftN">升力，N，符号约定：与攻角同号（alpha &gt; 0 升力为正）</param>
        void Evaluate(double altitude, double speed, double alphaRad, out double dragN, out double liftN);
    }

    /// <summary>大气来源：密度用于气动一致性检查，压力用于推力插值</summary>
    public interface IAtmosphere
    {
        string Status { get; }

        /// <summary>能不能给出压力；不能的话推力退回用密度插值</summary>
        bool HasPressure { get; }

        double Density(double altitude);   // kg/m^3
        double Pressure(double altitude);  // kPa，取不到时返回 NaN
    }

    /// <summary>
    /// KSP 真实大气：GetPressure → GetTemperature → GetDensity。
    /// 这正是 FAR 的 FARVesselAero.SimulateAeroProperties 内部用的同一套调用，
    /// 所以这里算出来的密度和 FAR 算气动力时用的密度一致（同一 body、同一高度）。
    /// 压力则是 KSP 自己的气压曲线，直接拿来插值推力。
    /// </summary>
    public sealed class KspAtmosphere : IAtmosphere
    {
        private readonly CelestialBody _body;

        public KspAtmosphere(CelestialBody body)
        {
            _body = body;
        }

        public string Status =>
            _body == null ? "无星球" : $"{_body.bodyName}（KSP 真实大气）";

        public bool HasPressure => _body != null && _body.atmosphere;

        public double Pressure(double altitude)
        {
            if (!HasPressure) return double.NaN;
            return _body.GetPressure(altitude);                    // kPa
        }

        public double Density(double altitude)
        {
            if (!HasPressure) return 0.0;

            double pressure    = _body.GetPressure(altitude);      // kPa
            double temperature = _body.GetTemperature(altitude);   // K

            if (pressure <= 0 || temperature <= 0) return 0.0;

            return _body.GetDensity(pressure, temperature);        // kg/m^3
        }
    }

    /// <summary>备选：用我们自己的分段指数模型（AtmosphereModel）算密度；它没有压力数据</summary>
    public sealed class TableAtmosphere : IAtmosphere
    {
        private readonly AtmosphereModel _model;

        public TableAtmosphere(AtmosphereModel model)
        {
            _model = model;
        }

        public string Status => _model != null && _model.IsValid
            ? $"分段模型 {_model.Name}"
            : "分段模型不可用";

        public bool HasPressure => false;

        public double Pressure(double altitude) => double.NaN;

        public double Density(double altitude) => _model != null ? _model.Density(altitude) : 0.0;
    }

    /// <summary>
    /// FAR 实现：FARAPI.CalculateVesselAeroForces。
    ///
    /// 约定：
    ///  - 来流绕机体某根横轴旋转 alpha，alpha = 0 时沿船体纵轴（vessel.transform.up）；
    ///  - 旋转轴可选：默认 right（俯仰，抬头为正），UseYawAxis = true 时用 forward（偏航/侧滑）；
    ///  - 阻力 = -dot(F, v̂)；升力 = sign(alpha) × |F - dot(F,v̂)·v̂|（符号跟攻角走）；
    ///  - 无缓存，每次调用都真算（发射前静态计算，允许慢）。
    /// </summary>
    public sealed class FarAeroProvider : IAeroProvider
    {
        private readonly Vessel _vessel;

        /// <summary>
        /// false（默认）：绕 transform.right 旋转 —— 机体俯仰面内的攻角；
        /// true：绕 transform.forward 旋转 —— 偏航/侧滑，用于"双助推器、转向平面与助推器连线平行"的情况。
        /// 轴对称火箭两者等价。
        /// </summary>
        public bool UseYawAxis;

        public FarAeroProvider(Vessel vessel, bool useYawAxis = false)
        {
            _vessel     = vessel;
            UseYawAxis  = useYawAxis;
        }

        public bool IsAvailable =>
            _vessel != null && _vessel.loaded && FARAPI.VesselVoxelizationCompletedAndValid(_vessel);

        public string Status => IsAvailable ? "FAR OK" : "FAR 不可用（未体素化或没有飞行器）";

        public void Evaluate(double altitude, double speed, double alphaRad, out double dragN, out double liftN)
        {
            dragN = 0.0;
            liftN = 0.0;

            if (!IsAvailable) return;
            if (speed < 1e-3 || double.IsNaN(speed)) return;   // 静止时没有气动力

            Transform tr   = _vessel.transform;
            Vector3   nose = tr.up;                              // 船体纵轴
            Vector3   axis = UseYawAxis ? tr.forward : tr.right;  // 旋转轴

            Vector3 velWorld = Quaternion.AngleAxis((float)(alphaRad * Mathf.Rad2Deg), axis) * nose * (float)speed;

            FARAPI.CalculateVesselAeroForces(_vessel, out Vector3 force, out Vector3 torque, velWorld, (float)altitude);

            Vector3 vHat  = velWorld.normalized;
            double  along = Vector3.Dot(force, vHat);          // 沿来流的分量（阻力为负）
            Vector3 perp  = force - (float)along * vHat;       // 垂直分量

            dragN = -along * 1000.0;                            // kN → N
            liftN = Math.Sign(alphaRad) * perp.magnitude * 1000.0;
        }
    }

    /// <summary>没有 FAR 时：气动力恒为 0，弹道退化成真空弹道</summary>
    public sealed class NullAeroProvider : IAeroProvider
    {
        public bool   IsAvailable => false;
        public string Status => "未使用气动（FAR 不可用或已关闭）";

        public void Evaluate(double altitude, double speed, double alphaRad, out double dragN, out double liftN)
        {
            dragN = 0.0;
            liftN = 0.0;
        }
    }
}
