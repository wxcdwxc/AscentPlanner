using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 分段指数大气模型，供上升段轨迹计算使用。
    ///
    ///     rho(h) = rho_start * exp( -(h - h_start) / H )
    ///
    /// 数据放在独立文件里，不依赖任何运行时 API（不用 CelestialBody.GetDensity、不读 FloatCurve）：
    ///     GameData/AscentPlanner/Atmosphere/RSS_Earth.cfg
    /// 里面每一段就是 alt / density / scaleHeight 三个数，改数值不需要重新编译。
    ///
    /// 精度（见数据文件头部注释）：0–53 km &lt; 5%，53–60 km 约 21%，海拔 &gt;= maxAltitude 返回 0。
    /// </summary>
    public sealed class AtmosphereModel
    {
        public struct Segment
        {
            public double Altitude;     // 段起点高度，m
            public double Density;      // 段起点密度，kg/m^3
            public double ScaleHeight;  // 段内标高 H，m
        }

        public string Name = "unknown";
        public double MaxAltitude = 120000;

        private readonly List<Segment> _segments = new List<Segment>();

        public IReadOnlyList<Segment> Segments => _segments;
        public bool IsValid => _segments.Count > 0;

        public static string DefaultPath =>
            Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "AscentPlanner", "Atmosphere", "RSS_Earth.cfg");

        public static AtmosphereModel LoadDefault() => Load(DefaultPath);

        public static AtmosphereModel Load(string path)
        {
            var model = new AtmosphereModel();

            if (!File.Exists(path))
            {
                Debug.LogError($"[MyFirstMod] 找不到大气数据文件: {path}");
                return model;
            }

            ConfigNode root = ConfigNode.Load(path);
            if (root == null)
            {
                Debug.LogError($"[MyFirstMod] 大气数据文件解析失败: {path}");
                return model;
            }

            model.Name = root.GetValue("name") ?? "unknown";

            if (TryGet(root, "maxAltitude", out double maxAltitude) && maxAltitude > 0)
                model.MaxAltitude = maxAltitude;

            foreach (ConfigNode node in root.GetNodes("SEGMENT"))
            {
                if (!TryGet(node, "alt", out double altitude)) continue;
                if (!TryGet(node, "density", out double density)) continue;
                if (!TryGet(node, "scaleHeight", out double scaleHeight)) continue;
                if (scaleHeight <= 0) continue;

                model._segments.Add(new Segment
                {
                    Altitude    = altitude,
                    Density     = density,
                    ScaleHeight = scaleHeight
                });
            }

            model._segments.Sort((a, b) => a.Altitude.CompareTo(b.Altitude));

            if (model._segments.Count == 0)
                Debug.LogError($"[MyFirstMod] 大气数据文件里没有有效的 SEGMENT: {path}");

            return model;
        }

        private static bool TryGet(ConfigNode node, string key, out double value)
        {
            value = 0;
            string text = node.GetValue(key);
            return text != null &&
                   double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>某高度的密度，kg/m^3；数据缺失或高于 maxAltitude 返回 0</summary>
        public double Density(double altitude)
        {
            if (_segments.Count == 0) return 0;
            if (altitude >= MaxAltitude) return 0;

            Segment first = _segments[0];
            if (altitude <= first.Altitude) return first.Density;

            Segment s = SegmentFor(altitude);
            return s.Density * Math.Exp(-(altitude - s.Altitude) / s.ScaleHeight);
        }

        /// <summary>某高度所在的段（用于调试/显示）</summary>
        public Segment SegmentFor(double altitude)
        {
            int i = _segments.Count - 1;
            while (i > 0 && _segments[i].Altitude > altitude) i--;
            return _segments[i];
        }

        /// <summary>某高度的标高 H，m</summary>
        public double ScaleHeight(double altitude)
        {
            if (_segments.Count == 0) return 0;
            return SegmentFor(altitude).ScaleHeight;
        }

        /// <summary>把 6 段参数打到日志里，方便进游戏核对</summary>
        public void LogSegments()
        {
            Debug.Log($"[MyFirstMod] 大气模型 {Name}, maxAltitude={MaxAltitude:F0} m, {_segments.Count} 段");
            for (int i = 0; i < _segments.Count; i++)
            {
                Segment s = _segments[i];
                Debug.Log($"[MyFirstMod]   段{i + 1}: h0={s.Altitude:F0} m  rho0={s.Density:E4} kg/m^3  H={s.ScaleHeight:F1} m");
            }
        }
    }
}
