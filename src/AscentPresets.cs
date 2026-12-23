using System;
using System.IO;

namespace MyFirstMod
{
    /// <summary>
    /// 转向参数的预设文件：GameData/AscentPlanner/Plugins/PluginData/Presets/&lt;名字&gt;.cfg
    /// 一个飞船一份，切船后点「读取」就能恢复那套攻角参数。
    /// </summary>
    public static class AscentPresets
    {
        public const string FolderName = "Presets";
        public const string Extension  = ".cfg";

        public static string FolderPath =>
            Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "AscentPlanner", "Plugins", "PluginData", FolderName);

        /// <summary>文件名里不允许的字符换成下划线（飞船名可能带 / : * 等）</summary>
        public static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";

            char[] bad = { '/', '\\', ':', '*', '?', '"', '<', '>', '|' };

            foreach (char c in bad)
                name = name.Replace(c, '_');

            return name.Trim();
        }

        public static string PathFor(string name) =>
            Path.Combine(FolderPath, Sanitize(name) + Extension);

        public static bool TrySave(string name, ConfigNode node, out string path, out string error)
        {
            path  = PathFor(name);
            error = "";

            if (Sanitize(name).Length == 0)
            {
                error = "文件名不能为空";
                return false;
            }

            try
            {
                Directory.CreateDirectory(FolderPath);
                node.Save(path);
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        public static ConfigNode TryLoad(string name, out string path, out string error)
        {
            path  = PathFor(name);
            error = "";

            if (Sanitize(name).Length == 0)
            {
                error = "文件名不能为空";
                return null;
            }

            if (!File.Exists(path))
            {
                error = "没有这个文件";
                return null;
            }

            try
            {
                ConfigNode node = ConfigNode.Load(path);

                if (node == null) error = "文件解析失败";

                return node;
            }
            catch (Exception e)
            {
                error = e.Message;
                return null;
            }
        }
    }
}
