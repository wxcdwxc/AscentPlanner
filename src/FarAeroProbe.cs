using System.Linq;
using FerramAerospaceResearch;
using UnityEngine;

namespace MyFirstMod
{
    public struct AeroProbeResult
    {
        public float  Speed;        // m/s
        public float  Altitude;     // m
        public double Mach;
        public double Density;      // kg/m³
        public double DynPressure;  // kPa
        public double ForceMag;     // kN
        public double Drag;         // kN，沿来流反方向的分量
        public double Lift;         // kN，其余分量的模
    }

    /// <summary>
    /// FAR 桥：调用 FARAPI.CalculateVesselAeroForces 在"当前高度 / 指定速度 / 迎角 0"下取气动力，
    /// 再拆成阻力（沿来流方向）和升力（剩余分量）。
    ///
    /// 迎角 0 的基准是机体纵轴：用 vessel.ReferenceTransform.up（火箭的机头方向）。
    /// 若发现数值不合理，先用 vessel.srf_velocity 传进去自检一次。
    /// </summary>
    public static class FarAeroProbe
    {
        public static bool Installed =>
            AssemblyLoader.loadedAssemblies.Any(a => a.name == "FerramAerospaceResearch");

        public static bool TryCompute(Vessel vessel, float speed, out AeroProbeResult result, out string message)
        {
            result  = default;
            message = string.Empty;

            if (vessel == null)
            {
                message = "没有飞行器";
                return false;
            }

            if (!FARAPI.VesselVoxelizationCompletedAndValid(vessel))
            {
                message = "FAR 体素化未完成或已失效，等一两秒";
                return false;
            }

            // 机体纵轴（MJ 的 VesselState.forward 也是 vessel.transform.up），迎角 0 时来流沿这个轴
            Vector3 axis = vessel.transform.up;

            float   altitude  = (float)vessel.altitude;
            Vector3 velWorld  = axis * speed;

            FARAPI.CalculateVesselAeroForces(vessel, out Vector3 force, out Vector3 torque, velWorld, altitude);

            Vector3 vHat    = velWorld.normalized;
            double  along   = Vector3.Dot(force, vHat);              // 沿来流方向的分量（阻力为负）
            Vector3 liftVec = force - (float)along * vHat;           // 剩余分量

            CelestialBody body = vessel.mainBody;
            double pressure    = body.GetPressure(altitude);
            double temperature = body.GetTemperature(altitude);
            double density     = body.GetDensity(pressure, temperature);
            double soundSpeed  = body.GetSpeedOfSound(pressure, density);

            result = new AeroProbeResult
            {
                Speed       = speed,
                Altitude    = altitude,
                Mach        = soundSpeed > 0 ? speed / soundSpeed : 0,
                Density     = density,
                DynPressure = 0.5 * density * speed * speed / 1000.0, // kPa
                ForceMag    = force.magnitude,
                Drag        = -along,
                Lift        = liftVec.magnitude
            };

            message = $"FAR {force.magnitude:F2} kN / {torque.magnitude:F2} kN·m";
            return true;
        }
    }
}
