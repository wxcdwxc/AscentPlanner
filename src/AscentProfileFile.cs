using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace MyFirstMod
{
    /// <summary>
    /// 把算好的弹道写成一个"弹道文件"，供改装过的 MechJeb2 读取。
    ///
    /// 位置固定为 GameData/AscentPlanner/Plugins/PluginData/ascent_profile.cfg，内容和 MJ 侧的
    /// MechJebAscentProfile 一一对应：俯仰角表（每 0.1 s 一个点）、总时长、分级号、飞船名。
    /// </summary>
    public static class AscentProfileFile
    {
        public const string FolderName = "PluginData";
        public const string FileName   = "ascent_profile.cfg";

        public static string FilePath =>
            Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "AscentPlanner", "Plugins", FolderName, FileName);

        /// <summary>写入弹道文件；失败时返回 false 并给出原因（不影响弹道计算本身）</summary>
        public static bool TrySave(TrajectoryRun run, Vessel vessel, out string path, out string error)
        {
            path  = FilePath;
            error = string.Empty;

            if (run == null || run.PitchDeg.Count < 2)
            {
                error = "没有可写的俯仰角剖面";
                return false;
            }

            try
            {
                var inv  = CultureInfo.InvariantCulture;
                var node = new ConfigNode("ASCENTPROFILE");

                node.AddValue("craft",    vessel != null ? vessel.vesselName : "");
                node.AddValue("created",  Planetarium.GetUniversalTime().ToString("F1", inv));
                node.AddValue("duration", run.BurnoutTime.ToString("F3", inv));
                node.AddValue("step",     run.StepSeconds.ToString("F4", inv));
                node.AddValue("lastStage", run.LastKspStage.ToString(inv));
                node.AddValue("count",    run.PitchDeg.Count.ToString(inv));

                var sb = new StringBuilder(run.PitchDeg.Count * 8);

                for (int i = 0; i < run.PitchDeg.Count; i++)
                {
                    if (i > 0) sb.Append(' ');
                    sb.Append(run.PitchDeg[i].ToString("F4", inv));
                }

                node.AddValue("pitch", sb.ToString());

                Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? ".");
                node.Save(FilePath);

                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }
    }
}
